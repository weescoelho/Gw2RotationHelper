using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Gw2RotationHelper.Models;
using Gw2RotationHelper.Services;

namespace Gw2RotationHelper.Parsers
{
    public class ParseResult
    {
        public List<RotationStep> Steps { get; set; } = new List<RotationStep>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public class RotationDslParser
    {
        private readonly SkillCatalogService _skillCatalog;
        private static readonly Regex SlotOnlyRegex = new Regex(@"^\s*(\d+)\s*$", RegexOptions.Compiled);
        private static readonly Regex NamedSlotRegex = new Regex(@"^\s*(.+?)\s+(\d+)\s*$", RegexOptions.Compiled);

        public RotationDslParser(SkillCatalogService skillCatalog)
        {
            _skillCatalog = skillCatalog;
        }

        public ParseResult Parse(string profession, string text)
        {
            var result = new ParseResult();
            if (string.IsNullOrWhiteSpace(text)) return result;

            var rawTokens = SplitTokens(text);
            string currentContext = null;
            bool contextIsKit = false;

            foreach (var raw in rawTokens)
            {
                var token = NormalizeToken(raw);
                if (string.IsNullOrWhiteSpace(token)) continue;

                if (token.Contains("/"))
                {
                    var parts = token.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(p => NormalizeToken(p)).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
                    if (parts.Count > 0)
                    {
                        var step = BuildNameStep(profession, parts[0], raw);
                        for (int i = 1; i < parts.Count; i++)
                        {
                            var alt = _skillCatalog?.ResolveByName(profession, parts[i]);
                            step.AlternativeNames.Add(alt?.Name ?? parts[i]);
                            if (alt != null) step.AlternativeSkillIds.Add(alt.Id);
                        }
                        result.Steps.Add(step);
                    }
                    continue;
                }

                var named = NamedSlotRegex.Match(token);
                if (named.Success)
                {
                    var namePart = named.Groups[1].Value.Trim();
                    var slotNum = int.Parse(named.Groups[2].Value);
                    var isKit = LooksLikeKit(namePart);
                    var isWeapon = LooksLikeWeapon(namePart);

                    if (isKit || isWeapon)
                    {
                        if (isKit && (!string.Equals(currentContext, namePart, StringComparison.OrdinalIgnoreCase) || !contextIsKit))
                            result.Steps.Add(BuildKitEquipStep(profession, namePart, raw));
                        currentContext = namePart;
                        contextIsKit = isKit;
                        result.Steps.Add(BuildWeaponOrKitSlotStep(profession, namePart, slotNum, isKit, raw));
                        continue;
                    }

                    var weaponResolved = _skillCatalog?.ResolveWeaponSlot(profession, namePart, slotNum);
                    var kitResolved = weaponResolved == null ? _skillCatalog?.ResolveKitSlot(profession, namePart, slotNum) : null;
                    if (weaponResolved != null || kitResolved != null)
                    {
                        var kit = kitResolved != null && weaponResolved == null;
                        if (kit && (!string.Equals(currentContext, namePart, StringComparison.OrdinalIgnoreCase) || !contextIsKit))
                            result.Steps.Add(BuildKitEquipStep(profession, namePart, raw));
                        currentContext = namePart;
                        contextIsKit = kit;
                        result.Steps.Add(BuildResolvedSlotStep(namePart, slotNum, raw, weaponResolved ?? kitResolved));
                        continue;
                    }
                }

                var slotOnly = SlotOnlyRegex.Match(token);
                if (slotOnly.Success && !string.IsNullOrWhiteSpace(currentContext))
                {
                    result.Steps.Add(BuildWeaponOrKitSlotStep(profession, currentContext, int.Parse(slotOnly.Groups[1].Value), contextIsKit, raw));
                    continue;
                }

                result.Steps.Add(BuildNameStep(profession, token, raw));
            }

            foreach (var step in result.Steps.Where(s => s.IsUnknown))
                result.Warnings.Add($"Unresolved token: {step.SourceToken}");

            return result;
        }

        private static List<string> SplitTokens(string text)
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var tokens = new List<string>();
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;
                foreach (var part in trimmed.Split('>'))
                {
                    var p = part.Trim();
                    if (!string.IsNullOrWhiteSpace(p)) tokens.Add(p);
                }
            }
            return tokens;
        }

