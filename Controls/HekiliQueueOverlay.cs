using System;
using System.Collections.Generic;
using Blish_HUD;
using Blish_HUD.Controls;
using Gw2RotationHelper.Models;
using Gw2RotationHelper.Services;
using Microsoft.Xna.Framework;

namespace Gw2RotationHelper.Controls
{
    /// <summary>
    /// The on-screen queue: the step to press now (large) and the next three. Each tile shows the skill icon
    /// and the key the player has bound to it. Above them, the label of the line being played.
    /// </summary>
    public class HekiliQueueOverlay : Container
    {
        private const int NextCount = 3;
        private static readonly Color MissingKeyColor = new Color(255, 120, 120);

        private readonly RotationEngine _engine;
        private readonly KeybindService _keybinds;
        private readonly IconService _icons;

        private readonly Panel _background;
        private readonly Label _headerLabel;
        private readonly Label _emptyLabel;
        private readonly List<Tile> _tiles = new List<Tile>();

        private bool _dragging;
        private Point _dragStartMouse;
        private Point _dragStartLocation;
        private volatile bool _refreshPending = true;

        public bool Locked { get; set; }

        private class Tile
        {
            public Panel Panel;
            public Image Icon;
            public Label Fallback;
            public Label Key;
            public Label Name;
        }

