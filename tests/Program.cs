using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Gw2RotationHelper.Models;
using Gw2RotationHelper.Parsers;
using Gw2RotationHelper.Services;

namespace Gw2RotationHelper.Tests
{
    internal static class Program
    {
        private static int _failed;
        private static int _passed;

        private static int Main()
        {
            KeybindsAreReadByActionIdNotByName();
            RitualistRotationNeedsNoSkillCatalog();
            AmalgamRotationUsesCatalogForIconsOnly();
            GuideTextBecomesLines();
            QueueAdvancesSkipsAndResets();
            OpenerLinesPlayOnce();
            StepsWithoutAKeyNeverBlock();
            SlotOverrideWins();
            BarChangesAreCalledOut();

            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {_failed} failed");
            return _failed == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ keybinds

        /// <summary>A Portuguese client export: translated names, mouse binds, a modifier, an unbound primary.</summary>
        private const string PortugueseExport = @"<InputBindings>
            <action name=""Desviar"" id=""6"" device=""None"" device2=""Keyboard"" button2=""2""/>
            <action name=""Olhe para trás"" id=""16"" device=""Mouse"" button=""1""/>
            <action name=""Trocar Armas"" id=""17"" device2=""Mouse"" button2=""4""/>
            <action name=""Habilidade de Cura"" id=""23"" device=""Mouse"" button=""3""/>
            <action name=""Habilidade de Utilidade 1"" id=""24"" device=""Keyboard"" button=""69""/>
            <action name=""Habilidade de Elite"" id=""27"" device=""Keyboard"" button=""82""/>
            <action name=""Habilidade Profissional 2"" id=""29"" device=""Keyboard"" button=""81""/>
            <action name=""Habilidade Profissional 5"" id=""79"" device=""Keyboard"" button=""82"" mod=""2""/>
        </InputBindings>";

        private static void KeybindsAreReadByActionIdNotByName()
        {
            var map = Gw2InputBinds.Parse(XDocument.Parse(PortugueseExport), out var read);
            Func<LogicalSlot, string> labels = slot => string.Join(",", map[slot].Select(Gw2InputBinds.Format));

            Check("binds: skill actions counted", read, 7);
            Check("binds: heal on mouse 4", labels(LogicalSlot.Heal), "M4");
            Check("binds: utility 1 on E", labels(LogicalSlot.Utility1), "E");
            Check("binds: elite on R", labels(LogicalSlot.Elite), "R");
            Check("binds: F5 on Ctrl+R", labels(LogicalSlot.Profession5), "Ctrl+R");
            Check("binds: F2 on Q", labels(LogicalSlot.Profession2), "Q");
            Check("binds: dodge primary unbound, secondary LShift", labels(LogicalSlot.Dodge), "LShift");
            Check("binds: swap keeps default and adds mouse 5", labels(LogicalSlot.WeaponSwap), "`,M5");
            Check("binds: weapon 3 not in file keeps default", labels(LogicalSlot.Weapon3), "3");
            Check("binds: F1 not in file keeps default", labels(LogicalSlot.Profession1), "F1");

            // The same file with every name blanked must give the same result.
            var anonymous = XDocument.Parse(PortugueseExport);
            foreach (var el in anonymous.Descendants("action")) el.SetAttributeValue("name", "???");
            var again = Gw2InputBinds.Parse(anonymous, out _);
            Check("binds: names are irrelevant", string.Join(",", again[LogicalSlot.Heal].Select(Gw2InputBinds.Format)), "M4");
        }

        // ------------------------------------------------------------------ parser

        private static void RitualistRotationNeedsNoSkillCatalog()
        {
            var profile = new RotationProfile
            {
                Profession = "Necromancer",
                Lines = new List<RotationLine>
                {
                    new RotationLine { Label = "Shroud Combo", Sequence = "Shroud 3 > 2 > 4 > 5 > 1 + F2/F3/F4 > Exit Shroud" },
                    new RotationLine { Label = "Staff", Sequence = "Staff 2 > 3 > 4 > 5 > Swap" },
                    new RotationLine { Label = "Sword", Sequence = "Sword 2 > 2 > 4 > 4 > 5 > 5" }
                }
            };

            var result = new RotationDslParser(null).Parse(profile);

            Check("ritualist: slots", Slots(result),
                "F1 3 2 4 5 1 F2/F3/F4 F1 | Swap 2 3 4 5 Swap | 2 2 4 4 5 5");
            Check("ritualist: every step has a key", result.Steps.All(s => s.HasSlot), true);
            Check("ritualist: no warnings", result.Warnings.Count, 0);
            Check("ritualist: shroud entry name", result.Steps[0].Name, "Shroud");
            Check("ritualist: slot step name", result.Steps[1].Name, "Shroud 3");
            Check("ritualist: exit name", result.Steps[7].Name, "Exit Shroud");
            Check("ritualist: line label carried", result.Steps[9].LineLabel, "Staff");
            Check("ritualist: staff step name", result.Steps[9].Name, "Staff 2");
        }

        private static void AmalgamRotationUsesCatalogForIconsOnly()
        {
            var catalog = new FakeCatalog();
            catalog.Add("Flux State", "Elite");
            catalog.Add("Evolve", "Profession_5");
            catalog.Add("Plasmatic State", "Utility");
            catalog.Add("Conduit Surge", "Weapon_2");
            catalog.Weapon("Spear", 2, "Conduit Surge");
            var kit = catalog.Add("Flamethrower", "Utility");
            catalog.Kit(kit, 2, catalog.Add("Flame Blast", "Weapon_2"));
            // A skill from another spec with a similar name must never be picked up.
            catalog.Add("Obliterate Gyro", "Utility");

            var profile = new RotationProfile
            {
                Profession = "Engineer",
                Lines = new List<RotationLine>
                {
                    new RotationLine { Sequence = "Flux State > Evolve (F5)" },
                    new RotationLine { Sequence = "Plasmatic State" },
                    new RotationLine { Sequence = "Morph Skill: Obliterate" },
                    new RotationLine { Sequence = "Spear 3 > 2 > 5" },
                    new RotationLine { Sequence = "Flamethrower 2 > 3 > 5 > 4" },
                    new RotationLine { Sequence = "Morph Skill: Demolish/Shred" }
                }
            };

            var result = new RotationDslParser(catalog).Parse(profile);

            Check("amalgam: slots", Slots(result), "Elite F5 | U | ? | Swap 3 2 5 | U 2 3 5 4 | ?");
            Check("amalgam: spear 2 resolved to its skill", result.Steps[6].Name, "Conduit Surge");
            Check("amalgam: spear 3 unresolved keeps typed name", result.Steps[5].Name, "Spear 3");
            Check("amalgam: spear 3 still has its key", result.Steps[5].Slots[0], LogicalSlot.Weapon3);
            Check("amalgam: kit equip step injected", result.Steps[8].Name, "Flamethrower");
            Check("amalgam: kit skill resolved", result.Steps[9].Name, "Flame Blast");
            Check("amalgam: unknown skill is not guessed", result.Steps[3].Name, "Obliterate");
            Check("amalgam: unknown skill has no icon", result.Steps[3].HasIcon, false);
            Check("amalgam: alternatives joined", result.Steps[13].Name, "Demolish / Shred");
            Check("amalgam: two steps need a slot", result.Warnings.Count, 2);

            // Same kit on the next line: already equipped, so no second equip step.
            profile.Lines.Add(new RotationLine { Sequence = "Flamethrower 1" });
            Check("amalgam: kit not re-equipped", new RotationDslParser(catalog).Parse(profile).Steps.Count(s => s.Name == "Flamethrower"), 1);
        }

        private static string Swaps(IEnumerable<RotationStep> steps) =>
            string.Join(", ", steps.Where(s => s.IsSwap).Select(s => $"{s.Name}>{s.SwapTo}{(s.LoopOnly ? " (loop)" : "")}"));

        private static ParseResult ParseLines(ISkillLookup catalog, params string[] sequences) =>
            new RotationDslParser(catalog).Parse(new RotationProfile
            {
                Lines = sequences.Select(s => new RotationLine { Sequence = s }).ToList()
            });

        private static void BarChangesAreCalledOut()
        {
            // Weapon to weapon, including the way back when the rotation wraps.
            var weapons = ParseLines(null, "Staff 2 > 3", "Sword 2 > 4");
            Check("swap: inserted between weapons and on wrap", Swaps(weapons.Steps), "Weapon Swap>Staff (loop), Weapon Swap>Sword");

            // Written by hand: not duplicated, and told where it leads.
            Check("swap: written swaps are named", Swaps(ParseLines(null, "Staff 2 > Swap", "Sword 2 > Swap").Steps),
                "Weapon Swap>Sword, Weapon Swap>Staff");

            // Main hand and off hand live in the same set.
            Check("swap: off hand is not a swap", Swaps(ParseLines(null, "Sword 2 > 3", "Focus 4 > 5").Steps), "");
            Check("swap: off hand named as the main hand is not a swap", Swaps(ParseLines(null, "Sword 4", "Focus 5 > Sword 2").Steps), "");

            // Kit back to weapon: only after the wrap in this order, always in the other.
            var catalog = new FakeCatalog();
            var kit = catalog.Add("Flamethrower", "Utility");
            catalog.Kit(kit, 2, catalog.Add("Flame Blast", "Weapon_2"));
            Check("swap: kit then weapon on wrap", Swaps(ParseLines(catalog, "Spear 3", "Flamethrower 2").Steps),
                "Stow Flamethrower>Spear (loop), Flamethrower>Flamethrower");
            Check("swap: leaving a kit mid rotation", Swaps(ParseLines(catalog, "Flamethrower 2", "Spear 3").Steps),
                "Flamethrower>Flamethrower, Stow Flamethrower>Spear");

            // Icons: the game's stow arrow for a kit; the swap arrow for a weapon swap.
            var stow = ParseLines(catalog, "Flamethrower 2", "Spear 3").Steps.First(s => s.Name == "Stow Flamethrower");
            Check("swap: stow uses the game icon", stow.IconUrl.EndsWith("/60975.png"), true);
            var toStaff = ParseLines(catalog, "Sword 2", "Staff 2").Steps.First(s => s.IsSwap && s.SwapTo == "Staff");
            Check("swap: weapon swap has the swap arrow", toStaff.IconUrl, RotationDslParser.SwapIcon);

            var engine = new RotationEngine();
            engine.LoadSteps(ParseLines(null, "Staff 2", "Sword 2").Steps);
            Check("swap: loop-only step is not shown at the start", Now(engine), "Staff 2");
            Check("swap: progress ignores the hidden step", engine.Progress, "1/3");
            engine.HandleSlot(LogicalSlot.Weapon2);
            engine.HandleSlot(LogicalSlot.WeaponSwap);
            engine.HandleSlot(LogicalSlot.Weapon2);
            Check("swap: asked for after wrapping", Now(engine), "Weapon Swap");
            engine.Reset();
            Check("swap: reset goes back to the real start", Now(engine), "Staff 2");
        }

        private static void SlotOverrideWins()
        {
            var profile = new RotationProfile
            {
                Lines = new List<RotationLine> { new RotationLine { Sequence = "Morph Skill: Obliterate > Flamethrower 2" } }
            };
            profile.SlotOverrides[RotationDslParser.NormalizeKey("Obliterate")] = "Profession3";
            profile.SlotOverrides[RotationDslParser.NormalizeKey("Flamethrower")] = "Utility2";

            var catalog = new FakeCatalog();
            var kit = catalog.Add("Flamethrower", "Utility");
            catalog.Kit(kit, 2, catalog.Add("Flame Blast", "Weapon_2"));

            Check("override: manual slots applied", Slots(new RotationDslParser(catalog).Parse(profile)), "F3 U2 2");
        }

        private static void GuideTextBecomesLines()
        {
            var ritualist = RotationDslParser.ImportGuideText(
                "Shroud Combo\n\nShroud 3 > 2 > 4 > 5 > 1 + F2/F3/F4 > Exit Shroud\nWeapon Skill Rotation\n\nStaff 2 > 3 > 4 > 5 > Swap\nSword 2 > 2 > 4 > 4 > 5 > 5\n");
            Check("import: ritualist line count", ritualist.Count, 3);
            Check("import: first heading is a label", ritualist[0].Label, "Shroud Combo");
            Check("import: second heading is a label", ritualist[2].Label, "Weapon Skill Rotation");
            Check("import: sequence kept", ritualist[1].Sequence, "Staff 2 > 3 > 4 > 5 > Swap");

            var amalgam = RotationDslParser.ImportGuideText(
                "Flux State > Evolve (F5)\nPlasmatic State\nMorph Skill: Obliterate\nSpear 3 > 2 > 5\nFlamethrower 2 > 3 > 5 > 4\nMorph Skill: Demolish/Shred");
            Check("import: amalgam line count", amalgam.Count, 6);
            Check("import: a skill on its own row is not a heading", amalgam[1].Sequence, "Plasmatic State");

            var opener = RotationDslParser.ImportGuideText("Opener\n\nStaff 5 > 4\nLoop\n\nSword 2 > 3");
            Check("import: opener line does not loop", opener[0].Loop, false);
            Check("import: loop line loops", opener[1].Loop, true);
        }

        // ------------------------------------------------------------------ engine

        private static RotationEngine EngineFor(params RotationLine[] lines)
        {
            var engine = new RotationEngine();
            engine.LoadSteps(new RotationDslParser(null).Parse(new RotationProfile { Lines = lines.ToList() }).Steps);
            return engine;
        }

        private static string Now(RotationEngine engine) => engine.GetUpcomingSteps(1)[0].Name;

        private static void QueueAdvancesSkipsAndResets()
        {
            var engine = EngineFor(new RotationLine { Sequence = "Sword 2 > 2 > 4 > 5 > Swap" });

            Check("queue: starts at first step", Now(engine), "Sword 2");
            Check("queue: unrelated key ignored", engine.HandleSlot(LogicalSlot.Heal), false);
            engine.HandleSlot(LogicalSlot.Weapon2);
            Check("queue: same key twice needs two presses", Now(engine), "Sword 2");
            engine.HandleSlot(LogicalSlot.Weapon2);
            Check("queue: advanced", Now(engine), "Sword 4");
            engine.HandleSlot(LogicalSlot.Weapon5);
            Check("queue: pressing the next key skips one", Now(engine), "Weapon Swap");
            Check("queue: cannot skip two", EngineFor(new RotationLine { Sequence = "Sword 2 > 3 > 4 > 5" }).HandleSlot(LogicalSlot.Weapon4), false);
            engine.HandleSlot(LogicalSlot.WeaponSwap);
            Check("queue: wraps around", Now(engine), "Sword 2");

            engine.HandleSlot(LogicalSlot.Weapon2);
            engine.Update(TimeSpan.FromSeconds(4), isInCombat: false);
            Check("queue: no reset before the delay", engine.CurrentIndex, 1);
            engine.Update(TimeSpan.FromSeconds(4), isInCombat: true);
            engine.Update(TimeSpan.FromSeconds(4), isInCombat: false);
            Check("queue: combat restarts the countdown", engine.CurrentIndex, 1);
            engine.Update(TimeSpan.FromSeconds(2), isInCombat: false);
            Check("queue: resets out of combat", engine.CurrentIndex, 0);

            engine.Skip();
            Check("queue: manual skip", engine.CurrentIndex, 1);
            engine.Reset();
            Check("queue: manual reset", engine.CurrentIndex, 0);
            Check("queue: preview is in play order", string.Join(",", engine.GetUpcomingSteps(6).Select(s => s.Name)),
                "Sword 2,Sword 2,Sword 4,Sword 5,Weapon Swap,Sword 2");
        }

        private static void OpenerLinesPlayOnce()
        {
            var engine = EngineFor(
                new RotationLine { Sequence = "Staff 5 > 4", Loop = false },
                new RotationLine { Sequence = "Sword 2 > 3" });

            foreach (var slot in new[] { LogicalSlot.Weapon5, LogicalSlot.Weapon4, LogicalSlot.Weapon2, LogicalSlot.Weapon3 })
                engine.HandleSlot(slot);
            Check("opener: skipped on the second pass", Now(engine), "Sword 2");
            Check("opener: preview skips it too", string.Join(",", engine.GetUpcomingSteps(3).Select(s => s.Name)), "Sword 2,Sword 3,Sword 2");

            engine.Reset();
            Check("opener: back after a reset", Now(engine), "Staff 5");
        }

        private static void StepsWithoutAKeyNeverBlock()
        {
            var engine = EngineFor(new RotationLine { Sequence = "Sword 2 > Mystery Skill > Another Mystery > Sword 3 > Sword 4" });

            engine.HandleSlot(LogicalSlot.Weapon2);
            Check("no key: unknown step is shown", Now(engine), "Mystery Skill");
            engine.HandleSlot(LogicalSlot.Weapon3);
            Check("no key: walked over when the next known key is pressed", Now(engine), "Sword 4");
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Compact view of a parse: slot of each step, lines separated by "|".</summary>
        private static string Slots(ParseResult result)
        {
            return string.Join(" | ", result.Steps.GroupBy(s => s.LineIndex)
                .Select(g => string.Join(" ", g.Select(s => SlotNames.Short(s.Slots)))));
        }

        private static void Check<T>(string name, T actual, T expected)
        {
            if (EqualityComparer<T>.Default.Equals(actual, expected))
            {
                _passed++;
                return;
            }
            _failed++;
            Console.WriteLine($"FAIL {name}\n     expected: {expected}\n     actual:   {actual}");
        }

        private class FakeCatalog : ISkillLookup
        {
            private readonly List<CachedSkill> _skills = new List<CachedSkill>();
            private readonly Dictionary<string, CachedSkill> _weaponSlots = new Dictionary<string, CachedSkill>();

            public CachedSkill Add(string name, string slot)
            {
                var skill = new CachedSkill { Id = _skills.Count + 1, Name = name, Slot = slot, IconUrl = "icon://" + name };
                _skills.Add(skill);
                return skill;
            }

            public void Weapon(string weapon, int number, string skillName) => _weaponSlots[weapon.ToLowerInvariant() + number] = FindByName(null, skillName);

            public void Kit(CachedSkill kit, int number, CachedSkill child)
            {
                child.BundleParentId = kit.Id;
                child.BundleSlot = number;
            }

            public CachedSkill FindByName(string profession, string name) =>
                _skills.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

            public CachedSkill FindWeaponSlot(string profession, string weapon, int slotNumber) =>
                _weaponSlots.TryGetValue(weapon.ToLowerInvariant() + slotNumber, out var skill) ? skill : null;

            public CachedSkill FindContextSlot(string profession, string context, int slotNumber)
            {
                var entry = FindContextEntry(profession, context);
                return entry == null ? null : _skills.FirstOrDefault(s => s.BundleParentId == entry.Id && s.BundleSlot == slotNumber);
            }

            public CachedSkill FindContextEntry(string profession, string context)
            {
                var skill = FindByName(profession, context);
                return skill != null && _skills.Any(s => s.BundleParentId == skill.Id) ? skill : null;
            }
        }
    }
}
