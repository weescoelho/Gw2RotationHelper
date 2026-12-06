using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Input;
using Blish_HUD.Modules;
using Blish_HUD.Modules.Managers;
using Blish_HUD.Settings;
using Gw2RotationHelper.Controls;
using Gw2RotationHelper.Models;
using Gw2RotationHelper.Parsers;
using Gw2RotationHelper.Services;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Newtonsoft.Json;

namespace Gw2RotationHelper
{
    [Export(typeof(Blish_HUD.Modules.Module))]
    public class Module : Blish_HUD.Modules.Module
    {
        internal static readonly Logger Logger = Logger.GetLogger<Module>();
        internal static Module Instance { get; private set; }

        #region Service Managers
        internal SettingsManager SettingsManager => this.ModuleParameters.SettingsManager;
        internal ContentsManager ContentsManager => this.ModuleParameters.ContentsManager;
        internal DirectoriesManager DirectoriesManager => this.ModuleParameters.DirectoriesManager;
        internal Gw2ApiManager Gw2ApiManager => this.ModuleParameters.Gw2ApiManager;
        #endregion

        private SettingEntry<bool> _overlayVisible;
        private SettingEntry<bool> _overlayLocked;
        private SettingEntry<Point> _overlayLocation;

        private SkillCatalogService _skillCatalog;
        private KeybindService _keybindService;
        private IconService _iconService;
        private RotationDslParser _parser;
        private RotationEngine _engine;

        private HekiliQueueOverlay _overlay;
        private RotationEditorWindow _editor;
        private CornerIcon _cornerIcon;
        private ContextMenuStrip _cornerMenu;
        private ContextMenuStripItem _toggleOverlayItem;
        private ContextMenuStripItem _toggleLockItem;
        private ContextMenuStripItem _openEditorItem;

        private RotationProfileStore _store = new RotationProfileStore();
        private string _profilesPath;

        [ImportingConstructor]
        public Module([Import("ModuleParameters")] ModuleParameters moduleParameters) : base(moduleParameters)
        {
            Instance = this;
        }

        protected override void DefineSettings(SettingCollection settings)
        {
            var overlay = settings.AddSubCollection("Overlay", true, () => "Overlay");
            _overlayVisible = overlay.DefineSetting("Visible", true, () => "Show Overlay", () => "Show or hide the rotation queue overlay.");
            _overlayLocked = overlay.DefineSetting("Locked", false, () => "Lock Overlay", () => "Prevent dragging the overlay.");
            _overlayLocation = overlay.DefineSetting("Location", new Point(300, 300), () => "Overlay Location", () => "Overlay screen position.");
        }

        protected override void Initialize()
        {
            Logger.Info("Gw2RotationHelper initializing.");

            var profilesDir = SafeGetDirectory("profiles");
            Directory.CreateDirectory(profilesDir);
            _profilesPath = Path.Combine(profilesDir, "profiles.json");

            _skillCatalog = new SkillCatalogService(Gw2ApiManager, DirectoriesManager);
            _keybindService = new KeybindService();
            _iconService = new IconService();
            _parser = new RotationDslParser(_skillCatalog);
            _engine = new RotationEngine(_keybindService);
        }

        private string SafeGetDirectory(string name)
        {
            try
            {
                var dir = DirectoriesManager?.GetFullDirectoryPath(name);
                if (!string.IsNullOrWhiteSpace(dir)) return dir;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"Could not resolve module directory '{name}'. Using fallback.");
            }

            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Blish HUD", "modules", "gw2-rotation-helper", name);
            return fallback;
        }

        protected override async Task LoadAsync()
        {
            LoadStore();

            _keybindService.Initialize();
            _keybindService.KeybindsChanged += OnKeybindsChanged;

            var active = GetActiveProfile();
            if (active == null)
            {
                active = EnsureExampleProfile();
                SaveStore();
            }

            if (active != null)
            {
                await ActivateProfileAsync(active).ConfigureAwait(false);
            }
        }

        protected override void OnModuleLoaded(EventArgs e)
        {
            _overlay = new HekiliQueueOverlay(_engine, _keybindService, _iconService)
            {
                Parent = GameService.Graphics.SpriteScreen,
                Location = _overlayLocation.Value,
                Visible = _overlayVisible.Value,
                Locked = _overlayLocked.Value
            };

            _editor = new RotationEditorWindow(
                _engine,
                _keybindService,
                _skillCatalog,
                _parser,
                () => _store,
                SaveStore,
                profile => _ = ActivateProfileAsync(profile))
            {
                Parent = GameService.Graphics.SpriteScreen,
                Visible = false
            };

            _cornerMenu = new ContextMenuStrip();
            _toggleOverlayItem = _cornerMenu.AddMenuItem(_overlayVisible.Value ? "Hide Overlay" : "Show Overlay");
            _toggleOverlayItem.Click += (s, args) => { _overlayVisible.Value = !_overlayVisible.Value; };
            _toggleLockItem = _cornerMenu.AddMenuItem(_overlayLocked.Value ? "Unlock Overlay" : "Lock Overlay");
            _toggleLockItem.Click += (s, args) => { _overlayLocked.Value = !_overlayLocked.Value; };
            _openEditorItem = _cornerMenu.AddMenuItem("Open Rotation Editor");
            _openEditorItem.Click += (s, args) => ToggleEditor();

            _cornerIcon = new CornerIcon()
            {
                IconName = "GW2 Rotation Helper",
                Priority = 5,
                Menu = _cornerMenu
            };
            _cornerIcon.Click += (s, args) =>
            {
                ToggleEditor();
            };

            _overlayVisible.SettingChanged += (s, args) =>
            {
                if (_overlay != null) _overlay.Visible = args.NewValue;
                if (_toggleOverlayItem != null) _toggleOverlayItem.Text = args.NewValue ? "Hide Overlay" : "Show Overlay";
            };
            _overlayLocked.SettingChanged += (s, args) =>
            {
                if (_overlay != null) _overlay.Locked = args.NewValue;
                if (_toggleLockItem != null) _toggleLockItem.Text = args.NewValue ? "Unlock Overlay" : "Lock Overlay";
            };
            _overlayLocation.SettingChanged += (s, args) =>
            {
                if (_overlay != null) _overlay.Location = args.NewValue;
            };

            GameService.Input.Keyboard.KeyPressed += OnKeyPressed;

            base.OnModuleLoaded(e);
            Logger.Info("Gw2RotationHelper loaded.");
        }