        public HekiliQueueOverlay(RotationEngine engine, KeybindService keybinds, IconService icons)
        {
            _engine = engine;
            _keybinds = keybinds;
            _icons = icons;

            this.Size = new Point(650, 122);
            this.Location = new Point(300, 300);
            this.ZIndex = 100;
            this.ClipsBounds = false;

            _background = new Panel
            {
                Parent = this,
                Location = Point.Zero,
                Size = this.Size,
                BackgroundColor = new Color(Color.Black, 0.45f),
                ShowBorder = true,
                CanScroll = false
            };

            _headerLabel = new Label
            {
                Parent = _background,
                Location = new Point(10, 4),
                Size = new Point(630, 20),
                ShowShadow = true,
                TextColor = new Color(255, 220, 130),
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            _emptyLabel = new Label
            {
                Parent = _background,
                Location = new Point(10, 44),
                Size = new Point(630, 30),
                Text = "No rotation yet. Click the module icon to set one up.",
                ShowShadow = true,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            _tiles.Add(CreateTile(new Point(8, 26), new Point(190, 84), 64, GameService.Content.DefaultFont18));
            for (int i = 0; i < NextCount; i++)
                _tiles.Add(CreateTile(new Point(210 + i * 148, 34), new Point(138, 76), 44, GameService.Content.DefaultFont14));

            _engine.StateChanged += OnSourceChanged;
            _keybinds.KeybindsChanged += OnSourceChanged;

            _background.LeftMouseButtonPressed += OnDragStart;
            GameService.Input.Mouse.LeftMouseButtonReleased += OnDragEnd;
        }

        private Tile CreateTile(Point location, Point size, int iconSize, MonoGame.Extended.BitmapFonts.BitmapFont keyFont)
        {
            var panel = new Panel
            {
                Parent = _background,
                Location = location,
                Size = size,
                BackgroundColor = new Color(Color.Black, 0.25f),
                ShowBorder = true,
                CanScroll = false
            };
            panel.LeftMouseButtonPressed += OnDragStart;

            int iconY = (size.Y - iconSize) / 2 - 2;
            int textX = iconSize + 10;
            int textWidth = size.X - textX - 6;

            var icon = new Image { Parent = panel, Location = new Point(4, iconY), Size = new Point(iconSize, iconSize) };
            icon.LeftMouseButtonPressed += OnDragStart;

            // Shown in place of the icon when the skill could not be resolved: the bar position ("3", "F2").
            var fallback = new Label
            {
                Parent = panel,
                Location = new Point(4, iconY),
                Size = new Point(iconSize, iconSize),
                Font = GameService.Content.DefaultFont18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Middle,
                BackgroundColor = new Color(60, 60, 60, 200),
                ShowShadow = true,
                AutoSizeWidth = false,
                AutoSizeHeight = false,
                Visible = false
            };

            var key = new Label
            {
                Parent = panel,
                Location = new Point(textX, 2),
                Size = new Point(textWidth, 24),
                Font = keyFont,
                ShowShadow = true,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            var name = new Label
            {
                Parent = panel,
                Location = new Point(textX, 26),
                Size = new Point(textWidth, size.Y - 34),
                ShowShadow = true,
                WrapText = true,
                VerticalAlignment = VerticalAlignment.Top,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };

            return new Tile { Panel = panel, Icon = icon, Fallback = fallback, Key = key, Name = name };
        }

        // Raised from the input hook or the file watcher thread: only flag, repaint on the UI thread.
        private void OnSourceChanged(object sender, EventArgs e) { _refreshPending = true; }

        public void Refresh() { _refreshPending = true; }

        private void Repaint()
        {
            var steps = _engine.GetUpcomingSteps(_tiles.Count);
            bool hasSteps = steps.Count > 0;

            _emptyLabel.Visible = !hasSteps;
            _headerLabel.Visible = hasSteps;
            foreach (var tile in _tiles) tile.Panel.Visible = hasSteps;
            if (!hasSteps) return;

            var current = steps[0];
            var header = !string.IsNullOrWhiteSpace(current.LineLabel) ? current.LineLabel : current.Context;
            _headerLabel.Text = string.IsNullOrWhiteSpace(header)
                ? $"Step {_engine.CurrentIndex + 1}/{_engine.StepCount}"
                : $"{header}   ({_engine.CurrentIndex + 1}/{_engine.StepCount})";

            for (int i = 0; i < _tiles.Count; i++) Paint(_tiles[i], steps[i]);
        }

        private void Paint(Tile tile, RotationStep step)
        {
            var key = _keybinds.GetLabel(step.Slots);
            tile.Key.Text = key.Length > 0 ? key : "no key";
            tile.Key.TextColor = key.Length > 0 ? Color.White : MissingKeyColor;
            tile.Name.Text = DisplayName(step.Name);

            var texture = step.HasIcon ? _icons?.GetIcon(step.IconUrl) : null;
            tile.Icon.Texture = texture;
            tile.Icon.Visible = texture != null;
            tile.Fallback.Visible = texture == null;
            tile.Fallback.Text = SlotNames.Short(step.Slots);

            var tooltip = key.Length > 0 ? $"{step.Name} [{key}]" : $"{step.Name} (no key set - open the editor and click this step)";
            tile.Panel.BasicTooltipText = tooltip;
        }

        /// <summary>
        /// Short name for a tile. Morph skills are named "Offensive Protocol: Obliterate"; the part after the
        /// colon is what the player recognises, and it is the only part that fits in a tile.
        /// </summary>
        private static string DisplayName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            int colon = name.LastIndexOf(':');
            return colon >= 0 && colon < name.Length - 1 ? name.Substring(colon + 1).Trim() : name;
        }

        private void OnDragStart(object sender, Blish_HUD.Input.MouseEventArgs e)
        {
            if (Locked) return;
            _dragging = true;
            _dragStartMouse = GameService.Input.Mouse.Position;
            _dragStartLocation = this.Location;
        }

        private void OnDragEnd(object sender, Blish_HUD.Input.MouseEventArgs e) { _dragging = false; }

        public override void UpdateContainer(GameTime gameTime)
        {
            base.UpdateContainer(gameTime);

            if (_refreshPending)
            {
                _refreshPending = false;
                Repaint();
            }

            if (_dragging && !Locked)
            {
                var mouse = GameService.Input.Mouse.Position;
                this.Location = new Point(_dragStartLocation.X + mouse.X - _dragStartMouse.X, _dragStartLocation.Y + mouse.Y - _dragStartMouse.Y);
            }
        }

        protected override void DisposeControl()
        {
            _engine.StateChanged -= OnSourceChanged;
            _keybinds.KeybindsChanged -= OnSourceChanged;
            GameService.Input.Mouse.LeftMouseButtonReleased -= OnDragEnd;
            base.DisposeControl();
        }
    }
}
