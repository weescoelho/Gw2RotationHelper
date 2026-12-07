using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Gw2RotationHelper.Models;

namespace Gw2RotationHelper.Services
{
    /// <summary>A physical input: a keyboard key or a mouse button, plus held modifiers.</summary>
    public struct InputBind : IEquatable<InputBind>
    {
        public bool IsMouse;
        /// <summary>Windows virtual-key code (also the value of the XNA Keys enum for keyboard keys).</summary>
        public int Vk;
        /// <summary>Bit mask of <see cref="Gw2InputBinds.ModShift"/>, ModCtrl and ModAlt.</summary>
        public int Mods;

        public InputBind(bool isMouse, int vk, int mods) { IsMouse = isMouse; Vk = vk; Mods = mods; }

        public bool Equals(InputBind other) => IsMouse == other.IsMouse && Vk == other.Vk && Mods == other.Mods;
        public override bool Equals(object obj) => obj is InputBind other && Equals(other);
        public override int GetHashCode() => (IsMouse ? 1 << 20 : 0) ^ (Vk << 4) ^ Mods;
    }

    /// <summary>
    /// Reads the key bindings file Guild Wars 2 writes from Options > Control Options > Export.
    ///
    /// Actions are identified by their numeric id only. The "name" attribute is translated to the
    /// client language ("Healing Skill", "Habilidade de Cura", ...) and is never read.
    /// </summary>
    public static class Gw2InputBinds
    {
        public const int ModShift = 1;
        public const int ModCtrl = 2;
        public const int ModAlt = 4;

        public const int VkLeftMouse = 0x01;
        public const int VkRightMouse = 0x02;
        public const int VkMiddleMouse = 0x04;
        public const int VkMouse4 = 0x05;
        public const int VkMouse5 = 0x06;

        /// <summary>Language independent action id -> skill bar slot.</summary>
        public static LogicalSlot MapActionId(int id)
        {
            switch (id)
            {
                case 6: return LogicalSlot.Dodge;
                case 17: return LogicalSlot.WeaponSwap;
                case 18: return LogicalSlot.Weapon1;
                case 19: return LogicalSlot.Weapon2;
                case 20: return LogicalSlot.Weapon3;
                case 21: return LogicalSlot.Weapon4;
                case 22: return LogicalSlot.Weapon5;
                case 23: return LogicalSlot.Heal;
                case 24: return LogicalSlot.Utility1;
                case 25: return LogicalSlot.Utility2;
                case 26: return LogicalSlot.Utility3;
                case 27: return LogicalSlot.Elite;
                case 28: return LogicalSlot.Profession1;
                case 29: return LogicalSlot.Profession2;
                case 30: return LogicalSlot.Profession3;
                case 31: return LogicalSlot.Profession4;
                case 79: return LogicalSlot.Profession5;
                default: return LogicalSlot.None;
            }
        }

        /// <summary>The bindings of a fresh GW2 install.</summary>
        public static Dictionary<LogicalSlot, List<InputBind>> Defaults()
        {
            var map = new Dictionary<LogicalSlot, List<InputBind>>();
            Action<LogicalSlot, int> add = (slot, vk) => map[slot] = new List<InputBind> { new InputBind(false, vk, 0) };
            add(LogicalSlot.Weapon1, 0x31); add(LogicalSlot.Weapon2, 0x32); add(LogicalSlot.Weapon3, 0x33);
            add(LogicalSlot.Weapon4, 0x34); add(LogicalSlot.Weapon5, 0x35);
            add(LogicalSlot.Heal, 0x36);
            add(LogicalSlot.Utility1, 0x37); add(LogicalSlot.Utility2, 0x38); add(LogicalSlot.Utility3, 0x39);
            add(LogicalSlot.Elite, 0x30);
            add(LogicalSlot.Profession1, 0x70); add(LogicalSlot.Profession2, 0x71); add(LogicalSlot.Profession3, 0x72);
            add(LogicalSlot.Profession4, 0x73); add(LogicalSlot.Profession5, 0x74);
            add(LogicalSlot.WeaponSwap, 0xC0);
            add(LogicalSlot.Dodge, 0x56);
            return map;
        }

