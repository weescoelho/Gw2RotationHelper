using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Gw2RotationHelper.Models;

namespace Gw2RotationHelper.Parsers
{
    /// <summary>Skill metadata source. Only ever used for names and icons, never to decide which key to press.</summary>
    public interface ISkillLookup
    {
        /// <summary>Skill with exactly this name, or null. Must not guess.</summary>
        CachedSkill FindByName(string profession, string name);
        CachedSkill FindWeaponSlot(string profession, string weapon, int slotNumber);
        /// <summary>Skill number N of a kit / shroud / transform, or null when the context is unknown or ambiguous.</summary>
        CachedSkill FindContextSlot(string profession, string context, int slotNumber);
        /// <summary>The skill that equips a kit or enters a shroud, or null.</summary>
        CachedSkill FindContextEntry(string profession, string context);
    }

    public class ParseResult
    {
        public List<RotationStep> Steps { get; set; } = new List<RotationStep>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Turns the lines of a profile into the flat step list the engine plays.
    ///
    /// The rule that keeps this simple: the key comes from the position the user wrote, not from a skill
    /// lookup. "Spear 3" is weapon slot 3, "F2" is profession slot 2, "Flamethrower 2" is "equip the kit,
    /// then weapon slot 2". The skill catalog only adds a name and an icon when it has an exact answer.
    /// </summary>
    public class RotationDslParser
    {
        private static readonly Regex BareNumberRegex = new Regex(@"^(?:skill\s*)?(\d)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ContextNumberRegex = new Regex(@"^(.+?)\s+(?:skill\s*)?(\d)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex EnterExitRegex = new Regex(@"^(enter|exit|leave)\s+(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ParenRegex = new Regex(@"\(([^)]*)\)", RegexOptions.Compiled);
        private static readonly Regex DescriptivePrefixRegex = new Regex(
            @"^(morph|toolbelt|elite|utility|heal|healing|profession|weapon)(\s+skill)?\s*:\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly HashSet<string> Weapons = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Axe", "Dagger", "Mace", "Pistol", "Scepter", "Sword", "Focus", "Shield", "Torch", "Warhorn",
            "Greatsword", "Hammer", "Longbow", "Rifle", "Shortbow", "Short Bow", "Long Bow", "Staff", "Spear",
            "Harpoon Gun", "Speargun", "Trident"
        };

        /// <summary>Weapons that fill all five weapon slots. Everything else is main hand (1-3) and/or off hand (4-5).</summary>
        private static readonly HashSet<string> TwoHanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Greatsword", "Hammer", "Longbow", "Long Bow", "Rifle", "Shortbow", "Short Bow", "Staff", "Spear",
            "Harpoon Gun", "Speargun", "Trident"
        };

        /// <summary>The game's "stow" button (the green arrow on the skill bar), as used by the API's "Stow ..." skills.</summary>
        private const string StowIconUrl = "https://render.guildwars2.com/file/7342BF326738A4C5132F42CE0915D3A2184E52FB/60975.png";

        /// <summary>Icon reference to a file shipped in the module's ref folder.</summary>
        public const string SwapIcon = "ref:swap.png";

        private readonly ISkillLookup _skills;

        public RotationDslParser(ISkillLookup skills)
        {
            _skills = skills;
        }

        /// <summary>What the player's skill bar looks like at a point of the rotation.</summary>
        private class State
        {
            public string Profession;
            public IDictionary<string, string> Overrides;
            public ParseResult Result;
            public RotationLine Line;
            public int LineIndex;

            /// <summary>Weapon named last; what a bare number refers to outside a kit or shroud.</summary>
            public string Weapon;
            /// <summary>Weapons known to be held. Null means unknown, which never asks for a swap.</summary>
            public string MainHand;
            public string OffHand;
            /// <summary>Kit or shroud covering the weapon bar, or null. The weapons underneath do not change.</summary>
            public string Overlay;

            public State Clone() => (State)MemberwiseClone();
        }

