using System;
using System.Collections.Generic;
using Blish_HUD;
using Blish_HUD.Controls;
using Gw2RotationHelper.Models;
using Gw2RotationHelper.Services;
using Microsoft.Xna.Framework;
using MonoGame.Extended.BitmapFonts;

namespace Gw2RotationHelper.Controls
{
    /// <summary>
    /// The on-screen queue: the step to press now (large) and the ones that follow, with the line label above.
    ///
    /// Two layouts. Normal: icon on the left, key and skill name on the right. Compact (below
    /// <see cref="CompactThreshold"/>): icon on top, key underneath, no name. The key is always shown.
    ///
    /// The panels must not use ShowBorder: a bordered Blish panel reserves 7 px at the top and bottom and
    /// clips its children there, which at small sizes hides the key completely.
    /// </summary>
    public class HekiliQueueOverlay : Container
    {
        private const float CompactThreshold = 0.7f;

        /// <summary>Text height in pixels. It does not scale: the game fonts have a fixed minimum size.</summary>
        private const int KeyHeight = 18;

        private static readonly Color MissingKeyColor = new Color(255, 120, 120);
        private static readonly Color HeaderColor = new Color(255, 220, 130);
        private static readonly Color SwapTextColor = new Color(255, 160, 50);
        private static readonly Color BoxColor = new Color(Color.Black, 0.45f);
        private static readonly Color TileColor = new Color(Color.Black, 0.35f);
        private static readonly Color SwapTileColor = new Color(190, 100, 10, 210);

        private readonly RotationEngine _engine;
        private readonly KeybindService _keybinds;
        private readonly IconService _icons;
        private readonly float _scale;
        private readonly bool _compact;
        private readonly int _nextCount;

        private readonly Panel _background;
        private readonly Label _headerLabel;
        private readonly Label _emptyLabel;
        private readonly List<Tile> _tiles = new List<Tile>();

        private bool _dragging;
        private Point _dragStartMouse;
        private Point _dragStartLocation;
        private volatile bool _refreshPending = true;

        public bool Locked { get; set; }

        private float _backgroundOpacity = 1f;

        /// <summary>How visible the boxes behind the skills are, 0 to 1. Icons and keys always stay solid.</summary>
        public float BackgroundOpacity
        {
            get => _backgroundOpacity;
            set
            {
                _backgroundOpacity = Math.Max(0f, Math.Min(1f, value));
                _background.BackgroundColor = BoxColor * _backgroundOpacity;
                _refreshPending = true;
            }
        }

        private class Tile
        {
            public Panel Panel;
            public Image Icon;
            public Label Fallback;
            public Label Key;
            public Label Name; // null in the compact layout
        }

        /// <param name="scale">1.0 is the designed size; 0.5 to 1.5 is the range offered in the settings.</param>
        /// <param name="nextCount">How many upcoming steps are shown after the current one.</param>
        public HekiliQueueOverlay(RotationEngine engine, KeybindService keybinds, IconService icons, float scale = 1f, int nextCount = 3)
        {
            _engine = engine;
            _keybinds = keybinds;
            _icons = icons;
            _scale = Math.Max(0.5f, Math.Min(1.5f, scale));
            _compact = _scale < CompactThreshold;
            _nextCount = Math.Max(1, Math.Min(8, nextCount));

            this.Location = new Point(300, 300);
            this.ZIndex = 100;
            this.ClipsBounds = false;

            _background = new Panel
            {
                Parent = this,
                Location = Point.Zero,
                BackgroundColor = BoxColor,
                CanScroll = false
            };
            _background.LeftMouseButtonPressed += OnDragStart;

            _headerLabel = CreateLabel(_background, new Point(6, 2), new Point(10, KeyHeight), GameService.Content.DefaultFont14);
            _headerLabel.TextColor = new Color(255, 220, 130);

            var size = _compact ? BuildCompactLayout() : BuildNormalLayout();
            this.Size = size;
            _background.Size = size;
            _headerLabel.Width = size.X - 12;

            _emptyLabel = CreateLabel(_background, new Point(6, KeyHeight + 4), new Point(size.X - 12, size.Y - KeyHeight - 8), GameService.Content.DefaultFont14);
            _emptyLabel.Text = "No rotation yet. Click the module icon.";
            _emptyLabel.WrapText = true;

            _engine.StateChanged += OnSourceChanged;
            _keybinds.KeybindsChanged += OnSourceChanged;
            GameService.Input.Mouse.LeftMouseButtonReleased += OnDragEnd;
        }