        private void ToggleEditor()
        {
            if (_editor == null) return;
            if (_editor.Visible) _editor.Hide();
            else _editor.ShowWindow();
        }

        private void OnKeyPressed(object sender, KeyboardEventArgs e)
        {
            try
            {
                // Avoid advancing while user is typing in a text box.
                if (GameService.Input.Keyboard.TextFieldIsActive()) return;

                if (_engine.HandleKeyPress(e.Key))
                {
                    // Persist overlay position occasionally if moved (cheap and safe)
                    if (_overlay != null && !_overlayLocked.Value)
                    {
                        _overlayLocation.Value = _overlay.Location;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Key press handling failed.");
            }
        }

        private void OnKeybindsChanged(object sender, EventArgs e)
        {
            Logger.Info("Keybinds reloaded.");
            _overlay?.Refresh();
        }

        protected override void Update(GameTime gameTime)
        {
            try
            {
                var inCombat = false;
                try
                {
                    inCombat = GameService.Gw2Mumble.PlayerCharacter.IsInCombat;
                }
                catch
                {
                    inCombat = false;
                }

                _engine?.Update(gameTime, inCombat);

                if (_overlay != null && !_overlayLocked.Value && _overlay.Visible)
                {
                    if (_overlayLocation.Value != _overlay.Location)
                    {
                        _overlayLocation.Value = _overlay.Location;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Update tick failed.");
            }
        }

        private void LoadStore()
        {
            try
            {
                if (File.Exists(_profilesPath))
                {
                    var json = File.ReadAllText(_profilesPath);
                    var loaded = JsonConvert.DeserializeObject<RotationProfileStore>(json);
                    if (loaded != null && loaded.Profiles != null)
                    {
                        _store = loaded;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to load profiles store. Starting fresh.");
            }

            _store = new RotationProfileStore();
        }

        private void SaveStore()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_profilesPath));
                var json = JsonConvert.SerializeObject(_store, Formatting.Indented);
                File.WriteAllText(_profilesPath, json);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to save profiles store.");
            }
        }

        private RotationProfile GetActiveProfile()
        {
            if (_store == null || _store.Profiles == null || _store.Profiles.Count == 0) return null;
            var active = _store.Profiles.FirstOrDefault(p => p.Id == _store.ActiveProfileId);
            return active ?? _store.Profiles.FirstOrDefault();
        }

        private RotationProfile EnsureExampleProfile()
        {
            if (_store.Profiles == null) _store.Profiles = new List<RotationProfile>();
            if (_store.Profiles.Count > 0) return GetActiveProfile();

            // Neutral placeholder (not spec-specific). Edit in the in-game editor to your real rotation.
            var example = new RotationProfile
            {
                Name = "Example - Engineer (edit me)",
                Profession = "Engineer",
                RotationText =
                    "Weapon Swap\n" +
                    "Spear 2 > 3 > 5\n" +
                    "Spear 2\n" +
                    "Spear 4 > 2\n"
            };

            _store.Profiles.Add(example);
            _store.ActiveProfileId = example.Id;
            return example;
        }

        private async Task ActivateProfileAsync(RotationProfile profile)
        {
            if (profile == null) return;
            try
            {
                _store.ActiveProfileId = profile.Id;
                await _skillCatalog.EnsureProfessionLoadedAsync(profile.Profession).ConfigureAwait(false);

                var parse = _parser.Parse(profile.Profession, profile.RotationText ?? string.Empty);
                profile.Steps = parse.Steps ?? new List<RotationStep>();
                profile.UpdatedAtUtc = DateTime.UtcNow;

                _engine.LoadSteps(profile.Steps);
                SaveStore();
                Logger.Info($"Activated profile '{profile.Name}' ({profile.Steps.Count} steps).");
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"Failed to activate profile '{profile?.Name}'.");
                _engine.LoadSteps(profile.Steps ?? new List<RotationStep>());
            }
        }

        protected override void Unload()
        {
            try
            {
                if (GameService.Input?.Keyboard != null)
                {
                    GameService.Input.Keyboard.KeyPressed -= OnKeyPressed;
                }
            }
            catch { }

            if (_keybindService != null)
            {
                _keybindService.KeybindsChanged -= OnKeybindsChanged;
                _keybindService.Dispose();
                _keybindService = null;
            }

            _toggleOverlayItem = null;
            _toggleLockItem = null;
            _openEditorItem = null;
            _cornerMenu?.Dispose();
            _cornerMenu = null;

            _cornerIcon?.Dispose();
            _cornerIcon = null;

            _editor?.Dispose();
            _editor = null;

            _overlay?.Dispose();
            _overlay = null;

            _engine = null;
            _parser = null;
            _iconService?.Dispose();
            _iconService = null;
            _skillCatalog = null;

            Instance = null;
            Logger.Info("Gw2RotationHelper unloaded.");
        }
    }
}
