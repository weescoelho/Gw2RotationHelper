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

        private readonly Panel _background;
        private readonly Label _emptyLabel;

        private readonly Panel _currentPanel;
        private readonly Label _currentKeyLabel;
        private readonly Label _currentNameLabel;
        private readonly List<Label> _nextLabels = new List<Label>();

        private bool _locked;
        private bool _dragging;
        private Point _dragStartMouse;
        private Point _dragStartLocation;

        public bool Locked { get => _locked; set { _locked = value; } }

        public HekiliQueueOverlay(RotationEngine engine, KeybindService keybinds)
        {
            _engine = engine;
            _keybinds = keybinds;

            this.Size = new Point(430, 96);
            this.Location = new Point(300, 300);
            this.ZIndex = 100;
            this.Visible = true;
            this.ClipsBounds = false;

            _background = new Panel()
            {
                Parent = this,
                Location = new Point(0, 0),
                Size = this.Size,
                BackgroundColor = new Color(Color.Black, 0.55f),
                ShowBorder = true,
                Title = "",
                CanScroll = false
            };

            _emptyLabel = new Label()
            {
                Parent = _background,
                Location = new Point(10, 34),
                Size = new Point(400, 30),
                Text = "Sem perfil ativo. Clique no icone do modulo para abrir o editor.",
                ShowShadow = true,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            _currentPanel = new Panel()
            {
                Parent = _background,
                Location = new Point(8, 8),
                Size = new Point(128, 80),
                BackgroundColor = new Color(Color.Black, 0.25f),
                ShowBorder = true,
                CanScroll = false
            };

            _currentKeyLabel = new Label()
            {
                Parent = _currentPanel,
                Location = new Point(6, 4),
                Size = new Point(116, 22),
                Text = "",
                ShowShadow = true,
                Font = GameService.Content.DefaultFont18,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            _currentNameLabel = new Label()
            {
                Parent = _currentPanel,
                Location = new Point(6, 28),
                Size = new Point(116, 46),
                Text = "",
                ShowShadow = true,
                WrapText = true,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            int x = 144;
            for (int i = 0; i < 3; i++)
            {
                var panel = new Panel()
                {
                    Parent = _background,
                    Location = new Point(x, 16),
                    Size = new Point(88, 64),
                    BackgroundColor = new Color(Color.Black, 0.15f),
                    ShowBorder = true,
                    CanScroll = false
                };

                var lbl = new Label()
                {
                    Parent = panel,
                    Location = new Point(4, 4),
                    Size = new Point(80, 56),
                    Text = "",
                    ShowShadow = true,
                    WrapText = true,
                    AutoSizeWidth = false,
                    AutoSizeHeight = false
                };

                _nextLabels.Add(lbl);
                x += 94;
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
            foreach (var lbl in _nextLabels) lbl.Parent.Visible = hasSteps;

            if (!hasSteps)
            {
                _currentKeyLabel.Text = "";
                _currentNameLabel.Text = "";
                foreach (var lbl in _nextLabels) lbl.Text = "";
                return;
            }

            var current = steps[0];
            var key = _keybinds.GetLabelForSlotName(current.Slot);
            _currentKeyLabel.Text = string.IsNullOrWhiteSpace(key) ? " " : $"[{key}]";
            _currentNameLabel.Text = FormatStepName(current);

            for (int i = 0; i < _nextLabels.Count; i++)
            {
                var stepIndex = i + 1;
                if (stepIndex < steps.Count)
                {
                    var s = steps[stepIndex];
                    var k = _keybinds.GetLabelForSlotName(s.Slot);
                    _nextLabels[i].Text = (string.IsNullOrWhiteSpace(k) ? "" : $"[{k}] ") + FormatStepName(s);
                }
                else
                {
                    _nextLabels[i].Text = "";
                }
            }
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