        /// <summary>Scales a 100% design value.</summary>
        private int S(int value) => Math.Max(1, (int)Math.Round(value * _scale));

        // ---------------------------------------------------------------- layouts

        private Point BuildNormalLayout()
        {
            bool large = _scale >= 0.85f;
            var currentKeyFont = large ? GameService.Content.DefaultFont18 : GameService.Content.DefaultFont14;
            var nextKeyFont = large ? GameService.Content.DefaultFont14 : GameService.Content.DefaultFont12;
            var nameFont = large ? GameService.Content.DefaultFont14 : GameService.Content.DefaultFont12;

            int top = Math.Max(S(26), KeyHeight + 4);
            AddNormalTile(new Point(S(8), top), new Point(S(190), S(84)), S(64), currentKeyFont, nameFont);
            for (int i = 0; i < _nextCount; i++)
                AddNormalTile(new Point(S(210 + i * 148), top + S(8)), new Point(S(138), S(76)), S(44), nextKeyFont, nameFont);

            return new Point(S(206 + _nextCount * 148), top + S(84) + S(8));
        }

        private void AddNormalTile(Point location, Point size, int iconSize, BitmapFont keyFont, BitmapFont nameFont)
        {
            var tile = AddTile(location, size, new Point(S(4), (size.Y - iconSize) / 2), iconSize, keyFont);

            int textX = iconSize + S(10);
            int textWidth = size.X - textX - S(4);
            tile.Key = CreateLabel(tile.Panel, new Point(textX, 2), new Point(textWidth, KeyHeight + 4), keyFont);

            int nameY = KeyHeight + 6;
            tile.Name = CreateLabel(tile.Panel, new Point(textX, nameY), new Point(textWidth, size.Y - nameY), nameFont);
            tile.Name.WrapText = true;
            tile.Name.VerticalAlignment = VerticalAlignment.Top;
        }

        private Point BuildCompactLayout()
        {
            const int gap = 4;
            int currentIcon = Math.Max(S(64), 36);
            int nextIcon = Math.Max(S(44), 28);

            // Wide enough for a key such as "Ctrl+R" even when the icon is narrower than the text.
            int currentWidth = Math.Max(currentIcon + 8, 56);
            int nextWidth = Math.Max(nextIcon + 8, 50);

            int top = KeyHeight + 4;
            int currentHeight = currentIcon + KeyHeight + 6;
            int nextHeight = nextIcon + KeyHeight + 6;

            int x = gap;
            AddCompactTile(new Point(x, top), new Point(currentWidth, currentHeight), currentIcon, GameService.Content.DefaultFont14);
            x += currentWidth + gap;

            for (int i = 0; i < _nextCount; i++)
            {
                // Bottom aligned, so all the keys sit on one row.
                AddCompactTile(new Point(x, top + currentHeight - nextHeight), new Point(nextWidth, nextHeight), nextIcon, GameService.Content.DefaultFont12);
                x += nextWidth + gap;
            }

            return new Point(x, top + currentHeight + gap);
        }

        private void AddCompactTile(Point location, Point size, int iconSize, BitmapFont keyFont)
        {
            var tile = AddTile(location, size, new Point((size.X - iconSize) / 2, 3), iconSize, keyFont);
            tile.Key = CreateLabel(tile.Panel, new Point(0, iconSize + 5), new Point(size.X, KeyHeight), keyFont);
            tile.Key.HorizontalAlignment = HorizontalAlignment.Center;
        }

