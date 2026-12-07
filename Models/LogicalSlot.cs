using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Gw2RotationHelper.Models
{
    /// <summary>A skill bar position. This is what a rotation step is really about: which key to press.</summary>
    public enum LogicalSlot
    {
        None = 0,
        Weapon1, Weapon2, Weapon3, Weapon4, Weapon5,
        Heal, Utility1, Utility2, Utility3, Elite,
        Profession1, Profession2, Profession3, Profession4, Profession5,
        WeaponSwap, Dodge
    }

    public static class SlotNames
    {
        public static readonly LogicalSlot[] Utilities = { LogicalSlot.Utility1, LogicalSlot.Utility2, LogicalSlot.Utility3 };

        /// <summary>Every slot a user can assign to a step, in skill bar order.</summary>
        public static readonly LogicalSlot[] Assignable =
        {
            LogicalSlot.Weapon1, LogicalSlot.Weapon2, LogicalSlot.Weapon3, LogicalSlot.Weapon4, LogicalSlot.Weapon5,
            LogicalSlot.Heal, LogicalSlot.Utility1, LogicalSlot.Utility2, LogicalSlot.Utility3, LogicalSlot.Elite,
            LogicalSlot.Profession1, LogicalSlot.Profession2, LogicalSlot.Profession3, LogicalSlot.Profession4, LogicalSlot.Profession5,
            LogicalSlot.WeaponSwap, LogicalSlot.Dodge
        };

        private static readonly Regex NumberedRegex = new Regex(
            @"^(f|u|w|utility|util|weapon|profession|prof)\s*(\d)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static LogicalSlot Weapon(int n) => n >= 1 && n <= 5 ? LogicalSlot.Weapon1 + (n - 1) : LogicalSlot.None;
        public static LogicalSlot Utility(int n) => n >= 1 && n <= 3 ? LogicalSlot.Utility1 + (n - 1) : LogicalSlot.None;
        public static LogicalSlot Profession(int n) => n >= 1 && n <= 5 ? LogicalSlot.Profession1 + (n - 1) : LogicalSlot.None;

        /// <summary>
        /// Skill bar digit as guides write it: 1-5 weapon, 6 heal, 7-9 utilities, 0 elite.
        /// This is the bar position, not the key the user has bound to it.
        /// </summary>
        public static LogicalSlot FromBarDigit(int digit)
        {
            if (digit >= 1 && digit <= 5) return Weapon(digit);
            if (digit == 6) return LogicalSlot.Heal;
            if (digit >= 7 && digit <= 9) return Utility(digit - 6);
            if (digit == 0) return LogicalSlot.Elite;
            return LogicalSlot.None;
        }

        /// <summary>Parses slot keywords such as "F2", "U1", "Utility 3", "Heal", "Elite", "Swap", "Dodge".</summary>
        public static bool TryParse(string text, out LogicalSlot slot)
        {
            slot = LogicalSlot.None;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var t = Regex.Replace(text.Trim(), @"\s+", " ");

            var m = NumberedRegex.Match(t);
            if (m.Success)
            {
                int n = m.Groups[2].Value[0] - '0';
                switch (m.Groups[1].Value.ToLowerInvariant())
                {
                    case "f": case "profession": case "prof": slot = Profession(n); break;
                    case "u": case "utility": case "util": slot = Utility(n); break;
                    default: slot = Weapon(n); break;
                }
                return slot != LogicalSlot.None;
            }

            switch (t.ToLowerInvariant())
            {
                case "heal": case "healing": case "heal skill": case "healing skill": slot = LogicalSlot.Heal; break;
                case "elite": case "elite skill": slot = LogicalSlot.Elite; break;
                case "swap": case "weapon swap": case "swap weapons": case "swap weapon": case "weaponswap": slot = LogicalSlot.WeaponSwap; break;
                case "dodge": case "dodge roll": slot = LogicalSlot.Dodge; break;
                default:
                    // Enum.TryParse also accepts numbers ("3" -> Weapon3); only names are wanted here.
                    if (!char.IsDigit(t[0]) && t[0] != '-' && t[0] != '+'
                        && Enum.TryParse(t.Replace(" ", ""), true, out LogicalSlot parsed) && Enum.IsDefined(typeof(LogicalSlot), parsed))
                        slot = parsed;
                    break;
            }
            return slot != LogicalSlot.None;
        }

        /// <summary>Compact label used when there is no icon to show ("3", "F2", "U1", "Swap").</summary>
        public static string Short(LogicalSlot slot)
        {
            if (slot >= LogicalSlot.Weapon1 && slot <= LogicalSlot.Weapon5) return ((int)(slot - LogicalSlot.Weapon1) + 1).ToString();
            if (slot >= LogicalSlot.Utility1 && slot <= LogicalSlot.Utility3) return "U" + ((int)(slot - LogicalSlot.Utility1) + 1);
            if (slot >= LogicalSlot.Profession1 && slot <= LogicalSlot.Profession5) return "F" + ((int)(slot - LogicalSlot.Profession1) + 1);
            switch (slot)
            {
                case LogicalSlot.Heal: return "Heal";
                case LogicalSlot.Elite: return "Elite";
                case LogicalSlot.WeaponSwap: return "Swap";
                case LogicalSlot.Dodge: return "Dodge";
                default: return "?";
            }
        }

        public static string Short(IList<LogicalSlot> slots)
        {
            if (slots == null || slots.Count == 0) return "?";
            if (slots.Count == 1) return Short(slots[0]);
            if (IsAnyUtility(slots)) return "U";
            var parts = new List<string>();
            foreach (var s in slots) parts.Add(Short(s));
            return string.Join("/", parts);
        }

        public static bool IsAnyUtility(IList<LogicalSlot> slots)
        {
            return slots != null && slots.Count == 3
                && slots.Contains(LogicalSlot.Utility1) && slots.Contains(LogicalSlot.Utility2) && slots.Contains(LogicalSlot.Utility3);
        }
    }
}
