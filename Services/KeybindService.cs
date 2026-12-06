using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blish_HUD;
using Microsoft.Xna.Framework.Input;

namespace Gw2RotationHelper.Services
{
    public enum LogicalSlot
    {
        None = 0,
        Weapon1, Weapon2, Weapon3, Weapon4, Weapon5,
        Heal, Utility1, Utility2, Utility3, Elite,
        Profession1, Profession2, Profession3, Profession4, Profession5,
        WeaponSwap, Dodge
    }

    public class KeybindService : IDisposable
    {
        private static readonly Logger Logger = Logger.GetLogger<KeybindService>();
        private readonly object _sync = new object();
        private readonly Dictionary<LogicalSlot, Keys> _slotToKey = new Dictionary<LogicalSlot, Keys>();
        private readonly Dictionary<Keys, LogicalSlot> _keyToSlot = new Dictionary<Keys, LogicalSlot>();
        private FileSystemWatcher _watcher;
        private string _status = "Keybinds: defaults";
        private DateTime _lastReload = DateTime.MinValue;

        public string Status { get { lock (_sync) return _status; } }
        public event EventHandler KeybindsChanged;

        public KeybindService() { ApplyDefaults(); }

        public void Initialize()
        {
            TryLoadFromGw2();
            StartWatcher();
        }

        public Keys GetKey(LogicalSlot slot) { lock (_sync) { return _slotToKey.TryGetValue(slot, out var key) ? key : Keys.None; } }
        public LogicalSlot GetSlot(Keys key) { lock (_sync) { return _keyToSlot.TryGetValue(key, out var slot) ? slot : LogicalSlot.None; } }

        public string GetLabel(LogicalSlot slot)
        {
            var key = GetKey(slot);
            return key == Keys.None ? "" : FormatKey(key);
        }

        public string GetLabelForSlotName(string slotName)
        {
            if (string.IsNullOrWhiteSpace(slotName)) return "";
            // Generic utility slot: show all utility binds instead of guessing a wrong single key
            if (string.Equals(slotName.Trim(), "Utility", StringComparison.OrdinalIgnoreCase))
                return GetUtilityLabel();

            var slot = ParseSlotName(slotName);
            if (slot == LogicalSlot.None) return "";
            return GetLabel(slot);
        }

        private string GetUtilityLabel()
        {
            var keys = new[] { GetLabel(LogicalSlot.Utility1), GetLabel(LogicalSlot.Utility2), GetLabel(LogicalSlot.Utility3) }
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Distinct()
                .ToList();
            if (keys.Count == 0) return "U";
            if (keys.Count == 1) return keys[0];
            return string.Join("/", keys);
        }

        public static LogicalSlot ParseSlotName(string slotName)
        {
            if (string.IsNullOrWhiteSpace(slotName)) return LogicalSlot.None;
            switch (slotName.Trim())
            {
                case "Weapon1": return LogicalSlot.Weapon1;
                case "Weapon2": return LogicalSlot.Weapon2;
                case "Weapon3": return LogicalSlot.Weapon3;
                case "Weapon4": return LogicalSlot.Weapon4;
                case "Weapon5": return LogicalSlot.Weapon5;
                case "Heal": return LogicalSlot.Heal;
                case "Utility1": return LogicalSlot.Utility1;
                case "Utility2": return LogicalSlot.Utility2;
                case "Utility3": return LogicalSlot.Utility3;
                case "Utility": return LogicalSlot.None; // generic: handled separately
                case "Elite": return LogicalSlot.Elite;
                case "Profession1": return LogicalSlot.Profession1;
                case "Profession2": return LogicalSlot.Profession2;
                case "Profession3": return LogicalSlot.Profession3;
                case "Profession4": return LogicalSlot.Profession4;
                case "Profession5": return LogicalSlot.Profession5;
                case "WeaponSwap": return LogicalSlot.WeaponSwap;
                case "Dodge": return LogicalSlot.Dodge;
                default: return LogicalSlot.None;
            }
        }

        public bool IsUtilitySlot(LogicalSlot slot) => slot == LogicalSlot.Utility1 || slot == LogicalSlot.Utility2 || slot == LogicalSlot.Utility3;

        public bool StepMatchesSlot(string stepSlotName, LogicalSlot pressed)
        {
            if (pressed == LogicalSlot.None || string.IsNullOrWhiteSpace(stepSlotName)) return false;

            // Generic utility slot matches any of the 3 utility keys
            if (string.Equals(stepSlotName.Trim(), "Utility", StringComparison.OrdinalIgnoreCase))
                return IsUtilitySlot(pressed);

            var stepSlot = ParseSlotName(stepSlotName);
            if (stepSlot == LogicalSlot.None) return false;
            if (stepSlot == pressed) return true;
            return false;
        }