        /// <summary>The parts both layouts share: the tile panel, the icon and its text stand-in.</summary>
        private Tile AddTile(Point location, Point size, Point iconLocation, int iconSize, BitmapFont font)
        {
            var panel = new Panel
            {
                Parent = _background,
                Location = location,
                Size = size,
                BackgroundColor = new Color(Color.Black, 0.35f),
                CanScroll = false
            };
            panel.LeftMouseButtonPressed += OnDragStart;

            var icon = new Image { Parent = panel, Location = iconLocation, Size = new Point(iconSize, iconSize) };
            icon.LeftMouseButtonPressed += OnDragStart;

            // Shown in place of the icon when the skill could not be resolved: the bar position ("3", "F2").
            var fallback = CreateLabel(panel, iconLocation, new Point(iconSize, iconSize), font);
            fallback.HorizontalAlignment = HorizontalAlignment.Center;
            fallback.BackgroundColor = new Color(60, 60, 60, 200);
            fallback.Visible = false;

            var tile = new Tile { Panel = panel, Icon = icon, Fallback = fallback };
            _tiles.Add(tile);
            return tile;
        }

        private Label CreateLabel(Container parent, Point location, Point size, BitmapFont font)
        {
            var label = new Label
            {
                Parent = parent,
                Location = location,
                Size = size,
                Font = font,
                ShowShadow = true,
                AutoSizeWidth = false,
                AutoSizeHeight = false
            };
            label.LeftMouseButtonPressed += OnDragStart;
            return label;
        }

        // ---------------------------------------------------------------- painting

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
            var progress = string.IsNullOrWhiteSpace(header)
                ? $"Step {_engine.Progress}"
                : $"{header}   ({_engine.Progress})";

            // The header calls the bar change: now, or right after the current press.
            if (current.IsSwap)
            {
                _headerLabel.Text = SwapText(current).ToUpperInvariant();
                _headerLabel.TextColor = SwapTextColor;
            }
            else if (steps.Count > 1 && steps[1].IsSwap)
            {
                _headerLabel.Text = "Next: " + SwapText(steps[1]);
                _headerLabel.TextColor = SwapTextColor;
            }
            else
            {
                _headerLabel.Text = progress;
                _headerLabel.TextColor = HeaderColor;
            }

            for (int i = 0; i < _tiles.Count; i++) Paint(_tiles[i], steps[i]);
        }

        private void Paint(Tile tile, RotationStep step)
        {
            var key = _keybinds.GetLabel(step.Slots);
            tile.Key.Text = key.Length > 0 ? key : "?";
            tile.Key.TextColor = key.Length > 0 ? Color.White : MissingKeyColor;
            if (tile.Name != null) tile.Name.Text = step.IsSwap ? SwapText(step) : DisplayName(step.Name);
            // The swap warning keeps at least half strength, so it is still seen with the boxes turned off.
            tile.Panel.BackgroundColor = step.IsSwap
                ? SwapTileColor * Math.Max(_backgroundOpacity, 0.5f)
                : TileColor * _backgroundOpacity;

            var texture = step.HasIcon ? _icons?.GetIcon(step.IconUrl) : null;
            tile.Icon.Texture = texture;
            tile.Icon.Visible = texture != null;
            tile.Fallback.Visible = texture == null;
            tile.Fallback.Text = SlotNames.Short(step.Slots);

            // The compact layout has no name on screen, so the tooltip carries it.
            var tooltip = key.Length > 0 ? $"{step.Name} [{key}]" : $"{step.Name} (no key set - open the editor and click this step)";
            tile.Panel.BasicTooltipText = tooltip;
            tile.Icon.BasicTooltipText = tooltip;
        }

        private static string SwapText(RotationStep step) =>
            step.SwapTo.Length > 0 ? "Swap: " + step.SwapTo : "Swap weapons";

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

        // ---------------------------------------------------------------- dragging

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
