using System;
using System.Collections.Generic;
using System.Linq;
using Blish_HUD;
using Blish_HUD.Controls;
using Gw2RotationHelper.Models;
using Gw2RotationHelper.Parsers;
using Gw2RotationHelper.Services;
using Microsoft.Xna.Framework;

namespace Gw2RotationHelper.Controls
{
    public class RotationEditorWindow : Container
    {
        private readonly RotationEngine _engine;
        private readonly KeybindService _keybinds;
        private readonly SkillCatalogService _skillCatalog;
        private readonly RotationDslParser _parser;
        private readonly Func<RotationProfileStore> _getStore;
        private readonly Action _saveStore;
        private readonly Action<RotationProfile> _activateProfile;

        private readonly Panel _background;
        private readonly Label _statusLabel;
        private readonly Dropdown _profileDropdown;
        private readonly TextBox _nameBox;
        private readonly Dropdown _professionDropdown;
        private readonly MultilineTextBox _rotationBox;
        private readonly Label _keybindStatusLabel;

        private RotationProfile _current;
        private bool _suppressSelection;

        public RotationEditorWindow(
            RotationEngine engine,
            KeybindService keybinds,
            SkillCatalogService skillCatalog,
            RotationDslParser parser,
            Func<RotationProfileStore> getStore,
            Action saveStore,
            Action<RotationProfile> activateProfile)
        {
            _engine = engine;
            _keybinds = keybinds;
            _skillCatalog = skillCatalog;
            _parser = parser;
            _getStore = getStore;
            _saveStore = saveStore;
            _activateProfile = activateProfile;

            this.Size = new Point(760, 520);
            this.Location = new Point(120, 120);
            this.Visible = false;
            this.ZIndex = 200;

            _background = new Panel()
            {
                Parent = this,
                Location = new Point(0, 0),
                Size = this.Size,
                BackgroundColor = new Color(Color.Black, 0.85f),
                ShowBorder = true,
                Title = "",
                CanScroll = false
            };

            new Label() { Parent = _background, Location = new Point(12, 8), Size = new Point(400, 28), Text = "GW2 Rotation Helper - Editor", Font = GameService.Content.DefaultFont18, ShowShadow = true };
            var closeButton = new StandardButton() { Parent = _background, Location = new Point(700, 8), Size = new Point(48, 28), Text = "X" };
            closeButton.Click += (s, e) => this.Hide();

            new Label() { Parent = _background, Location = new Point(12, 48), Size = new Point(70, 24), Text = "Profile:", ShowShadow = true };
            _profileDropdown = new Dropdown() { Parent = _background, Location = new Point(80, 44), Width = 280 };
            _profileDropdown.ValueChanged += OnProfileSelected;

            var newButton = new StandardButton() { Parent = _background, Location = new Point(370, 44), Size = new Point(70, 28), Text = "New" };
            newButton.Click += (s, e) => CreateNewProfile();
            var deleteButton = new StandardButton() { Parent = _background, Location = new Point(446, 44), Size = new Point(70, 28), Text = "Delete" };
            deleteButton.Click += (s, e) => DeleteCurrentProfile();
            var activateButton = new StandardButton() { Parent = _background, Location = new Point(522, 44), Size = new Point(90, 28), Text = "Set Active" };
            activateButton.Click += (s, e) => ActivateCurrentProfile();

            new Label() { Parent = _background, Location = new Point(12, 84), Size = new Point(70, 24), Text = "Name:", ShowShadow = true };
            _nameBox = new TextBox() { Parent = _background, Location = new Point(80, 80), Size = new Point(280, 28), PlaceholderText = "Profile name" };

            new Label() { Parent = _background, Location = new Point(370, 84), Size = new Point(80, 24), Text = "Profession:", ShowShadow = true };
            _professionDropdown = new Dropdown() { Parent = _background, Location = new Point(452, 80), Width = 160 };
            foreach (var prof in GetProfessions()) _professionDropdown.Items.Add(prof);
            _professionDropdown.SelectedItem = "Engineer";

            new Label() { Parent = _background, Location = new Point(12, 120), Size = new Point(320, 24), Text = "Rotation (DSL):", ShowShadow = true };
            _rotationBox = new MultilineTextBox() { Parent = _background, Location = new Point(12, 146), Size = new Point(734, 260), PlaceholderText = "Spear 2 > 3 > 5\nSpear 2\nGrenade Barrage\nShredder Gyro" };

            var saveButton = new StandardButton() { Parent = _background, Location = new Point(12, 416), Size = new Point(120, 30), Text = "Save Profile" };
            saveButton.Click += (s, e) => SaveCurrentProfile();
            var reloadKeysButton = new StandardButton() { Parent = _background, Location = new Point(140, 416), Size = new Point(130, 30), Text = "Reload Keybinds" };
            reloadKeysButton.Click += (s, e) => { _keybinds.TryLoadFromGw2(); UpdateStatus("Keybinds reloaded."); RefreshKeybindStatus(); };

            _keybindStatusLabel = new Label() { Parent = _background, Location = new Point(280, 420), Size = new Point(460, 24), Text = "", ShowShadow = true, AutoSizeWidth = false };
            new Label() { Parent = _background, Location = new Point(12, 452), Size = new Point(734, 34), Text = "Dica: exporte os binds no GW2 em Options > Control Options > Export. DSL: 'Spear 3 > 2', nomes de skill, ou A/B.", ShowShadow = true, AutoSizeWidth = false, AutoSizeHeight = false, WrapText = true };
            _statusLabel = new Label() { Parent = _background, Location = new Point(12, 490), Size = new Point(734, 22), Text = "", ShowShadow = true, AutoSizeWidth = false };

            RefreshProfileList();
            RefreshKeybindStatus();
        }