        public void TryLoadFromGw2()
        {
            try
            {
                var dir = GetInputBindsDirectory();
                if (!Directory.Exists(dir))
                {
                    SetStatus("Keybinds: defaults (InputBinds not found - export from GW2 Options > Control Options)");
                    ApplyDefaults();
                    return;
                }

                var latest = new DirectoryInfo(dir).GetFiles("*.xml").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (latest == null)
                {
                    SetStatus("Keybinds: defaults (no InputBinds XML found - export from GW2 Options > Control Options)");
                    ApplyDefaults();
                    return;
                }

                var map = ParseInputBindsFile(latest.FullName);
                if (map.Count == 0)
                {
                    SetStatus("Keybinds: defaults (could not parse InputBinds XML)");
                    ApplyDefaults();
                    return;
                }

                ApplyMap(map);
                SetStatus($"Keybinds: loaded {map.Count} binds from {latest.Name}");
                Logger.Info($"Loaded {map.Count} keybinds from {latest.FullName}");
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to load GW2 input binds. Using defaults.");
                SetStatus("Keybinds: defaults (load error)");
                ApplyDefaults();
            }
        }

        private void StartWatcher()
        {
            try
            {
                var dir = GetInputBindsDirectory();
                var watchDir = dir;
                if (!Directory.Exists(watchDir))
                {
                    var gw2Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Guild Wars 2");
                    if (!Directory.Exists(gw2Dir)) return;
                    watchDir = gw2Dir;
                }

                _watcher = new FileSystemWatcher(watchDir)
                {
                    Filter = "*.xml",
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                    IncludeSubdirectories = true,
                    EnableRaisingEvents = true
                };
                _watcher.Changed += OnInputBindsChanged;
                _watcher.Created += OnInputBindsChanged;
                _watcher.Renamed += OnInputBindsChanged;
            }
            catch (Exception ex) { Logger.Warn(ex, "Failed to start InputBinds watcher."); }
        }

        private void OnInputBindsChanged(object sender, FileSystemEventArgs e)
        {
            try
            {
                var now = DateTime.UtcNow;
                lock (_sync)
                {
                    if ((now - _lastReload).TotalSeconds < 2) return;
                    _lastReload = now;
                }
                System.Threading.Thread.Sleep(200);
                TryLoadFromGw2();
                KeybindsChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) { Logger.Warn(ex, "Error reloading keybinds."); }
        }

        private Dictionary<LogicalSlot, Keys> ParseInputBindsFile(string path)
        {
            var result = new Dictionary<LogicalSlot, Keys>();
            var doc = XDocument.Load(path);
            foreach (var el in doc.Descendants().Where(x =>
                string.Equals(x.Name.LocalName, "action", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x.Name.LocalName, "inputbinding", StringComparison.OrdinalIgnoreCase)))
            {
                var name = (string)el.Attribute("name") ?? (string)el.Attribute("id");
                if (string.IsNullOrWhiteSpace(name)) continue;
                var slot = MapActionNameToSlot(name.Trim());
                if (slot == LogicalSlot.None) continue;
                var key = ParseKeyFromElement(el);
                if (key != Keys.None) result[slot] = key;
            }
            return result;
        }

        private static LogicalSlot MapActionNameToSlot(string actionName)
        {
            switch (actionName)
            {
                case "WeaponSkill1": return LogicalSlot.Weapon1;
                case "WeaponSkill2": return LogicalSlot.Weapon2;
                case "WeaponSkill3": return LogicalSlot.Weapon3;
                case "WeaponSkill4": return LogicalSlot.Weapon4;
                case "WeaponSkill5": return LogicalSlot.Weapon5;
                case "HealingSkill": return LogicalSlot.Heal;
                case "UtilitySkill1": return LogicalSlot.Utility1;
                case "UtilitySkill2": return LogicalSlot.Utility2;
                case "UtilitySkill3": return LogicalSlot.Utility3;
                case "EliteSkill": return LogicalSlot.Elite;
                case "ProfessionSkill1": return LogicalSlot.Profession1;
                case "ProfessionSkill2": return LogicalSlot.Profession2;
                case "ProfessionSkill3": return LogicalSlot.Profession3;
                case "ProfessionSkill4": return LogicalSlot.Profession4;
                case "ProfessionSkill5": return LogicalSlot.Profession5;
                case "SwapWeapons": return LogicalSlot.WeaponSwap;
                case "Dodge": return LogicalSlot.Dodge;
                default: return LogicalSlot.None;
            }
        }

        private static Keys ParseKeyFromElement(XElement el)
        {
            var keyAttr = (string)el.Attribute("key") ?? (string)el.Attribute("button") ?? (string)el.Attribute("keyid");
            if (string.IsNullOrWhiteSpace(keyAttr)) return Keys.None;
            if (!int.TryParse(keyAttr.Trim(), out var code)) return Keys.None;
            if (code <= 0) return Keys.None;
            return VirtualKeyToXnaKeys(code);
        }

