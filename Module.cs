using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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

        #region Service Managers
        internal SettingsManager SettingsManager => this.ModuleParameters.SettingsManager;
        internal ContentsManager ContentsManager => this.ModuleParameters.ContentsManager;
        internal DirectoriesManager DirectoriesManager => this.ModuleParameters.DirectoriesManager;
        internal Gw2ApiManager Gw2ApiManager => this.ModuleParameters.Gw2ApiManager;
        #endregion

        private const string CornerIconUrl = "https://render.guildwars2.com/file/F95DFA3FBDCC9E9F317551A903E5A2A6DF1CC7E3/1293677.png";

        private SettingEntry<bool> _overlayVisible;
        private SettingEntry<bool> _overlayLocked;
        private SettingEntry<Point> _overlayLocation;
        private SettingEntry<int> _overlayScale;
        private SettingEntry<int> _overlayOpacity;
        private SettingEntry<int> _overlayNextSkills;
        private SettingEntry<int> _resetSeconds;
        private SettingEntry<KeyBinding> _resetKey;
        private SettingEntry<KeyBinding> _skipKey;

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

        private RotationProfileStore _store = new RotationProfileStore();
        private string _profilesPath;
        private readonly HashSet<int> _mouseButtonsDown = new HashSet<int>();

        [ImportingConstructor]
        public Module([Import("ModuleParameters")] ModuleParameters moduleParameters) : base(moduleParameters) { }

        protected override void DefineSettings(SettingCollection settings)
        {
            var overlay = settings.AddSubCollection("Overlay", true, () => "Overlay");
            _overlayVisible = overlay.DefineSetting("Visible", true, () => "Show Overlay", () => "Show or hide the rotation queue overlay.");
            _overlayLocked = overlay.DefineSetting("Locked", false, () => "Lock Overlay", () => "Prevent dragging the overlay.");
            _overlayLocation = overlay.DefineSetting("Location", new Point(300, 300), () => "Overlay Location", () => "Overlay screen position.");
            _overlayScale = overlay.DefineSetting("Scale", 100, () => "Overlay size (%)", () => "Makes the overlay smaller or larger. 50% is the smallest, 150% the largest.");
            _overlayScale.SetRange(50, 150);
            _overlayOpacity = overlay.DefineSetting("Opacity", 100, () => "Opacity (%)", () => "How visible the box behind the skills is. 0 removes it; icons and keys stay solid.");
            _overlayOpacity.SetRange(0, 100);
            _overlayNextSkills = overlay.DefineSetting("NextSkills", 3, () => "Next skills", () => "How many upcoming skills are shown after the current one (1 to 8).");
            _overlayNextSkills.SetRange(1, 8);

            var queue = settings.AddSubCollection("Queue", true, () => "Queue");
            _resetSeconds = queue.DefineSetting("ResetSeconds", 5, () => "Reset (s)", () => "Seconds out of combat before the rotation returns to its first step.");
            _resetSeconds.SetRange(1, 30);
            _resetKey = queue.DefineSetting("ResetKey", new KeyBinding(Keys.None), () => "Restart key", () => "Key that sends the queue back to the first step. Click the box and press a key.");
            _skipKey = queue.DefineSetting("SkipKey", new KeyBinding(Keys.None), () => "Skip key", () => "Key that moves the queue one step forward, to resync by hand. Click the box and press a key.");
        }

        protected override void Initialize()
        {
            var profilesDir = GetDataDirectory("profiles");
            Directory.CreateDirectory(profilesDir);
            _profilesPath = Path.Combine(profilesDir, "profiles.json");

            _skillCatalog = new SkillCatalogService(Gw2ApiManager, DirectoriesManager);
            _keybindService = new KeybindService();
            _iconService = new IconService(ContentsManager);
            _parser = new RotationDslParser(_skillCatalog);
            _engine = new RotationEngine { ResetDelay = TimeSpan.FromSeconds(_resetSeconds.Value) };
        }

        private string GetDataDirectory(string name)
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

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Blish HUD", "modules", "gw2-rotation-helper", name);
        }

        protected override async Task LoadAsync()
        {
            LoadStore();
            _keybindService.Initialize();

            if (_store.Profiles.Count == 0)
            {
                _store.Profiles.AddRange(CreateExampleProfiles());
                _store.ActiveProfileId = _store.Profiles[0].Id;
                SaveStore();
            }

            await ActivateProfileAsync(GetActiveProfile()).ConfigureAwait(false);
        }

        protected override void OnModuleLoaded(EventArgs e)
        {
            _overlay = CreateOverlay();
            _overlayScale.SettingChanged += (s, args) => RecreateOverlay();
            _overlayNextSkills.SettingChanged += (s, args) => RecreateOverlay();
            _overlayOpacity.SettingChanged += (s, args) => { if (_overlay != null) _overlay.BackgroundOpacity = args.NewValue / 100f; };

            _editor = new RotationEditorWindow(
                _keybindService,
                _skillCatalog,
                _parser,
                _iconService,
                () => _store,
                SaveStore,
                profile => _ = ActivateProfileAsync(profile))
            {
                Parent = GameService.Graphics.SpriteScreen,
                Visible = false
            };

            _cornerMenu = new ContextMenuStrip();
            _cornerMenu.AddMenuItem("Open Rotation Editor").Click += (s, args) => ToggleEditor();
            _toggleOverlayItem = _cornerMenu.AddMenuItem(_overlayVisible.Value ? "Hide Overlay" : "Show Overlay");
            _toggleOverlayItem.Click += (s, args) => { _overlayVisible.Value = !_overlayVisible.Value; };
            _toggleLockItem = _cornerMenu.AddMenuItem(_overlayLocked.Value ? "Unlock Overlay" : "Lock Overlay");
            _toggleLockItem.Click += (s, args) => { _overlayLocked.Value = !_overlayLocked.Value; };
            _cornerMenu.AddMenuItem("Restart Rotation").Click += (s, args) => _engine?.Reset();

            _cornerIcon = new CornerIcon
            {
                IconName = "GW2 Rotation Helper",
                Priority = 5,
                Menu = _cornerMenu,
                Icon = _iconService.GetIcon(CornerIconUrl),
                HoverIcon = _iconService.GetIcon(CornerIconUrl),
                BasicTooltipText = "GW2 Rotation Helper (click: editor / right-click: menu)"
            };
            _cornerIcon.Click += (s, args) => ToggleEditor();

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
            _resetSeconds.SettingChanged += (s, args) => { if (_engine != null) _engine.ResetDelay = TimeSpan.FromSeconds(args.NewValue); };

            _resetKey.Value.Enabled = true;
            _resetKey.Value.Activated += OnResetKey;
            _skipKey.Value.Enabled = true;
            _skipKey.Value.Activated += OnSkipKey;

            GameService.Input.Keyboard.KeyPressed += OnKeyPressed;

            base.OnModuleLoaded(e);
        }

        private void OnResetKey(object sender, EventArgs e) { _engine?.Reset(); }
        private void OnSkipKey(object sender, EventArgs e) { _engine?.Skip(); }

        private HekiliQueueOverlay CreateOverlay()
        {
            return new HekiliQueueOverlay(_engine, _keybindService, _iconService, _overlayScale.Value / 100f, _overlayNextSkills.Value)
            {
                Parent = GameService.Graphics.SpriteScreen,
                Location = _overlayLocation.Value,
                Visible = _overlayVisible.Value,
                Locked = _overlayLocked.Value,
                BackgroundOpacity = _overlayOpacity.Value / 100f
            };
        }

        /// <summary>The overlay lays its tiles out once, so a new size or tile count means a new overlay at the same place.</summary>
        private void RecreateOverlay()
        {
            if (_overlay == null) return;
            var location = _overlay.Location;
            _overlay.Dispose();
            _overlay = CreateOverlay();
            _overlay.Location = location;
            _overlayLocation.Value = location;
        }

        private void ToggleEditor()
        {
            if (_editor == null) return;
            if (_editor.Visible) _editor.Hide();
            else _editor.ShowWindow();
        }

        // ---------------------------------------------------------------- input (read only)

        private void OnKeyPressed(object sender, KeyboardEventArgs e)
        {
            try
            {
                if (GameService.Input.Keyboard.TextFieldIsActive()) return; // typing in chat or in our editor
                var slot = _keybindService.Resolve(false, (int)e.Key, CurrentModifiers());
                _engine.HandleSlot(slot);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Key press handling failed.");
            }
        }

        private static int CurrentModifiers()
        {
            var active = GameService.Input.Keyboard.ActiveModifiers;
            int mods = 0;
            if (active.HasFlag(ModifierKeys.Shift)) mods |= Gw2InputBinds.ModShift;
            if (active.HasFlag(ModifierKeys.Ctrl)) mods |= Gw2InputBinds.ModCtrl;
            if (active.HasFlag(ModifierKeys.Alt)) mods |= Gw2InputBinds.ModAlt;
            return mods;
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        /// <summary>
        /// Skills bound to mouse buttons (Mouse 4/5 are common for heal and weapon swap). Blish HUD only reports
        /// left/right clicks, so the state of the bound buttons is read once per frame. Nothing is ever sent.
        /// </summary>
        private void PollMouseButtons()
        {
            var buttons = _keybindService.MouseButtons;
            if (buttons.Length == 0) return;

            if (!GameService.GameIntegration.Gw2Instance.Gw2HasFocus)
            {
                _mouseButtonsDown.Clear();
                return;
            }

            foreach (var vk in buttons)
            {
                bool down = (GetAsyncKeyState(vk) & 0x8000) != 0;
                if (!down) { _mouseButtonsDown.Remove(vk); continue; }
                if (!_mouseButtonsDown.Add(vk)) continue; // still held from a previous frame

                _engine.HandleSlot(_keybindService.Resolve(true, vk, CurrentModifiers()));
            }
        }

        protected override void Update(GameTime gameTime)
        {
            try
            {
                if (_engine == null) return;
                PollMouseButtons();

                bool inCombat = false;
                try { inCombat = GameService.Gw2Mumble.IsAvailable && GameService.Gw2Mumble.PlayerCharacter.IsInCombat; }
                catch { /* Mumble not ready yet */ }
                _engine.Update(gameTime.ElapsedGameTime, inCombat);

                if (_overlay != null && _overlay.Visible && _overlayLocation.Value != _overlay.Location)
                    _overlayLocation.Value = _overlay.Location;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Update tick failed.");
            }
        }

        // ---------------------------------------------------------------- profiles

        private void LoadStore()
        {
            _store = new RotationProfileStore();
            try
            {
                if (File.Exists(_profilesPath))
                {
                    var loaded = JsonConvert.DeserializeObject<RotationProfileStore>(File.ReadAllText(_profilesPath));
                    if (loaded?.Profiles != null) _store = loaded;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to load profiles store. Starting fresh.");
            }

            foreach (var profile in _store.Profiles)
            {
                if (profile.Lines == null) profile.Lines = new List<RotationLine>();
                if (profile.SlotOverrides == null) profile.SlotOverrides = new Dictionary<string, string>();

                // Schema 1 kept the rotation as one block of text.
                if (profile.Lines.Count == 0 && !string.IsNullOrWhiteSpace(profile.RotationText))
                    profile.Lines = RotationDslParser.ImportGuideText(profile.RotationText);
                profile.RotationText = null;
            }
            _store.SchemaVersion = 2;
        }

        private void SaveStore()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_profilesPath));
                var settings = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore, Formatting = Formatting.Indented };
                File.WriteAllText(_profilesPath, JsonConvert.SerializeObject(_store, settings));
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to save profiles store.");
            }
        }

        private RotationProfile GetActiveProfile()
        {
            return _store.Profiles.FirstOrDefault(p => p.Id == _store.ActiveProfileId) ?? _store.Profiles.FirstOrDefault();
        }

        private static List<RotationProfile> CreateExampleProfiles()
        {
            return new List<RotationProfile>
            {
                new RotationProfile
                {
                    Name = "Example - Amalgam",
                    Profession = "Engineer",
                    Lines = new List<RotationLine>
                    {
                        new RotationLine { Label = "Flux", Sequence = "Flux State > Evolve (F5)" },
                        new RotationLine { Label = "Flux", Sequence = "Plasmatic State" },
                        new RotationLine { Label = "Spear", Sequence = "Spear 3 > 2 > 5" },
                        new RotationLine { Label = "Flamethrower", Sequence = "Flamethrower 2 > 3 > 5 > 4" }
                    }
                },
                new RotationProfile
                {
                    Name = "Example - Ritualist",
                    Profession = "Necromancer",
                    Lines = new List<RotationLine>
                    {
                        new RotationLine { Label = "Shroud Combo", Sequence = "Shroud 3 > 2 > 4 > 5 > 1 + F2/F3/F4 > Exit Shroud" },
                        new RotationLine { Label = "Staff", Sequence = "Staff 2 > 3 > 4 > 5 > Swap" },
                        new RotationLine { Label = "Sword", Sequence = "Sword 2 > 2 > 4 > 4 > 5 > 5" }
                    }
                }
            };
        }

        /// <summary>Puts a profile on the overlay. Null clears it.</summary>
        private async Task ActivateProfileAsync(RotationProfile profile)
        {
            if (profile == null)
            {
                _engine?.LoadSteps(null);
                return;
            }

            try
            {
                _store.ActiveProfileId = profile.Id;

                // Play immediately with what we have, then again with names and icons once the skill list is in.
                _engine.LoadSteps(_parser.Parse(profile).Steps);
                if (!_skillCatalog.IsLoaded(profile.Profession))
                {
                    await _skillCatalog.EnsureProfessionLoadedAsync(profile.Profession).ConfigureAwait(false);
                    if (_engine == null || _store.ActiveProfileId != profile.Id) return;
                    _engine.LoadSteps(_parser.Parse(profile).Steps);
                }

                SaveStore();
                Logger.Info($"Activated profile '{profile.Name}' ({_engine.StepCount} steps).");
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"Failed to activate profile '{profile.Name}'.");
            }
        }

        protected override void Unload()
        {
            try { GameService.Input.Keyboard.KeyPressed -= OnKeyPressed; } catch { /* input service already gone */ }

            if (_resetKey?.Value != null) { _resetKey.Value.Activated -= OnResetKey; _resetKey.Value.Enabled = false; }
            if (_skipKey?.Value != null) { _skipKey.Value.Activated -= OnSkipKey; _skipKey.Value.Enabled = false; }

            _keybindService?.Dispose();
            _keybindService = null;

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
        }
    }
}
