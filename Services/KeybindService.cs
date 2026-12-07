using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blish_HUD;
using Gw2RotationHelper.Models;

namespace Gw2RotationHelper.Services
{
    /// <summary>
    /// Knows which physical input the player has bound to each skill bar slot.
    /// Loads the GW2 key binding export automatically and reloads it when the file changes.
    /// </summary>
    public class KeybindService : IDisposable
    {
        private static readonly Logger Logger = Logger.GetLogger<KeybindService>();

        private readonly object _sync = new object();
        private Dictionary<LogicalSlot, List<InputBind>> _slotToBinds = Gw2InputBinds.Defaults();
        private Dictionary<InputBind, LogicalSlot> _bindToSlot = new Dictionary<InputBind, LogicalSlot>();
        private int[] _mouseButtons = new int[0];
        private FileSystemWatcher _watcher;
        private string _status = "Keybinds: GW2 defaults";
        private DateTime _lastReload = DateTime.MinValue;

        public string Status { get { lock (_sync) return _status; } }

        /// <summary>True when no export file was found and the GW2 default binds are in use.</summary>
        public bool UsingDefaults { get; private set; } = true;

        public event EventHandler KeybindsChanged;

        public KeybindService() { Apply(Gw2InputBinds.Defaults()); }

        public void Initialize()
        {
            TryLoadFromGw2();
            StartWatcher();
        }

        /// <summary>
        /// Slot bound to this input, or None. A bind with modifiers wins (Ctrl+R before R); if nothing is
        /// bound to the exact combination the bare key is used, which is how the game itself behaves.
        /// </summary>
        public LogicalSlot Resolve(bool isMouse, int vk, int mods)
        {
            lock (_sync)
            {
                if (_bindToSlot.TryGetValue(new InputBind(isMouse, vk, mods), out var slot)) return slot;
                if (mods != 0 && _bindToSlot.TryGetValue(new InputBind(isMouse, vk, 0), out slot)) return slot;
                return LogicalSlot.None;
            }
        }

        /// <summary>Virtual keys of the mouse buttons that are bound to a skill slot.</summary>
        public int[] MouseButtons { get { lock (_sync) return _mouseButtons; } }

        public string GetLabel(LogicalSlot slot)
        {
            lock (_sync)
            {
                return _slotToBinds.TryGetValue(slot, out var binds) && binds.Count > 0 ? Gw2InputBinds.Format(binds[0]) : string.Empty;
            }
        }

        /// <summary>Label for a step that accepts several slots, e.g. "Q/F/G" for F2/F3/F4.</summary>
        public string GetLabel(IList<LogicalSlot> slots)
        {
            if (slots == null || slots.Count == 0) return string.Empty;
            var labels = slots.Select(GetLabel).Where(l => l.Length > 0).Distinct().ToList();
            return string.Join("/", labels);
        }

        public void TryLoadFromGw2()
        {
            try
            {
                var file = FindLatestExport();
                if (file == null)
                {
                    Apply(Gw2InputBinds.Defaults());
                    UsingDefaults = true;
                    SetStatus("Keybinds: GW2 defaults (no export found). In game: Options > Control Options > Export.");
                    Logger.Info("No InputBinds export found. Looked in: " + string.Join(" | ", GetInputBindsDirectories()));
                    return;
                }

                var map = Gw2InputBinds.ParseFile(file.FullName, out var actionsRead);
                Apply(map);
                UsingDefaults = false;
                SetStatus($"Keybinds: {file.Name} ({actionsRead} custom skill binds, rest are GW2 defaults)");
                Logger.Info($"Loaded keybinds from {file.FullName}: {actionsRead} skill actions.");
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to load GW2 input binds. Using defaults.");
                Apply(Gw2InputBinds.Defaults());
                UsingDefaults = true;
                SetStatus("Keybinds: GW2 defaults (could not read the export file)");
            }
        }

        private void Apply(Dictionary<LogicalSlot, List<InputBind>> map)
        {
            var reverse = new Dictionary<InputBind, LogicalSlot>();
            foreach (var slot in SlotNames.Assignable)
            {
                if (!map.TryGetValue(slot, out var binds)) continue;
                foreach (var bind in binds)
                    if (!reverse.ContainsKey(bind)) reverse[bind] = slot;
            }

            lock (_sync)
            {
                _slotToBinds = map;
                _bindToSlot = reverse;
                _mouseButtons = reverse.Keys.Where(b => b.IsMouse).Select(b => b.Vk).Distinct().ToArray();
            }
        }

        private void SetStatus(string status) { lock (_sync) { _status = status; } }

        private static FileInfo FindLatestExport()
        {
            return GetInputBindsDirectories()
                .Where(Directory.Exists)
                .SelectMany(dir => new DirectoryInfo(dir).GetFiles("*.xml"))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();
        }

        /// <summary>
        /// Documents may be redirected (OneDrive) and its folder name is localized ("Documentos"),
        /// so ask Windows for the real path first and only then try the usual suspects.
        /// </summary>
        private static List<string> GetInputBindsDirectories()
        {
            var roots = new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile)) roots.Add(Path.Combine(profile, "Documents"));
            var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
            if (!string.IsNullOrEmpty(oneDrive)) roots.Add(Path.Combine(oneDrive, "Documents"));

            return roots.Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => Path.Combine(r, "Guild Wars 2", "InputBinds"))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void StartWatcher()
        {
            try
            {
                // Watch the GW2 folder rather than InputBinds itself: InputBinds does not exist until the first export.
                var watchDir = GetInputBindsDirectories().Select(Path.GetDirectoryName).FirstOrDefault(Directory.Exists);
                if (string.IsNullOrWhiteSpace(watchDir)) return;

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
                if (e.FullPath.IndexOf("InputBinds", StringComparison.OrdinalIgnoreCase) < 0) return;

                var now = DateTime.UtcNow;
                lock (_sync)
                {
                    if ((now - _lastReload).TotalSeconds < 2) return;
                    _lastReload = now;
                }
                System.Threading.Thread.Sleep(200); // let GW2 finish writing the file
                Reload();
            }
            catch (Exception ex) { Logger.Warn(ex, "Error reloading keybinds."); }
        }

        public void Reload()
        {
            TryLoadFromGw2();
            KeybindsChanged?.Invoke(this, EventArgs.Empty);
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
