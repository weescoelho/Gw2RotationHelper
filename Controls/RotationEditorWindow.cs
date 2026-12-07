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
    /// <summary>
    /// Where a rotation is configured. A profile is a list of lines; each line has a label, a sequence
    /// ("Staff 2 > 3 > 4 > 5 > Swap") and a live preview of the steps it produces, with the icon and the
    /// key of each one. Clicking a step lets the user set its key slot by hand.
    /// </summary>
    public class RotationEditorWindow : Container
    {
        private const string AutoSlot = "Auto";
        private const int RowWidth = 850;
        private static readonly Color ChipColor = new Color(Color.Black, 0.35f);
        private static readonly Color ChipSelectedColor = new Color(70, 110, 160, 220);
        private static readonly Color ChipNoKeyColor = new Color(150, 40, 40, 220);
        private static readonly Color ChipSwapColor = new Color(190, 100, 10, 210);

        private readonly KeybindService _keybinds;
        private readonly SkillCatalogService _skillCatalog;
        private readonly RotationDslParser _parser;
        private readonly IconService _icons;
        private readonly Func<RotationProfileStore> _getStore;
        private readonly Action _saveStore;
        private readonly Action<RotationProfile> _activateProfile;

        private readonly Panel _background;
        private readonly Dropdown _profileDropdown;
        private readonly TextBox _nameBox;
        private readonly Dropdown _professionDropdown;
        private readonly FlowPanel _linesPanel;
        private readonly Panel _importPanel;
        private readonly MultilineTextBox _importBox;
        private readonly Label _stepLabel;
        private readonly Dropdown _slotDropdown;
        private readonly Label _keybindStatusLabel;
        private readonly Label _statusLabel;

        private readonly List<LineRow> _rows = new List<LineRow>();
        private RotationProfile _current;
        private string _selectedOverrideKey;
        private bool _suppressEvents;
        private volatile bool _rowsDirty;
        private volatile bool _previewDirty;

        private class LineRow
        {
            public RotationLine Line;
            public Panel Panel;
            public FlowPanel Chips;
        }

        public RotationEditorWindow(
            KeybindService keybinds,
            SkillCatalogService skillCatalog,
            RotationDslParser parser,
            IconService icons,
            Func<RotationProfileStore> getStore,
            Action saveStore,
            Action<RotationProfile> activateProfile)
        {
            _keybinds = keybinds;
            _skillCatalog = skillCatalog;
            _parser = parser;
            _icons = icons;
            _getStore = getStore;
            _saveStore = saveStore;
            _activateProfile = activateProfile;

            this.Size = new Point(900, 650);
            this.Location = new Point(120, 80);
            this.Visible = false;
            this.ZIndex = 200;

            _background = new Panel
            {
                Parent = this,
                Location = Point.Zero,
                Size = this.Size,
                BackgroundColor = new Color(Color.Black, 0.88f),
                ShowBorder = true,
                CanScroll = false
            };

            new Label { Parent = _background, Location = new Point(12, 8), Size = new Point(500, 28), Text = "GW2 Rotation Helper", Font = GameService.Content.DefaultFont18, ShowShadow = true };
            Button("X", new Point(840, 8), 44, () => this.Hide());

            // Profile
            Caption("Profile:", new Point(12, 50));
            _profileDropdown = new Dropdown { Parent = _background, Location = new Point(90, 46), Width = 280 };
            _profileDropdown.ValueChanged += OnProfileSelected;
            Button("New", new Point(380, 46), 70, CreateNewProfile);
            Button("Delete", new Point(456, 46), 70, DeleteCurrentProfile);

            Caption("Name:", new Point(12, 86));
            _nameBox = new TextBox { Parent = _background, Location = new Point(90, 82), Size = new Point(280, 28), PlaceholderText = "Profile name" };
            Caption("Profession:", new Point(380, 86));
            _professionDropdown = new Dropdown { Parent = _background, Location = new Point(470, 82), Width = 160 };
            foreach (var profession in Professions) _professionDropdown.Items.Add(profession);
            _professionDropdown.ValueChanged += OnProfessionChanged;

            // Lines
            new Label
            {
                Parent = _background, Location = new Point(12, 122), Size = new Point(560, 22), ShowShadow = true, AutoSizeWidth = false,
                Text = "Lines are played top to bottom, then start over. Untick Loop for an opener."
            };
            Button("+ Add line", new Point(600, 118), 110, AddLine);
            Button("Paste from guide", new Point(716, 118), 168, ToggleImport);

            _linesPanel = new FlowPanel
            {
                Parent = _background,
                Location = new Point(12, 152),
                Size = new Point(876, 330),
                FlowDirection = ControlFlowDirection.SingleTopToBottom,
                ControlPadding = new Vector2(0, 6),
                CanScroll = true,
                ShowBorder = true
            };

            _importPanel = new Panel { Parent = _background, Location = _linesPanel.Location, Size = _linesPanel.Size, Visible = false, CanScroll = false };
            _importBox = new MultilineTextBox
            {
                Parent = _importPanel, Location = new Point(0, 0), Size = new Point(876, 286),
                PlaceholderText = "Paste the rotation from the guide here, e.g.\n\nShroud Combo\n\nShroud 3 > 2 > 4 > 5 > 1 + F2/F3/F4 > Exit Shroud\nWeapon Skill Rotation\n\nStaff 2 > 3 > 4 > 5 > Swap\nSword 2 > 2 > 4 > 4 > 5 > 5"
            };
            Button("Replace lines", new Point(0, 294), 140, () => ImportLines(true), _importPanel);
            Button("Add to the end", new Point(146, 294), 140, () => ImportLines(false), _importPanel);
            Button("Cancel", new Point(292, 294), 90, ToggleImport, _importPanel);

            // Selected step
            _stepLabel = new Label
            {
                Parent = _background, Location = new Point(12, 494), Size = new Point(600, 24), ShowShadow = true, AutoSizeWidth = false,
                Text = "Click a step above to set which key it uses."
            };
            _slotDropdown = new Dropdown { Parent = _background, Location = new Point(620, 490), Width = 180, Visible = false };
            _slotDropdown.ValueChanged += OnSlotChosen;

            // Actions
            Button("Save & use", new Point(12, 528), 130, SaveAndActivate);
            Button("Reload keybinds", new Point(148, 528), 150, () => { _keybinds.Reload(); RefreshKeybindStatus(); _previewDirty = true; });
            _keybindStatusLabel = new Label { Parent = _background, Location = new Point(308, 532), Size = new Point(580, 24), ShowShadow = true, AutoSizeWidth = false };

            new Label
            {
                Parent = _background, Location = new Point(12, 564), Size = new Point(876, 40), ShowShadow = true,
                AutoSizeWidth = false, AutoSizeHeight = false, WrapText = true, TextColor = Color.LightGray,
                Text = "Write a weapon, kit or Shroud followed by bar positions: \"Spear 3 > 2 > 5\", \"Flamethrower 2 > 3\", \"Shroud 3 > 2 > Exit Shroud\". "
                     + "Also: F1-F5, U1-U3, Heal, Elite, Swap, Dodge, skill names, A/B for either, and \"Name (F5)\" to state the key."
            };
            _statusLabel = new Label { Parent = _background, Location = new Point(12, 614), Size = new Point(876, 24), ShowShadow = true, AutoSizeWidth = false };

            _keybinds.KeybindsChanged += OnKeybindsChanged;
        }

        private static readonly string[] Professions =
            { "Guardian", "Warrior", "Engineer", "Ranger", "Thief", "Elementalist", "Mesmer", "Necromancer", "Revenant" };

        private void Caption(string text, Point location)
        {
            new Label { Parent = _background, Location = location, Size = new Point(86, 24), Text = text, ShowShadow = true, AutoSizeWidth = false };
        }

        private StandardButton Button(string text, Point location, int width, Action onClick, Container parent = null)
        {
            var button = new StandardButton { Parent = parent ?? _background, Location = location, Size = new Point(width, 28), Text = text };
            button.Click += (s, e) => onClick();
            return button;
        }

        public void ShowWindow()
        {
            RefreshProfileList();
            if (_current == null)
            {
                var store = _getStore();
                var active = store.Profiles.FirstOrDefault(p => p.Id == store.ActiveProfileId) ?? store.Profiles.FirstOrDefault();
                if (active != null) LoadProfile(active);
            }
            RefreshKeybindStatus();
            this.Show();
        }

        // ---------------------------------------------------------------- profiles

        private void RefreshProfileList()
        {
            _suppressEvents = true;
            try
            {
                _profileDropdown.Items.Clear();
                foreach (var p in _getStore().Profiles) _profileDropdown.Items.Add(p.Name ?? p.Id);
                if (_current != null) _profileDropdown.SelectedItem = _current.Name;
            }
            finally { _suppressEvents = false; }
        }

        private void OnProfileSelected(object sender, ValueChangedEventArgs e)
        {
            if (_suppressEvents) return;
            var profile = _getStore().Profiles.FirstOrDefault(p => p.Name == e.CurrentValue);
            if (profile != null) LoadProfile(profile);
        }

        private void LoadProfile(RotationProfile profile)
        {
            _current = profile;
            if (profile.Lines == null) profile.Lines = new List<RotationLine>();
            if (profile.SlotOverrides == null) profile.SlotOverrides = new Dictionary<string, string>();

            _suppressEvents = true;
            try
            {
                _nameBox.Text = profile.Name ?? string.Empty;
                _professionDropdown.SelectedItem = Professions.Contains(profile.Profession) ? profile.Profession : "Engineer";
                _profileDropdown.SelectedItem = profile.Name;
            }
            finally { _suppressEvents = false; }

            SelectStep(null);
            EnsureCatalog(profile.Profession);
            _rowsDirty = true;
            SetStatus($"Editing '{profile.Name}'.");
        }

        private void OnProfessionChanged(object sender, ValueChangedEventArgs e)
        {
            if (_suppressEvents || _current == null) return;
            _current.Profession = e.CurrentValue;
            EnsureCatalog(_current.Profession);
            _previewDirty = true;
        }

        /// <summary>Icons arrive when the skill list is downloaded; the preview repaints itself then.</summary>
        private void EnsureCatalog(string profession)
        {
            if (_skillCatalog.IsLoaded(profession)) return;
            _skillCatalog.EnsureProfessionLoadedAsync(profession).ContinueWith(t => { _previewDirty = true; });
        }

        private void CreateNewProfile()
        {
            var store = _getStore();
            var profile = new RotationProfile
            {
                Name = UniqueName("New rotation", store),
                Profession = _professionDropdown.SelectedItem ?? "Engineer",
                Lines = new List<RotationLine> { new RotationLine() }
            };
            store.Profiles.Add(profile);
            _saveStore();
            LoadProfile(profile);
            RefreshProfileList();
        }

        private static string UniqueName(string wanted, RotationProfileStore store)
        {
            var name = wanted;
            for (int i = 2; store.Profiles.Any(p => p.Name == name); i++) name = $"{wanted} {i}";
            return name;
        }

        private void DeleteCurrentProfile()
        {
            if (_current == null) return;
            var store = _getStore();
            store.Profiles.RemoveAll(p => p.Id == _current.Id);
            _saveStore();

            _current = null;
            var next = store.Profiles.FirstOrDefault();
            if (next != null) { LoadProfile(next); _activateProfile(next); }
            else { _nameBox.Text = string.Empty; _rowsDirty = true; _activateProfile(null); }
            RefreshProfileList();
            SetStatus("Profile deleted.");
        }

        private void SaveAndActivate()
        {
            var store = _getStore();
            if (_current == null) { CreateNewProfile(); }

            var name = string.IsNullOrWhiteSpace(_nameBox.Text) ? "Unnamed rotation" : _nameBox.Text.Trim();
            if (store.Profiles.Any(p => p.Id != _current.Id && p.Name == name)) name = UniqueName(name, store);
            _current.Name = name;
            _current.Profession = _professionDropdown.SelectedItem ?? _current.Profession;
            _current.UpdatedAtUtc = DateTime.UtcNow;
            if (!store.Profiles.Any(p => p.Id == _current.Id)) store.Profiles.Add(_current);

            _saveStore();
            _activateProfile(_current);
            RefreshProfileList();

            var parse = _parser.Parse(_current);
            int noKey = parse.Steps.Count(s => !s.HasSlot);
            SetStatus(noKey == 0
                ? $"Saved. '{_current.Name}' is now on the overlay: {parse.Steps.Count} steps."
                : $"Saved: {parse.Steps.Count} steps, {noKey} without a key (red). Click them to pick a slot.");
        }

        // ---------------------------------------------------------------- lines

        private void AddLine()
        {
            if (_current == null) { CreateNewProfile(); return; }
            _current.Lines.Add(new RotationLine());
            _rowsDirty = true;
        }

        private void MoveLine(RotationLine line, int delta)
        {
            int index = _current.Lines.IndexOf(line);
            int target = index + delta;
            if (index < 0 || target < 0 || target >= _current.Lines.Count) return;
            _current.Lines.RemoveAt(index);
            _current.Lines.Insert(target, line);
            _rowsDirty = true;
        }

        private void RemoveLine(RotationLine line)
        {
            _current.Lines.Remove(line);
            _rowsDirty = true;
        }

        private void ToggleImport()
        {
            bool showImport = !_importPanel.Visible;
            _importPanel.Visible = showImport;
            _linesPanel.Visible = !showImport;
        }

        private void ImportLines(bool replace)
        {
            var imported = RotationDslParser.ImportGuideText(_importBox.Text);
            if (imported.Count == 0) { SetStatus("Nothing to import: paste the rotation text first."); return; }
            if (_current == null) CreateNewProfile();

            if (replace) _current.Lines.Clear();
            else _current.Lines.RemoveAll(l => string.IsNullOrWhiteSpace(l.Sequence) && string.IsNullOrWhiteSpace(l.Label));
            _current.Lines.AddRange(imported);

            _importBox.Text = string.Empty;
            ToggleImport();
            _rowsDirty = true;
            SetStatus($"Imported {imported.Count} lines. Check the preview, then Save & use.");
        }

        private void RebuildRows()
        {
            foreach (var row in _rows) row.Panel.Dispose();
            _rows.Clear();
            if (_current == null) return;

            foreach (var line in _current.Lines) _rows.Add(CreateRow(line));
            _previewDirty = true;
        }

        private LineRow CreateRow(RotationLine line)
        {
            var panel = new Panel { Parent = _linesPanel, Size = new Point(RowWidth, 100), BackgroundColor = new Color(Color.White, 0.04f), CanScroll = false };

            var labelBox = new TextBox { Parent = panel, Location = new Point(4, 4), Size = new Point(150, 28), PlaceholderText = "Label (optional)", Text = line.Label ?? string.Empty };
            labelBox.TextChanged += (s, e) => { line.Label = labelBox.Text; };

            var sequenceBox = new TextBox { Parent = panel, Location = new Point(160, 4), Size = new Point(480, 28), PlaceholderText = "Spear 3 > 2 > 5", Text = line.Sequence ?? string.Empty };
            sequenceBox.TextChanged += (s, e) => { line.Sequence = sequenceBox.Text; _previewDirty = true; };

            var loopBox = new Checkbox { Parent = panel, Location = new Point(650, 8), Text = "Loop", Checked = line.Loop, BasicTooltipText = "Unticked: played once at the start (opener), then skipped." };
            loopBox.CheckedChanged += (s, e) => { line.Loop = loopBox.Checked; };

            Button("Up", new Point(718, 4), 40, () => MoveLine(line, -1), panel);
            Button("Dn", new Point(760, 4), 40, () => MoveLine(line, 1), panel);
            Button("X", new Point(806, 4), 36, () => RemoveLine(line), panel);

            var chips = new FlowPanel
            {
                Parent = panel,
                Location = new Point(4, 38),
                Size = new Point(RowWidth - 8, 60),
                FlowDirection = ControlFlowDirection.SingleLeftToRight,
                ControlPadding = new Vector2(4, 0),
                CanScroll = false
            };

            return new LineRow { Line = line, Panel = panel, Chips = chips };
        }

        // ---------------------------------------------------------------- step preview

        private void RebuildPreview()
        {
            if (_current == null) return;
            var parse = _parser.Parse(_current);

            foreach (var row in _rows)
            {
                foreach (var child in row.Chips.Children.ToList()) child.Dispose();
                int lineIndex = _current.Lines.IndexOf(row.Line);
                foreach (var step in parse.Steps.Where(s => s.LineIndex == lineIndex)) CreateChip(row.Chips, step);
            }
        }

        private void CreateChip(Container parent, RotationStep step)
        {
            var key = _keybinds.GetLabel(step.Slots);
            bool selected = _selectedOverrideKey != null && _selectedOverrideKey == step.OverrideKey;

            var title = step.IsSwap && step.SwapTo.Length > 0 ? $"{step.Name}  (swap to {step.SwapTo})" : step.Name;
            if (step.LoopOnly) title += "\nOnly from the second time through the rotation.";
            else if (step.Once && step.IsInserted) title += "\nOnly the first time through the rotation.";

            var chip = new Panel
            {
                Parent = parent,
                Size = new Point(46, 58),
                BackgroundColor = !step.HasSlot ? ChipNoKeyColor : selected ? ChipSelectedColor : step.IsSwap ? ChipSwapColor : ChipColor,
                CanScroll = false,
                BasicTooltipText = step.HasSlot
                    ? $"{title}\nKey: {(key.Length > 0 ? key : "unbound")}  ({SlotNames.Short(step.Slots)})\nClick to change the slot."
                    : $"{title}\nNo key known. Click to pick the slot."
            };

            var texture = step.HasIcon ? _icons.GetIcon(step.IconUrl) : null;
            Control face;
            if (texture != null)
            {
                face = new Image { Parent = chip, Location = new Point(7, 3), Size = new Point(32, 32), Texture = texture };
            }
            else
            {
                face = new Label
                {
                    Parent = chip, Location = new Point(3, 3), Size = new Point(40, 32), Text = SlotNames.Short(step.Slots),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Middle,
                    BackgroundColor = new Color(60, 60, 60, 200), ShowShadow = true, AutoSizeWidth = false, AutoSizeHeight = false
                };
            }

            var keyLabel = new Label
            {
                Parent = chip, Location = new Point(0, 37), Size = new Point(46, 18), Text = key.Length > 0 ? key : "?",
                Font = GameService.Content.DefaultFont12, HorizontalAlignment = HorizontalAlignment.Center,
                ShowShadow = true, AutoSizeWidth = false, AutoSizeHeight = false
            };

            // Children would otherwise swallow the click and hide the panel's tooltip.
            foreach (var control in new Control[] { chip, face, keyLabel })
            {
                control.BasicTooltipText = chip.BasicTooltipText;
                control.Click += (s, e) => SelectStep(step);
            }
        }

        private void SelectStep(RotationStep step)
        {
            _selectedOverrideKey = step?.OverrideKey;
            _suppressEvents = true;
            try
            {
                if (step == null || _current == null)
                {
                    _stepLabel.Text = "Click a step above to set which key it uses.";
                    _slotDropdown.Visible = false;
                }
                else
                {
                    _stepLabel.Text = $"Key slot for '{step.Name}' (applies everywhere it appears in this profile):";
                    // Rebuilt on every selection so each option shows the key currently bound to it.
                    _slotDropdown.Items.Clear();
                    _slotDropdown.Items.Add(AutoSlot);
                    foreach (var option in SlotNames.Assignable) _slotDropdown.Items.Add(SlotOption(option));
                    _slotDropdown.Visible = true;
                    _slotDropdown.SelectedItem = _current.SlotOverrides.TryGetValue(step.OverrideKey, out var chosen)
                        && SlotNames.TryParse(chosen, out var slot) ? SlotOption(slot) : AutoSlot;
                }
            }
            finally { _suppressEvents = false; }
            _previewDirty = true;
        }

        /// <summary>Dropdown text for a slot: its name, then the key bound to it ("Utility1  [E]").</summary>
        private string SlotOption(LogicalSlot slot)
        {
            var key = _keybinds.GetLabel(slot);
            return key.Length > 0 ? $"{slot}  [{key}]" : slot.ToString();
        }

        private void OnSlotChosen(object sender, ValueChangedEventArgs e)
        {
            if (_suppressEvents || _current == null || string.IsNullOrEmpty(_selectedOverrideKey)) return;
            if (string.IsNullOrEmpty(e.CurrentValue)) return;
            if (e.CurrentValue == AutoSlot) _current.SlotOverrides.Remove(_selectedOverrideKey);
            else _current.SlotOverrides[_selectedOverrideKey] = e.CurrentValue.Split(' ')[0];
            _previewDirty = true;
            SetStatus("Slot changed. Save & use to apply it to the overlay.");
        }

        // ---------------------------------------------------------------- plumbing

        private void OnKeybindsChanged(object sender, EventArgs e) { _previewDirty = true; }

        private void RefreshKeybindStatus() { _keybindStatusLabel.Text = _keybinds.Status ?? string.Empty; }
        private void SetStatus(string message) { _statusLabel.Text = message; }

        public override void UpdateContainer(GameTime gameTime)
        {
            base.UpdateContainer(gameTime);
            if (!this.Visible) return;

            // Rows and chips are rebuilt here, not inside the click/text handlers of the controls being replaced.
            if (_rowsDirty) { _rowsDirty = false; RebuildRows(); }
            if (_previewDirty) { _previewDirty = false; RebuildPreview(); RefreshKeybindStatus(); }
        }

        protected override void DisposeControl()
        {
            _keybinds.KeybindsChanged -= OnKeybindsChanged;
            base.DisposeControl();
        }
    }
}
