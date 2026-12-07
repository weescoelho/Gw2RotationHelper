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

        private readonly ISkillLookup _skills;

        public RotationDslParser(ISkillLookup skills)
        {
            _skills = skills;
        }

        private class State
        {
            public string Profession;
            public IDictionary<string, string> Overrides;
            public ParseResult Result;
            public RotationLine Line;
            public int LineIndex;
            public string Context;
            public bool ContextIsWeapon;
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

            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var line = profile.Lines[i];
                if (line == null || string.IsNullOrWhiteSpace(line.Sequence)) continue;
                state.Line = line;
                state.LineIndex = i;
                ParseLine(state);
            }
            return state.Result;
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

                var main = produced[produced.Count - 1];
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
                // Alternatives are siblings of the first option: parse them against the same context, keep only the step itself.
                var context = state.Context;
                var contextIsWeapon = state.ContextIsWeapon;
                var alt = ParseToken(state, options[i]).LastOrDefault();
                state.Context = context;
                state.ContextIsWeapon = contextIsWeapon;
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

            // "3" or "Skill 3": a position on the bar, in whatever weapon/kit is current.
            var bare = BareNumberRegex.Match(token);
            if (bare.Success)
            {
                steps.Add(BuildBarStep(state, bare.Groups[1].Value[0] - '0'));
                return steps;
            }

            // "F2", "U1", "Heal", "Elite", "Swap", "Dodge".
            if (SlotNames.TryParse(token, out var keyword))
            {
                if (keyword == LogicalSlot.WeaponSwap) { state.Context = null; state.ContextIsWeapon = false; }
                steps.Add(new RotationStep
                {
                    Name = KeywordName(keyword),
                    Slots = new List<LogicalSlot> { keyword },
                    OverrideKey = NormalizeKey(token)
                });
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
                    step.Name = token;
                    step.OverrideKey = NormalizeKey(token);
                    bool entering = enterExit.Groups[1].Value.Equals("enter", StringComparison.OrdinalIgnoreCase);
                    state.Context = entering ? target : null;
                    state.ContextIsWeapon = false;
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
                    SwitchContext(state, name, steps);
                    steps.Add(BuildBarStep(state, number));
                    return steps;
                }
            }

            // "Spear" alone: only names the weapon for the numbers that follow.
            if (Weapons.Contains(token))
            {
                state.Context = token;
                state.ContextIsWeapon = true;
                return steps;
            }

            steps.Add(BuildNamedStep(state, token));
            return steps;
        }

        /// <summary>Makes <paramref name="name"/> the current context, adding the "equip kit / enter shroud" step when needed.</summary>
        private void SwitchContext(State state, string name, List<RotationStep> steps)
        {
            if (Weapons.Contains(name))
            {
                state.Context = name;
                state.ContextIsWeapon = true;
                return;
            }

            if (!SameContext(state.Context, name) || state.ContextIsWeapon)
            {
                var entry = BuildContextEntryStep(state, name);
                if (entry != null) steps.Add(entry);
                else state.Result.Warnings.Add($"'{name}' is not a known weapon or kit. Using it as a label for slots 1-5.");
            }
            state.Context = name;
            state.ContextIsWeapon = false;
        }

        /// <summary>The step that equips a kit or enters a shroud. Null when <paramref name="name"/> is neither.</summary>
        private RotationStep BuildContextEntryStep(State state, string name)
        {
            var entry = _skills?.FindContextEntry(state.Profession, name);
            bool isShroud = name.IndexOf("shroud", StringComparison.OrdinalIgnoreCase) >= 0;
            if (entry == null && !isShroud) return null;

            var step = new RotationStep
            {
                Name = entry?.Name ?? name,
                Context = name,
                OverrideKey = NormalizeKey(name),
                SkillId = entry?.Id,
                IconUrl = entry?.IconUrl ?? string.Empty,
                Slots = entry != null ? SlotsFromApi(entry.Slot) : new List<LogicalSlot>()
            };
            // Every necromancer shroud is the first profession skill.
            if (!step.HasSlot && isShroud) step.Slots.Add(LogicalSlot.Profession1);
            return step;
        }

        private RotationStep BuildBarStep(State state, int digit)
        {
            var slot = SlotNames.FromBarDigit(digit);
            bool inContext = digit >= 1 && digit <= 5 && !string.IsNullOrEmpty(state.Context);

            var step = new RotationStep
            {
                Name = inContext ? $"{state.Context} {digit}" : SlotNames.Short(slot),
                Context = inContext ? state.Context : string.Empty,
                Slots = new List<LogicalSlot> { slot }
            };
            step.OverrideKey = NormalizeKey(step.Name);

            if (inContext && _skills != null)
            {
                var skill = state.ContextIsWeapon
                    ? _skills.FindWeaponSlot(state.Profession, state.Context, digit)
                    : _skills.FindContextSlot(state.Profession, state.Context, digit);
                if (skill != null)
                {
                    step.Name = skill.Name;
                    step.SkillId = skill.Id;
                    step.IconUrl = skill.IconUrl ?? string.Empty;
                }
            }
            return step;
        }

        private RotationStep BuildNamedStep(State state, string token)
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

            // Naming a kit or shroud by itself ("Flamethrower", "Death Shroud") also switches to its skills.
            var entry = _skills?.FindContextEntry(state.Profession, displayName);
            bool isShroud = displayName.IndexOf("shroud", StringComparison.OrdinalIgnoreCase) >= 0;
            if ((entry != null && skill != null && entry.Id == skill.Id) || (skill == null && isShroud))
            {
                state.Context = displayName;
                state.ContextIsWeapon = false;
                step.Context = displayName;
                if (!step.HasSlot && isShroud) step.Slots.Add(LogicalSlot.Profession1);
            }
            return step;
        }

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