        private static Keys VirtualKeyToXnaKeys(int vk)
        {
            if (vk >= 0x41 && vk <= 0x5A) return (Keys)vk;
            if (vk >= 0x30 && vk <= 0x39) return (Keys)vk;
            if (vk >= 0x70 && vk <= 0x87) return (Keys)(Keys.F1 + (vk - 0x70));
            if (vk >= 0x60 && vk <= 0x69) return (Keys)(Keys.NumPad0 + (vk - 0x60));
            switch (vk)
            {
                case 0x08: return Keys.Back;
                case 0x09: return Keys.Tab;
                case 0x0D: return Keys.Enter;
                case 0x10: return Keys.LeftShift;
                case 0x11: return Keys.LeftControl;
                case 0x12: return Keys.LeftAlt;
                case 0x1B: return Keys.Escape;
                case 0x20: return Keys.Space;
                case 0x21: return Keys.PageUp;
                case 0x22: return Keys.PageDown;
                case 0x23: return Keys.End;
                case 0x24: return Keys.Home;
                case 0x25: return Keys.Left;
                case 0x26: return Keys.Up;
                case 0x27: return Keys.Right;
                case 0x28: return Keys.Down;
                case 0x2D: return Keys.Insert;
                case 0x2E: return Keys.Delete;
                case 0xBA: return Keys.OemSemicolon;
                case 0xBB: return Keys.OemPlus;
                case 0xBC: return Keys.OemComma;
                case 0xBD: return Keys.OemMinus;
                case 0xBE: return Keys.OemPeriod;
                case 0xBF: return Keys.OemQuestion;
                case 0xC0: return Keys.OemTilde;
                case 0xDB: return Keys.OemOpenBrackets;
                case 0xDC: return Keys.OemPipe;
                case 0xDD: return Keys.OemCloseBrackets;
                case 0xDE: return Keys.OemQuotes;
                default: try { return (Keys)vk; } catch { return Keys.None; }
            }
        }

        private void ApplyDefaults() { ApplyMap(DefaultMap()); }

        private void ApplyMap(Dictionary<LogicalSlot, Keys> map)
        {
            lock (_sync)
            {
                var defaults = DefaultMap();
                var merged = new Dictionary<LogicalSlot, Keys>();
                foreach (var slot in defaults.Keys)
                {
                    if (map != null && map.TryGetValue(slot, out var key) && key != Keys.None) merged[slot] = key;
                    else merged[slot] = defaults[slot];
                }
                _slotToKey.Clear();
                _keyToSlot.Clear();
                foreach (var kvp in merged)
                {
                    _slotToKey[kvp.Key] = kvp.Value;
                    if (!_keyToSlot.ContainsKey(kvp.Value)) _keyToSlot[kvp.Value] = kvp.Key;
                }
            }
        }

        private static Dictionary<LogicalSlot, Keys> DefaultMap()
        {
            return new Dictionary<LogicalSlot, Keys>
            {
                { LogicalSlot.Weapon1, Keys.D1 }, { LogicalSlot.Weapon2, Keys.D2 }, { LogicalSlot.Weapon3, Keys.D3 },
                { LogicalSlot.Weapon4, Keys.D4 }, { LogicalSlot.Weapon5, Keys.D5 }, { LogicalSlot.Heal, Keys.D6 },
                { LogicalSlot.Utility1, Keys.D7 }, { LogicalSlot.Utility2, Keys.D8 }, { LogicalSlot.Utility3, Keys.D9 },
                { LogicalSlot.Elite, Keys.D0 }, { LogicalSlot.Profession1, Keys.F1 }, { LogicalSlot.Profession2, Keys.F2 },
                { LogicalSlot.Profession3, Keys.F3 }, { LogicalSlot.Profession4, Keys.F4 }, { LogicalSlot.Profession5, Keys.F5 },
                { LogicalSlot.WeaponSwap, Keys.OemTilde }, { LogicalSlot.Dodge, Keys.V }
            };
        }

        private void SetStatus(string status) { lock (_sync) { _status = status; } }
        private static string GetInputBindsDirectory() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Guild Wars 2", "InputBinds");

        private static string FormatKey(Keys key)
        {
            if (key >= Keys.D0 && key <= Keys.D9) return ((int)key - (int)Keys.D0).ToString();
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return "Num" + ((int)key - (int)Keys.NumPad0);
            if (key >= Keys.F1 && key <= Keys.F24) return "F" + (((int)key - (int)Keys.F1) + 1);
            switch (key)
            {
                case Keys.OemTilde: return "`";
                case Keys.OemMinus: return "-";
                case Keys.OemPlus: return "=";
                case Keys.OemOpenBrackets: return "[";
                case Keys.OemCloseBrackets: return "]";
                case Keys.OemSemicolon: return ";";
                case Keys.OemQuotes: return "'";
                case Keys.OemComma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                case Keys.OemPipe: return "\\";
                default: return key.ToString();
            }
        }

        public void Dispose()
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Changed -= OnInputBindsChanged;
                _watcher.Created -= OnInputBindsChanged;
                _watcher.Renamed -= OnInputBindsChanged;
                _watcher.Dispose();
                _watcher = null;
            }
        }
    }
}