        public static Dictionary<LogicalSlot, List<InputBind>> ParseFile(string path, out int actionsRead)
        {
            return Parse(XDocument.Load(path), out actionsRead);
        }

        /// <summary>
        /// Returns the complete slot map: exported actions on top of the defaults.
        /// GW2 only writes what differs from the defaults, so a missing action (or a missing primary
        /// device attribute) keeps its default, while device="None" means the user unbound it.
        /// </summary>
        public static Dictionary<LogicalSlot, List<InputBind>> Parse(XDocument doc, out int actionsRead)
        {
            var map = Defaults();
            actionsRead = 0;
            if (doc == null) return map;

            foreach (var el in doc.Descendants().Where(x => string.Equals(x.Name.LocalName, "action", StringComparison.OrdinalIgnoreCase)))
            {
                if (!int.TryParse((string)el.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                var slot = MapActionId(id);
                if (slot == LogicalSlot.None) continue;
                actionsRead++;

                var binds = new List<InputBind>();

                if (el.Attribute("device") == null)
                {
                    binds.AddRange(map[slot]); // primary untouched: default still applies
                }
                else if (TryReadBind(el, "device", "button", "mod", out var primary))
                {
                    binds.Add(primary);
                }

                if (TryReadBind(el, "device2", "button2", "mod2", out var secondary) && !binds.Contains(secondary))
                    binds.Add(secondary);

                map[slot] = binds;
            }
            return map;
        }

        private static bool TryReadBind(XElement el, string deviceAttr, string buttonAttr, string modAttr, out InputBind bind)
        {
            bind = default(InputBind);
            var device = ((string)el.Attribute(deviceAttr) ?? string.Empty).Trim();
            if (!int.TryParse((string)el.Attribute(buttonAttr), NumberStyles.Integer, CultureInfo.InvariantCulture, out var button)) return false;
            int.TryParse((string)el.Attribute(modAttr), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mods);

            int vk;
            bool mouse;
            if (string.Equals(device, "Keyboard", StringComparison.OrdinalIgnoreCase)) { mouse = false; vk = Gw2KeyToVk(button); }
            else if (string.Equals(device, "Mouse", StringComparison.OrdinalIgnoreCase)) { mouse = true; vk = Gw2MouseToVk(button); }
            else return false;

            if (vk == 0) return false;
            bind = new InputBind(mouse, vk, mods & (ModShift | ModCtrl | ModAlt));
            return true;
        }

        /// <summary>GW2 mouse button index -> virtual key. Buttons beyond the fifth cannot be observed.</summary>
        public static int Gw2MouseToVk(int button)
        {
            switch (button)
            {
                case 0: return VkLeftMouse;
                case 1: return VkMiddleMouse;
                case 2: return VkRightMouse;
                case 3: return VkMouse4;
                case 4: return VkMouse5;
                default: return 0;
            }
        }

        /// <summary>
        /// GW2 has its own key numbering. Letters and the digit row happen to match ASCII;
        /// everything else (modifiers, punctuation, F keys, numpad) does not.
        /// </summary>
        public static int Gw2KeyToVk(int code)
        {
            if (code >= 48 && code <= 57) return code;                 // 0-9
            if (code >= 65 && code <= 90) return code;                 // A-Z
            if (code >= 32 && code <= 43) return 0x70 + (code - 32);   // F1-F12
            if (code >= 95 && code <= 104) return 0x60 + (code - 95);  // Numpad 0-9
            if (code >= 112 && code <= 123) return 0x7C + (code - 112); // F13-F24
            switch (code)
            {
                case 0: return 0xA4;   // Left Alt
                case 1: return 0xA2;   // Left Ctrl
                case 2: return 0xA0;   // Left Shift
                case 3: return 0xDE;   // '
                case 4: return 0xDC;   // # / \
                case 5: return 0x14;   // Caps Lock
                case 6: return 0xBC;   // ,
                case 7: return 0xBD;   // -
                case 8: return 0xBB;   // =
                case 9: return 0x1B;   // Escape
                case 10: return 0xDB;  // [
                case 11: return 0x90;  // Num Lock
                case 12: return 0xBE;  // .
                case 13: return 0xDD;  // ]
                case 14: return 0xBA;  // ;
                case 15: return 0xBF;  // /
                case 16: return 0x2C;  // Print Screen
                case 17: return 0xC0;  // `
                case 18: return 0x08;  // Backspace
                case 19: return 0x2E;  // Delete
                case 20: return 0x0D;  // Enter
                case 21: return 0x20;  // Space
                case 22: return 0x09;  // Tab
                case 23: return 0x23;  // End
                case 24: return 0x24;  // Home
                case 25: return 0x2D;  // Insert
                case 26: return 0x22;  // Page Down
                case 27: return 0x21;  // Page Up
                case 28: return 0x28;  // Down
                case 29: return 0x25;  // Left
                case 30: return 0x27;  // Right
                case 31: return 0x26;  // Up
                case 91: return 0x6B;  // Numpad +
                case 92: return 0x6E;  // Numpad .
                case 93: return 0x6F;  // Numpad /
                case 94: return 0x6A;  // Numpad *
                case 105: return 0x0D; // Numpad Enter
                case 106: return 0x6D; // Numpad -
                case 109: return 0xA5; // Right Alt
                case 110: return 0xA3; // Right Ctrl
                case 111: return 0xE2; // Backslash (ISO)
                case 135: return 0xA1; // Right Shift
                default: return 0;
            }
        }

        public static string Format(InputBind bind)
        {
            var prefix = string.Empty;
            if ((bind.Mods & ModCtrl) != 0) prefix += "Ctrl+";
            if ((bind.Mods & ModAlt) != 0) prefix += "Alt+";
            if ((bind.Mods & ModShift) != 0) prefix += "Shift+";
            return prefix + (bind.IsMouse ? FormatMouse(bind.Vk) : FormatKey(bind.Vk));
        }

        private static string FormatMouse(int vk)
        {
            switch (vk)
            {
                case VkLeftMouse: return "LMB";
                case VkRightMouse: return "RMB";
                case VkMiddleMouse: return "MMB";
                case VkMouse4: return "M4";
                case VkMouse5: return "M5";
                default: return "M?";
            }
        }

        private static string FormatKey(int vk)
        {
            if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A)) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1);
            if (vk >= 0x60 && vk <= 0x69) return "Num" + (vk - 0x60);
            switch (vk)
            {
                case 0xA0: return "LShift";
                case 0xA1: return "RShift";
                case 0xA2: return "LCtrl";
                case 0xA3: return "RCtrl";
                case 0xA4: return "LAlt";
                case 0xA5: return "RAlt";
                case 0x08: return "Bksp";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x14: return "Caps";
                case 0x1B: return "Esc";
                case 0x20: return "Space";
                case 0x21: return "PgUp";
                case 0x22: return "PgDn";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "Left";
                case 0x26: return "Up";
                case 0x27: return "Right";
                case 0x28: return "Down";
                case 0x2C: return "PrtSc";
                case 0x2D: return "Ins";
                case 0x2E: return "Del";
                case 0x6A: return "Num*";
                case 0x6B: return "Num+";
                case 0x6D: return "Num-";
                case 0x6E: return "Num.";
                case 0x6F: return "Num/";
                case 0x90: return "NumLk";
                case 0xBA: return ";";
                case 0xBB: return "=";
                case 0xBC: return ",";
                case 0xBD: return "-";
                case 0xBE: return ".";
                case 0xBF: return "/";
                case 0xC0: return "`";
                case 0xDB: return "[";
                case 0xDC: return "\\";
                case 0xDD: return "]";
                case 0xDE: return "'";
                case 0xE2: return "\\";
                default: return "Key" + vk;
            }
        }
    }
}