        private static string NormalizeToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var s = raw.Trim();
            s = Regex.Replace(s, @"^(Morph\s+Skill|Toolbelt|Elite\s+Skill|Utility\s+Skill|Heal\s+Skill|Profession\s+Skill)\s*:\s*", "", RegexOptions.IgnoreCase).Trim();
            s = Regex.Replace(s, @"\s*\([^)]*\)\s*", " ").Trim();
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        private static bool LooksLikeWeapon(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string[] weapons = { "Spear", "Sword", "Axe", "Mace", "Dagger", "Scepter", "Focus", "Shield", "Torch", "Warhorn",
                "Greatsword", "Hammer", "Longbow", "Shortbow", "Rifle", "Pistol", "Staff", "Trident", "Speargun", "Harpoon Gun", "Harpoon" };
            return weapons.Any(w => string.Equals(w, name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static bool LooksLikeKit(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var n = name.Trim();
            if (n.EndsWith("Kit", StringComparison.OrdinalIgnoreCase)) return true;
            string[] kits = { "Flamethrower", "Bomb", "Grenade", "Med Kit", "Elixir Gun", "Tool Kit", "Mortar", "Bomb Kit", "Grenade Kit" };
            return kits.Any(k => string.Equals(k, n, StringComparison.OrdinalIgnoreCase) || n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private RotationStep BuildNameStep(string profession, string name, string raw)
        {
            var resolved = _skillCatalog?.ResolveByName(profession, name);
            if (resolved != null)
            {
                return new RotationStep
                {
                    Name = resolved.Name,
                    Slot = MapApiSlotToLogical(resolved.Slot),
                    SkillId = resolved.Id,
                    IconUrl = resolved.IconUrl ?? string.Empty,
                    SourceToken = raw.Trim(),
                    IsUnknown = false
                };
            }
            return new RotationStep { Name = name, Slot = GuessSlotFromName(name), SourceToken = raw.Trim(), IsUnknown = true };
        }

        private RotationStep BuildKitEquipStep(string profession, string kitName, string raw)
        {
            var resolved = _skillCatalog?.ResolveByName(profession, kitName) ?? _skillCatalog?.ResolveByName(profession, kitName + " Kit");
            if (resolved != null)
            {
                return new RotationStep
                {
                    Name = resolved.Name,
                    Slot = MapApiSlotToLogical(resolved.Slot),
                    SkillId = resolved.Id,
                    IconUrl = resolved.IconUrl ?? string.Empty,
                    SourceToken = raw.Trim(),
                    WeaponOrKit = kitName,
                    IsUnknown = false
                };
            }
            return new RotationStep { Name = kitName, Slot = "Utility", SourceToken = raw.Trim(), WeaponOrKit = kitName, IsUnknown = true };
        }

        private RotationStep BuildWeaponOrKitSlotStep(string profession, string contextName, int slotNum, bool isKit, string raw)
        {
            var resolved = isKit ? _skillCatalog?.ResolveKitSlot(profession, contextName, slotNum)
                                 : _skillCatalog?.ResolveWeaponSlot(profession, contextName, slotNum);
            return BuildResolvedSlotStep(contextName, slotNum, raw, resolved);
        }

        private static RotationStep BuildResolvedSlotStep(string contextName, int slotNum, string raw, CachedSkill resolved)
        {
            if (resolved != null)
            {
                return new RotationStep
                {
                    Name = resolved.Name,
                    Slot = MapApiSlotToLogical(resolved.Slot),
                    SkillId = resolved.Id,
                    IconUrl = resolved.IconUrl ?? string.Empty,
                    SourceToken = raw.Trim(),
                    WeaponOrKit = contextName,
                    IsUnknown = false
                };
            }
            return new RotationStep
            {
                Name = $"{contextName} {slotNum}",
                Slot = slotNum >= 1 && slotNum <= 5 ? $"Weapon{slotNum}" : string.Empty,
                SourceToken = raw.Trim(),
                WeaponOrKit = contextName,
                IsUnknown = true
            };
        }

        private static string GuessSlotFromName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var n = name.Trim().ToLowerInvariant();
            if (n.Contains("dodge")) return "Dodge";
            if (n.Contains("weapon swap") || n.Contains("swap weapons")) return "WeaponSwap";
            return string.Empty;
        }

        private static string MapApiSlotToLogical(string apiSlot)
        {
            if (string.IsNullOrWhiteSpace(apiSlot)) return string.Empty;
            switch (apiSlot)
            {
                case "Weapon_1": return "Weapon1";
                case "Weapon_2": return "Weapon2";
                case "Weapon_3": return "Weapon3";
                case "Weapon_4": return "Weapon4";
                case "Weapon_5": return "Weapon5";
                case "Profession_1": return "Profession1";
                case "Profession_2": return "Profession2";
                case "Profession_3": return "Profession3";
                case "Profession_4": return "Profession4";
                case "Profession_5": return "Profession5";
                case "Profession_6": return "Profession6";
                case "Profession_7": return "Profession7";
                case "Heal": return "Heal";
                case "Utility": return "Utility";
                case "Elite": return "Elite";
                default: return apiSlot.Replace("_", "");
            }
        }
    }
}