        public void ShowWindow() { RefreshProfileList(); RefreshKeybindStatus(); this.Show(); this.Parent = GameService.Graphics.SpriteScreen; }

        private void RefreshProfileList()
        {
            _suppressSelection = true;
            try
            {
                _profileDropdown.Items.Clear();
                var store = _getStore();
                foreach (var p in store.Profiles) _profileDropdown.Items.Add(p.Name ?? p.Id);
                if (_current != null) _profileDropdown.SelectedItem = _current.Name;
                else if (store.Profiles.Count > 0)
                {
                    var active = store.Profiles.FirstOrDefault(p => p.Id == store.ActiveProfileId) ?? store.Profiles[0];
                    LoadProfile(active);
                    _profileDropdown.SelectedItem = active.Name;
                }
            }
            finally { _suppressSelection = false; }
        }

        private void OnProfileSelected(object sender, ValueChangedEventArgs e)
        {
            if (_suppressSelection) return;
            var store = _getStore();
            var profile = store.Profiles.FirstOrDefault(p => p.Name == e.CurrentValue);
            if (profile != null) LoadProfile(profile);
        }

        private void LoadProfile(RotationProfile profile)
        {
            _current = profile;
            _nameBox.Text = profile.Name ?? "";
            _professionDropdown.SelectedItem = string.IsNullOrWhiteSpace(profile.Profession) ? "Engineer" : profile.Profession;
            _rotationBox.Text = profile.RotationText ?? "";
            UpdateStatus($"Loaded profile '{profile.Name}'. Steps: {profile.Steps?.Count ?? 0}.");
        }

        private void CreateNewProfile()
        {
            var store = _getStore();
            var profile = new RotationProfile { Name = "New Profile " + (store.Profiles.Count + 1), Profession = _professionDropdown.SelectedItem ?? "Engineer", RotationText = "" };
            store.Profiles.Add(profile);
            _saveStore();
            LoadProfile(profile);
            RefreshProfileList();
            _profileDropdown.SelectedItem = profile.Name;
            UpdateStatus("New profile created.");
        }

        private void SaveCurrentProfile()
        {
            var store = _getStore();
            if (_current == null) { CreateNewProfile(); store = _getStore(); }
            _current.Name = string.IsNullOrWhiteSpace(_nameBox.Text) ? "Unnamed Profile" : _nameBox.Text.Trim();
            _current.Profession = _professionDropdown.SelectedItem ?? "Engineer";
            _current.RotationText = _rotationBox.Text ?? "";
            _current.UpdatedAtUtc = DateTime.UtcNow;

            try { _skillCatalog.EnsureProfessionLoadedAsync(_current.Profession).GetAwaiter().GetResult(); }
            catch (Exception ex) { Logger.GetLogger<RotationEditorWindow>().Warn(ex, "Could not pre-load skill catalog. Parsing will use fallback."); }

            var parse = _parser.Parse(_current.Profession, _current.RotationText);
            _current.Steps = parse.Steps ?? new List<RotationStep>();
            if (!store.Profiles.Any(p => p.Id == _current.Id)) store.Profiles.Add(_current);
            _saveStore();
            RefreshProfileList();
            _profileDropdown.SelectedItem = _current.Name;
            var warningText = parse.Warnings != null && parse.Warnings.Count > 0 ? $" Warnings: {parse.Warnings.Count}" : "";
            UpdateStatus($"Saved '{_current.Name}'. Parsed {_current.Steps.Count} steps.{warningText}");
        }

        private void DeleteCurrentProfile()
        {
            if (_current == null) return;
            var store = _getStore();
            store.Profiles.RemoveAll(p => p.Id == _current.Id);
            if (store.ActiveProfileId == _current.Id) store.ActiveProfileId = store.Profiles.FirstOrDefault()?.Id ?? string.Empty;
            _saveStore();
            _current = store.Profiles.FirstOrDefault();
            if (_current != null) LoadProfile(_current);
            else { _nameBox.Text = ""; _rotationBox.Text = ""; }
            RefreshProfileList();
            UpdateStatus("Profile deleted.");
        }

        private void ActivateCurrentProfile()
        {
            if (_current == null) { UpdateStatus("No profile to activate."); return; }
            SaveCurrentProfile();
            _activateProfile(_current);
            UpdateStatus($"Active profile: {_current.Name} ({_current.Steps?.Count ?? 0} steps).");
        }

        private void RefreshKeybindStatus() { _keybindStatusLabel.Text = _keybinds.Status ?? ""; }
        private void UpdateStatus(string message) { _statusLabel.Text = message; }

        private static IEnumerable<string> GetProfessions()
        {
            return new[] { "Guardian", "Warrior", "Engineer", "Ranger", "Thief", "Elementalist", "Mesmer", "Necromancer", "Revenant" };
        }
    }
}