        public ParseResult Parse(RotationProfile profile)
        {
            var state = new State
            {
                Profession = profile?.Profession ?? string.Empty,
                Overrides = profile?.SlotOverrides ?? new Dictionary<string, string>(),
                Result = new ParseResult()
            };
            if (profile?.Lines == null) return state.Result;

            ParseLines(state, profile, loopLinesOnly: false);
            var result = state.Result;

            // The rotation wraps: play the looping lines again from where the first pass ended, to learn which
            // swaps are needed from the second pass on.
            var again = state.Clone();
            again.Result = new ParseResult();
            ParseLines(again, profile, loopLinesOnly: true);
            result.Steps = MergePasses(result.Steps, again.Result.Steps);

            NameSwapTargets(result.Steps);
            AddWeaponSwapIcons(result.Steps);
            return result;
        }

        private void ParseLines(State state, RotationProfile profile, bool loopLinesOnly)
        {
            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var line = profile.Lines[i];
                if (line == null || string.IsNullOrWhiteSpace(line.Sequence)) continue;
                if (loopLinesOnly && !line.Loop) continue;
                state.Line = line;
                state.LineIndex = i;
                ParseLine(state);
            }
        }

        /// <summary>
        /// Both passes contain the same written steps and differ only in the inserted swaps in front of them.
        /// A swap in both is always played; one only in the first pass is Once; one only in the second is LoopOnly.
        /// </summary>
        private static List<RotationStep> MergePasses(List<RotationStep> first, List<RotationStep> second)
        {
            var secondSwaps = new Queue<List<RotationStep>>();
            var pending = new List<RotationStep>();
            foreach (var step in second)
            {
                if (step.IsInserted) { pending.Add(step); continue; }
                secondSwaps.Enqueue(pending);
                pending = new List<RotationStep>();
            }

            var merged = new List<RotationStep>();
            var firstSwaps = new List<RotationStep>();
            foreach (var step in first)
            {
                if (step.IsInserted) { firstSwaps.Add(step); continue; }

                // Opener lines are not part of the second pass.
                if (!step.Once && secondSwaps.Count > 0)
                {
                    int next = 0;
                    foreach (var swap in secondSwaps.Dequeue())
                    {
                        int match = firstSwaps.FindIndex(next, s => s.Name == swap.Name && s.SwapTo == swap.SwapTo);
                        if (match < 0)
                        {
                            swap.LoopOnly = true;
                            merged.Add(swap);
                            continue;
                        }
                        for (; next < match; next++) { firstSwaps[next].Once = true; merged.Add(firstSwaps[next]); }
                        merged.Add(firstSwaps[next++]);
                    }
                    for (; next < firstSwaps.Count; next++) { firstSwaps[next].Once = true; merged.Add(firstSwaps[next]); }
                }
                else
                {
                    merged.AddRange(firstSwaps);
                }

                firstSwaps.Clear();
                merged.Add(step);
            }
            merged.AddRange(firstSwaps);
            return merged;
        }

        /// <summary>A weapon swap is a button, not a skill: the module ships its own picture of it.</summary>
        private static void AddWeaponSwapIcons(List<RotationStep> steps)
        {
            foreach (var step in steps.Where(s => s.IsSwap && !s.HasIcon && s.Slots.Contains(LogicalSlot.WeaponSwap)))
                step.IconUrl = SwapIcon;
        }

        /// <summary>Icon of the button that takes a kit or shroud off the bar.</summary>
        private string LeaveIcon(State state, string overlay)
        {
            if (!IsShroud(overlay)) return StowIconUrl;

            var shroud = _skills?.FindContextEntry(state.Profession, overlay)?.Name ?? overlay;
            var exit = _skills?.FindByName(state.Profession, "Exit " + shroud)
                    ?? _skills?.FindByName(state.Profession, "End " + shroud);
            return string.IsNullOrEmpty(exit?.IconUrl) ? StowIconUrl : exit.IconUrl;
        }

        /// <summary>"Swap" and "Exit Shroud" do not say where they lead: take it from the steps that follow.</summary>
        private static void NameSwapTargets(List<RotationStep> steps)
        {
            for (int i = 0; i < steps.Count; i++)
            {
                if (!steps[i].IsSwap || steps[i].SwapTo.Length > 0) continue;
                for (int ahead = 1; ahead < steps.Count; ahead++)
                {
                    var later = steps[(i + ahead) % steps.Count];
                    var target = later.SwapTo.Length > 0 ? later.SwapTo : later.Context;
                    if (!string.IsNullOrEmpty(target)) { steps[i].SwapTo = target; break; }
                    if (later.IsSwap) break;
                }
            }
        }

