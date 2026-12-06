using System;
using System.Collections.Generic;
using Blish_HUD;
using Blish_HUD.Controls;
using Gw2RotationHelper.Models;
using Gw2RotationHelper.Services;
using Microsoft.Xna.Framework;

namespace Gw2RotationHelper.Controls
{
    public class HekiliQueueOverlay : Container
    {
        private readonly RotationEngine _engine;
        private readonly KeybindService _keybinds;
        private readonly IconService _icons;

        private readonly Panel _background;
        private readonly Label _emptyLabel;

        private readonly Panel _currentPanel;
        private readonly Image _currentIcon;
        private readonly Label _currentKeyLabel;
        private readonly Label _currentNameLabel;

        private class NextSlot
        {
            public Panel Panel;
            public Image Icon;
            public Label KeyLabel;
            public Label NameLabel;
        }

        private readonly List<NextSlot> _nextSlots = new List<NextSlot>();

        private bool _locked;
        private bool _dragging;
        private Point _dragStartMouse;
        private Point _dragStartLocation;

        public bool Locked { get => _locked; set { _locked = value; } }

        public HekiliQueueOverlay(RotationEngine engine, KeybindService keybinds, IconService icons)
        {
            _engine = engine;
            _keybinds = keybinds;
            _icons = icons;

            this.Size = new Point(500, 100);
            this.Location = new Point(300, 300);
            this.ZIndex = 100;
            this.Visible = true;
            this.ClipsBounds = false;

            _background = new Panel()
            {
                Parent = this,
                Location = new Point(0, 0),
                Size = this.Size,
                BackgroundColor = new Color(Color.Black, 0.45f),
                ShowBorder = true,
                Title = "",
                CanScroll = false
            };

            _emptyLabel = new Label()
            {
                Parent = _background,
                Location = new Point(10, 36),
                Size = new Point(470, 30),
                Text = "Sem perfil ativo. Clique no icone do modulo para abrir o editor.",
                ShowShadow = true,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            _currentPanel = new Panel()
            {
                Parent = _background,
                Location = new Point(8, 8),
                Size = new Point(150, 84),
                BackgroundColor = new Color(Color.Black, 0.20f),
                ShowBorder = true,
                CanScroll = false
            };

            _currentIcon = new Image()
            {
                Parent = _currentPanel,
                Location = new Point(6, 10),
                Size = new Point(64, 64),
                BasicTooltipText = ""
            };

            _currentKeyLabel = new Label()
            {
                Parent = _currentPanel,
                Location = new Point(74, 6),
                Size = new Point(70, 22),
                Text = "",
                ShowShadow = true,
                Font = GameService.Content.DefaultFont18,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            _currentNameLabel = new Label()
            {
                Parent = _currentPanel,
                Location = new Point(74, 28),
                Size = new Point(72, 52),
                Text = "",
                ShowShadow = true,
                WrapText = true,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            int x = 166;
            for (int i = 0; i < 3; i++)
            {
                var panel = new Panel()
                {
                    Parent = _background,
                    Location = new Point(x, 14),
                    Size = new Point(104, 72),
                    BackgroundColor = new Color(Color.Black, 0.12f),
                    ShowBorder = true,
                    CanScroll = false
                };

                var icon = new Image()
                {
                    Parent = panel,
                    Location = new Point(4, 12),
                    Size = new Point(48, 48),
                    BasicTooltipText = ""
                };

                var keyLbl = new Label()
                {
                    Parent = panel,
                    Location = new Point(56, 4),
                    Size = new Point(44, 18),
                    Text = "",
                    ShowShadow = true,
                    AutoSizeWidth = false,
                    AutoSizeHeight = false
                };

                var nameLbl = new Label()
                {
                    Parent = panel,
                    Location = new Point(56, 22),
                    Size = new Point(46, 46),
                    Text = "",
                    ShowShadow = true,
                    WrapText = true,
                    AutoSizeWidth = false,
                    AutoSizeHeight = false
                };

                _nextSlots.Add(new NextSlot { Panel = panel, Icon = icon, KeyLabel = keyLbl, NameLabel = nameLbl });
                x += 110;
            }

            _engine.StateChanged += OnEngineStateChanged;
            _keybinds.KeybindsChanged += OnKeybindsChanged;

            _background.LeftMouseButtonPressed += OnDragStart;
            _background.LeftMouseButtonReleased += OnDragEnd;
            _currentPanel.LeftMouseButtonPressed += OnDragStart;
            _currentPanel.LeftMouseButtonReleased += OnDragEnd;

            Refresh();
        }

        private void OnEngineStateChanged(object sender, EventArgs e) { Refresh(); }
        private void OnKeybindsChanged(object sender, EventArgs e) { Refresh(); }

        public void Refresh()
        {
            var steps = _engine.GetUpcomingSteps(4);
            bool hasSteps = steps != null && steps.Count > 0 && _engine.StepCount > 0;
            _emptyLabel.Visible = !hasSteps;
            _currentPanel.Visible = hasSteps;
            foreach (var slot in _nextSlots) slot.Panel.Visible = hasSteps;

            if (!hasSteps)
            {
                _currentIcon.Texture = null;
                _currentIcon.BasicTooltipText = "";
                _currentKeyLabel.Text = "";
                _currentNameLabel.Text = "";
                foreach (var slot in _nextSlots)
                {
                    slot.Icon.Texture = null;
                    slot.Icon.BasicTooltipText = "";
                    slot.KeyLabel.Text = "";
                    slot.NameLabel.Text = "";
                }
                return;
            }

            var current = steps[0];
            ApplyStepToCurrent(current);

            for (int i = 0; i < _nextSlots.Count; i++)
            {
                var stepIndex = i + 1;
                if (stepIndex < steps.Count) ApplyStepToNext(_nextSlots[i], steps[stepIndex]);
                else
                {
                    _nextSlots[i].Icon.Texture = null;
                    _nextSlots[i].Icon.BasicTooltipText = "";
                    _nextSlots[i].KeyLabel.Text = "";
                    _nextSlots[i].NameLabel.Text = "";
                }
            }
        }

        private void ApplyStepToCurrent(RotationStep step)
        {
            var key = _keybinds.GetLabelForSlotName(step.Slot);
            _currentKeyLabel.Text = string.IsNullOrWhiteSpace(key) ? " " : $"[{key}]";
            _currentNameLabel.Text = FormatStepName(step);
            _currentIcon.Texture = _icons?.GetIcon(step.IconUrl);
            _currentIcon.BasicTooltipText = BuildTooltip(step, key);
        }

        private void ApplyStepToNext(NextSlot slot, RotationStep step)
        {
            var key = _keybinds.GetLabelForSlotName(step.Slot);
            slot.KeyLabel.Text = string.IsNullOrWhiteSpace(key) ? "" : $"[{key}]";
            slot.NameLabel.Text = FormatStepName(step);
            slot.Icon.Texture = _icons?.GetIcon(step.IconUrl);
            slot.Icon.BasicTooltipText = BuildTooltip(step, key);
        }

        private static string BuildTooltip(RotationStep step, string key)
        {
            if (step == null) return "";
            var name = FormatStepName(step);
            if (!string.IsNullOrWhiteSpace(key)) return $"{name} ({key})";
            return name;
        }

        private static string FormatStepName(RotationStep step)
        {
            if (step == null) return "";
            var name = string.IsNullOrWhiteSpace(step.Name) ? step.SourceToken : step.Name;
            if (step.AlternativeNames != null && step.AlternativeNames.Count > 0)
                name = name + " / " + string.Join(" / ", step.AlternativeNames);
            return name;
        }

        private void OnDragStart(object sender, Blish_HUD.Input.MouseEventArgs e)
        {
            if (_locked) return;
            _dragging = true;
            _dragStartMouse = GameService.Input.Mouse.Position;
            _dragStartLocation = this.Location;
        }

        private void OnDragEnd(object sender, Blish_HUD.Input.MouseEventArgs e) { _dragging = false; }

        public override void UpdateContainer(GameTime gameTime)
        {
            base.UpdateContainer(gameTime);
            if (_dragging && !_locked)
            {
                var mouse = GameService.Input.Mouse.Position;
                var delta = new Point(mouse.X - _dragStartMouse.X, mouse.Y - _dragStartMouse.Y);
                this.Location = new Point(_dragStartLocation.X + delta.X, _dragStartLocation.Y + delta.Y);
                _background.Location = new Point(0, 0);
            }
        }

        protected override void DisposeControl()
        {
            _engine.StateChanged -= OnEngineStateChanged;
            _keybinds.KeybindsChanged -= OnKeybindsChanged;
            base.DisposeControl();
        }
    }
}