        /// <summary>Parses one line on its own, e.g. for the editor preview of that row.</summary>
        public ParseResult ParseSingleLine(RotationProfile profile, int lineIndex)
        {
            var all = Parse(profile);
            return new ParseResult
            {
                Steps = all.Steps.Where(s => s.LineIndex == lineIndex).ToList(),
                Warnings = all.Warnings
            };
        }

        private void ParseLine(State state)
        {
            var tokens = state.Line.Sequence
                .Split(new[] { '>', '+', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Where(t => t.Length > 0);

            foreach (var raw in tokens)
            {
                // "(F5)" tells us the key outright; any other parenthetical is a comment.
                var hint = LogicalSlot.None;
                foreach (Match m in ParenRegex.Matches(raw))
                    if (SlotNames.TryParse(m.Groups[1].Value, out var hinted)) hint = hinted;
                var token = Collapse(ParenRegex.Replace(raw, " "));
                if (token.Length == 0) continue;

                var produced = token.Contains("/") ? ParseAlternatives(state, token) : ParseToken(state, token);
                if (produced.Count == 0) continue;

                var main = produced.LastOrDefault(s => !s.IsInserted) ?? produced[produced.Count - 1];
                if (hint != LogicalSlot.None) main.Slots = new List<LogicalSlot> { hint };

                foreach (var step in produced)
                {
                    step.SourceToken = raw;
                    step.LineIndex = state.LineIndex;
                    step.LineLabel = state.Line.Label ?? string.Empty;
                    step.Once = !state.Line.Loop;

                    if (state.Overrides.TryGetValue(step.OverrideKey, out var overrideName)
                        && SlotNames.TryParse(overrideName, out var overrideSlot))
                    {
                        step.Slots = new List<LogicalSlot> { overrideSlot };
                    }

                    if (!step.HasSlot)
                        state.Result.Warnings.Add($"'{step.Name}': no key known. Click the step and pick its slot.");

                    state.Result.Steps.Add(step);
                }
            }
        }

        /// <summary>"Demolish/Shred" or "F2/F3/F4": one step that any of the options advances.</summary>
        private List<RotationStep> ParseAlternatives(State state, string token)
        {
            var options = token.Split('/').Select(Collapse).Where(o => o.Length > 0).ToList();
            if (options.Count == 0) return new List<RotationStep>();

            var produced = ParseToken(state, options[0]);
            if (produced.Count == 0) return produced;

            var main = produced[produced.Count - 1];
            var names = new List<string> { main.Name };
            for (int i = 1; i < options.Count; i++)
            {
                // Alternatives are siblings of the first option: parse them against a copy of the bar, keep only the step itself.
                var alt = ParseToken(state.Clone(), options[i]).LastOrDefault();
                if (alt == null) continue;

                names.Add(alt.Name);
                foreach (var slot in alt.Slots)
                    if (!main.Slots.Contains(slot)) main.Slots.Add(slot);
                if (!main.HasIcon && alt.HasIcon) { main.IconUrl = alt.IconUrl; main.SkillId = alt.SkillId; }
            }

            main.Name = string.Join(" / ", names);
            main.OverrideKey = NormalizeKey(token);
            return produced;
        }

        private List<RotationStep> ParseToken(State state, string token)
        {
            var steps = new List<RotationStep>();

            // "3" or "Skill 3": a position on the bar, of whatever is current.
            var bare = BareNumberRegex.Match(token);
            if (bare.Success)
            {
                AddBarStep(state, bare.Groups[1].Value[0] - '0', steps);
                return steps;
            }

            // "F2", "U1", "Heal", "Elite", "Swap", "Dodge".
            if (SlotNames.TryParse(token, out var keyword))
            {
                var step = new RotationStep
                {
                    Name = KeywordName(keyword),
                    Slots = new List<LogicalSlot> { keyword },
                    OverrideKey = NormalizeKey(token)
                };

                if (keyword == LogicalSlot.WeaponSwap)
                {
                    step.IsSwap = true;
                    if (state.Overlay != null)
                    {
                        // The swap key stows a kit: the weapons underneath are the same.
                        state.Overlay = null;
                        state.Weapon = state.MainHand;
                        step.SwapTo = state.MainHand ?? string.Empty;
                    }
                    else
                    {
                        state.Weapon = state.MainHand = state.OffHand = null;
                    }
                }
                else if (keyword == LogicalSlot.Profession1 && IsShroud(state.Overlay))
                {
                    step.IsSwap = true;
                    state.Overlay = null;
                }

                steps.Add(step);
                return steps;
            }

            // "Exit Shroud", "Enter Shroud".
            var enterExit = EnterExitRegex.Match(token);
            if (enterExit.Success)
            {
                var target = enterExit.Groups[2].Value.Trim();
                var step = BuildContextEntryStep(state, target);
                if (step != null)
                {
                    bool entering = enterExit.Groups[1].Value.Equals("enter", StringComparison.OrdinalIgnoreCase);
                    step.Name = token;
                    step.OverrideKey = NormalizeKey(token);
                    step.SwapTo = entering ? target : state.MainHand ?? string.Empty;
                    state.Overlay = entering ? target : null;
                    if (!entering)
                    {
                        state.Weapon = state.MainHand;
                        step.IconUrl = LeaveIcon(state, target);
                        step.SkillId = null;
                    }
                    steps.Add(step);
                    return steps;
                }
            }

            // "Spear 3", "Flamethrower 2", "Shroud 4": name of a weapon/kit/shroud plus a position.
            var numbered = ContextNumberRegex.Match(token);
            if (numbered.Success)
            {
                var name = numbered.Groups[1].Value.Trim();
                int number = numbered.Groups[2].Value[0] - '0';
                if (number >= 1 && number <= 5)
                {
                    if (Weapons.Contains(name))
                    {
                        state.Weapon = name;
                        if (state.Overlay != null) LeaveOverlay(state, name, steps);
                    }
                    else
                    {
                        EnterOverlay(state, name, steps);
                    }
                    AddBarStep(state, number, steps);
                    return steps;
                }
            }

            // "Spear" alone: only names the weapon for the numbers that follow.
            if (Weapons.Contains(token))
            {
                state.Weapon = token;
                if (state.Overlay != null) LeaveOverlay(state, token, steps);
                return steps;
            }

            AddNamedStep(state, token, steps);
            return steps;
        }

        /// <summary>Puts a kit or shroud on the bar, inserting the step that does it when it is not there yet.</summary>
        private void EnterOverlay(State state, string name, List<RotationStep> steps)
        {
            if (SameContext(state.Overlay, name)) return;

            var entry = BuildContextEntryStep(state, name);
            if (entry != null)
            {
                // Leaving a shroud is a press of its own; one kit replaces another directly.
                if (IsShroud(state.Overlay)) LeaveOverlay(state, name, steps);
                entry.IsInserted = true;
                entry.SwapTo = name;
                steps.Add(entry);
            }
            else
            {
                state.Result.Warnings.Add($"'{name}' is not a known weapon or kit. Using it as a label for slots 1-5.");
            }
            state.Overlay = name;
        }

        /// <summary>Inserts the step that takes the kit or shroud off the bar.</summary>
        private void LeaveOverlay(State state, string target, List<RotationStep> steps)
        {
            bool shroud = IsShroud(state.Overlay);
            var name = shroud ? "Exit Shroud" : "Stow " + state.Overlay;
            steps.Add(new RotationStep
            {
                Name = name,
                Slots = new List<LogicalSlot> { shroud ? LogicalSlot.Profession1 : LogicalSlot.WeaponSwap },
                OverrideKey = NormalizeKey(name),
                IsInserted = true,
                IsSwap = true,
                SwapTo = target,
                IconUrl = LeaveIcon(state, state.Overlay)
            });
            state.Overlay = null;
        }

        /// <summary>
        /// Called before a weapon skill: inserts a weapon swap when the skill cannot be on the held set.
        /// A set is a two-handed weapon, or a main hand (slots 1-3) plus an off hand (slots 4-5).
        /// </summary>
        private void RequireWeapon(State state, string weapon, int slotNumber, List<RotationStep> steps)
        {
            if (state.Overlay != null) LeaveOverlay(state, weapon, steps);

            bool twoHanded = TwoHanded.Contains(weapon);
            Func<string, bool> other = held => held != null && !held.Equals(weapon, StringComparison.OrdinalIgnoreCase);
            bool holdsTwoHanded = state.MainHand != null && TwoHanded.Contains(state.MainHand);

            bool conflict = twoHanded ? other(state.MainHand) || other(state.OffHand)
                          : slotNumber <= 3 ? other(state.MainHand)
                          : (holdsTwoHanded && other(state.MainHand))
                            // "Sword 4" may mean the set's off hand by its main hand's name, so that is not a conflict.
                            || (other(state.OffHand) && other(state.MainHand));

            if (conflict)
            {
                steps.Add(new RotationStep
                {
                    Name = "Weapon Swap",
                    Slots = new List<LogicalSlot> { LogicalSlot.WeaponSwap },
                    OverrideKey = "swap",
                    IsInserted = true,
                    IsSwap = true,
                    SwapTo = weapon
                });
                state.MainHand = state.OffHand = null;
            }

            if (twoHanded) state.MainHand = state.OffHand = weapon;
            else if (slotNumber <= 3) state.MainHand = weapon;
            else if (other(state.MainHand) || state.MainHand == null) state.OffHand = weapon;
        }

        /// <summary>The step that equips a kit or enters a shroud. Null when <paramref name="name"/> is neither.</summary>
        private RotationStep BuildContextEntryStep(State state, string name)
        {
            var entry = _skills?.FindContextEntry(state.Profession, name);
            bool isShroud = IsShroud(name);
            if (entry == null && !isShroud) return null;

            var step = new RotationStep
            {
                Name = entry?.Name ?? name,
                Context = name,
                OverrideKey = NormalizeKey(name),
                IsSwap = true,
                SkillId = entry?.Id,
                IconUrl = entry?.IconUrl ?? string.Empty,
                Slots = entry != null ? SlotsFromApi(entry.Slot) : new List<LogicalSlot>()
            };
            // Every necromancer shroud is the first profession skill.
            if (!step.HasSlot && isShroud) step.Slots.Add(LogicalSlot.Profession1);
            return step;
        }

        private void AddBarStep(State state, int digit, List<RotationStep> steps)
        {
            var slot = SlotNames.FromBarDigit(digit);
            bool isWeaponSlot = digit >= 1 && digit <= 5;
            var context = !isWeaponSlot ? null : state.Overlay ?? state.Weapon;
            bool onWeapon = isWeaponSlot && state.Overlay == null && context != null;
            if (onWeapon) RequireWeapon(state, context, digit, steps);

            var step = new RotationStep
            {
                Name = context != null ? $"{context} {digit}" : SlotNames.Short(slot),
                Context = context ?? string.Empty,
                Slots = new List<LogicalSlot> { slot }
            };
            step.OverrideKey = NormalizeKey(step.Name);

            if (context != null && _skills != null)
            {
                var skill = onWeapon
                    ? _skills.FindWeaponSlot(state.Profession, context, digit)
                    : _skills.FindContextSlot(state.Profession, context, digit);
                if (skill != null)
                {
                    step.Name = skill.Name;
                    step.SkillId = skill.Id;
                    step.IconUrl = skill.IconUrl ?? string.Empty;
                }
            }
            steps.Add(step);
        }

        private void AddNamedStep(State state, string token, List<RotationStep> steps)
        {
            // Skill names may contain a colon themselves ("Offensive Protocol: Obliterate"), so try the
            // full text before treating "Morph Skill:" as a description.
            var stripped = DescriptivePrefixRegex.Replace(token, string.Empty).Trim();
            var afterColon = token.Contains(":") ? token.Substring(token.LastIndexOf(':') + 1).Trim() : token;

            var skill = _skills?.FindByName(state.Profession, token)
                     ?? (stripped.Length > 0 && stripped != token ? _skills?.FindByName(state.Profession, stripped) : null)
                     ?? (afterColon.Length > 0 && afterColon != token && afterColon != stripped ? _skills?.FindByName(state.Profession, afterColon) : null);

            var displayName = stripped.Length > 0 ? stripped : token;
            var step = new RotationStep
            {
                Name = skill?.Name ?? displayName,
                OverrideKey = NormalizeKey(displayName),
                SkillId = skill?.Id,
                IconUrl = skill?.IconUrl ?? string.Empty,
                Slots = skill != null ? SlotsFromApi(skill.Slot) : new List<LogicalSlot>()
            };

            // A weapon skill written by name ("Conduit Surge") still needs that weapon on the bar.
            if (skill != null && skill.BundleParentId == 0 && Weapons.Contains(skill.WeaponType ?? string.Empty)
                && step.HasSlot && step.Slots[0] >= LogicalSlot.Weapon1 && step.Slots[0] <= LogicalSlot.Weapon5)
            {
                RequireWeapon(state, skill.WeaponType, step.Slots[0] - LogicalSlot.Weapon1 + 1, steps);
                step.Context = state.Weapon = skill.WeaponType;
            }

            // Naming a kit or shroud by itself ("Flamethrower", "Death Shroud") also switches to its skills.
            var entry = _skills?.FindContextEntry(state.Profession, displayName);
            bool isShroud = IsShroud(displayName);
            if ((entry != null && skill != null && entry.Id == skill.Id) || (skill == null && isShroud))
            {
                state.Overlay = displayName;
                step.Context = step.SwapTo = displayName;
                step.IsSwap = true;
                if (!step.HasSlot && isShroud) step.Slots.Add(LogicalSlot.Profession1);
            }
            steps.Add(step);
        }

        private static bool IsShroud(string name) => name != null && name.IndexOf("shroud", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Slot reported by the GW2 API ("Weapon_3", "Utility", "Profession_5") -> our slots.</summary>
        private static List<LogicalSlot> SlotsFromApi(string apiSlot)
        {
            var result = new List<LogicalSlot>();
            if (string.IsNullOrWhiteSpace(apiSlot)) return result;
            var s = apiSlot.Replace("_", string.Empty).Trim();

            // The API cannot know which of the three utility slots the player put the skill in.
            if (s.Equals("Utility", StringComparison.OrdinalIgnoreCase)) { result.AddRange(SlotNames.Utilities); return result; }
            if (SlotNames.TryParse(s, out var slot)) result.Add(slot);
            return result;
        }

        private static string KeywordName(LogicalSlot slot)
        {
            switch (slot)
            {
                case LogicalSlot.WeaponSwap: return "Weapon Swap";
                case LogicalSlot.Dodge: return "Dodge";
                case LogicalSlot.Heal: return "Heal";
                case LogicalSlot.Elite: return "Elite";
                default: return SlotNames.Short(slot);
            }
        }

        private static bool SameContext(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return NormalizeKey(StripKit(a)) == NormalizeKey(StripKit(b));
        }

        private static string StripKit(string s) => Regex.Replace(s.Trim(), @"\s+kit$", string.Empty, RegexOptions.IgnoreCase);
        private static string Collapse(string s) => Regex.Replace(s ?? string.Empty, @"\s+", " ").Trim();

        /// <summary>Lower case letters and digits only, so "Reaper's Shroud" and "reapers shroud" are the same key.</summary>
        public static string NormalizeKey(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        /// <summary>
        /// Converts text pasted from a guide into lines. Every non-empty row becomes a line; a row that is
        /// plain words followed by a blank row ("Shroud Combo", "Weapon Skill Rotation") is taken as the
        /// heading of the rows below it and becomes their label.
        /// </summary>
        public static List<RotationLine> ImportGuideText(string text)
        {
            var lines = new List<RotationLine>();
            if (string.IsNullOrWhiteSpace(text)) return lines;

            var rows = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(r => r.Trim()).ToList();
            string heading = string.Empty;

            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Length == 0) continue;

                bool nextIsBlank = i + 1 < rows.Count && rows[i + 1].Length == 0;
                bool hasContentAfter = rows.Skip(i + 1).Any(r => r.Length > 0);
                if (nextIsBlank && hasContentAfter && LooksLikeHeading(row))
                {
                    heading = row;
                    continue;
                }

                lines.Add(new RotationLine
                {
                    Label = heading,
                    Sequence = row,
                    Loop = heading.IndexOf("opener", StringComparison.OrdinalIgnoreCase) < 0
                });
            }
            return lines;
        }

        private static bool LooksLikeHeading(string row)
        {
            return row.IndexOfAny(new[] { '>', '/', '+', ':', '(' }) < 0 && !row.Any(char.IsDigit);
        }
    }
}
