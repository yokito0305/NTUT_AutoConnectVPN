using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AutoVPN
{
    // Keep WinForms in charge of keyboard navigation, checked state and submenu placement.
    internal sealed class TrayMenuRenderer : ToolStripRenderer, IDisposable
    {
        private readonly float scale;
        private readonly Font label, small, heading, icons;
        private const TextFormatFlags MeasureFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine;
        private const TextFormatFlags Flags = MeasureFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        internal TrayMenuRenderer(float scale)
        {
            this.scale = scale;
            label = new Font(TrayPane.Chinese, Px(13), GraphicsUnit.Pixel);
            small = new Font(TrayPane.Chinese, Px(12), GraphicsUnit.Pixel);
            heading = new Font(TrayPane.Chinese, Px(14), FontStyle.Bold, GraphicsUnit.Pixel);
            icons = new Font("Segoe MDL2 Assets", Px(15), GraphicsUnit.Pixel);
        }

        private int Px(int value) { return (int)Math.Round(value * scale); }

        private static int TextWidth(string value, Font font)
        {
            return TextRenderer.MeasureText(value, font, Size.Empty, MeasureFlags).Width;
        }

        internal void Apply(ToolStripDropDownMenu menu)
        {
            menu.ShowCheckMargin = menu.ShowImageMargin = false;
            menu.BackColor = TrayPane.Surface;
            menu.ForeColor = TrayPane.White;
            menu.Font = label;
            menu.Renderer = this;
            menu.SizeChanged += delegate {
                if (menu.Width < Px(20) || menu.Height < Px(20)) return;
                using (var path = TrayPane.Rounded(menu.ClientRectangle, Px(10))) menu.Region = new Region(path);
            };
            foreach (ToolStripItem item in menu.Items)
            {
                var group = item as ToolStripMenuItem;
                if (group != null && group.HasDropDownItems) Apply((ToolStripDropDownMenu)group.DropDown);
            }
            SizeMenu(menu);
        }

        internal void SizeMenu(ToolStripDropDownMenu menu)
        {
            bool root = menu is TrayMenu;
            int width = Px(root ? 280 : 146), rows = 0;
            // WinForms can cap a drop-down at the primary working height even on a taller screen.
            int room = Math.Min(Screen.FromPoint(Cursor.Position).WorkingArea.Height,
                Screen.PrimaryScreen.WorkingArea.Height) - Px(16);
            foreach (ToolStripItem item in menu.Items)
            {
                if (!item.Available) continue;
                if (item is ToolStripSeparator) { room -= Px(11); continue; }
                var row = item as TrayMenuItem;
                if (row != null && row.Symbol == MenuSymbol.Status) room -= Px(33);
                else if (row != null && row.Symbol == MenuSymbol.Shield) room -= Px(23);
                else rows++;
                width = Math.Max(width, TextWidth(item.Text, label) + Px(root ? 96 : 60));
            }
            int rowHeight = Math.Max(label.Height + Px(4), Math.Min(Px(32), room / Math.Max(1, rows)));
            menu.SuspendLayout();
            menu.MinimumSize = new Size(width, 0);
            foreach (ToolStripItem item in menu.Items)
            {
                var row = item as TrayMenuItem;
                int height = item is ToolStripSeparator ? Px(11) : rowHeight;
                if (row != null && row.Symbol == MenuSymbol.Status) height = Px(33);
                if (row != null && row.Symbol == MenuSymbol.Shield) height = Px(23);
                item.AutoSize = false;
                item.Size = new Size(width, height);
            }
            menu.ResumeLayout();
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(TrayPane.Surface);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var box = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = TrayPane.Rounded(box, Px(10)))
            using (var pen = new Pen(TrayPane.Line)) e.Graphics.DrawPath(pen, path);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(TrayPane.Line)) e.Graphics.DrawLine(pen, Px(12), y, e.Item.Width - Px(12), y);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
            var rect = new Rectangle(Px(6), 1, e.Item.Width - Px(12), e.Item.Height - 2);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = TrayPane.Rounded(rect, Px(6)))
            using (var brush = new SolidBrush(TrayPane.Soft)) e.Graphics.FillPath(brush, path);
        }

        private void Symbol(Graphics g, int code, Rectangle box, Color color)
        {
            TextRenderer.DrawText(g, ((char)code).ToString(), icons, box, color, Flags | TextFormatFlags.HorizontalCenter);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var item = (ToolStripMenuItem)e.Item;
            var row = item as TrayMenuItem;
            var g = e.Graphics;
            int height = item.Height, right = item.Width - Px(16);
            var glyph = new Rectangle(Px(10), 0, Px(24), height);
            var ink = item.Enabled ? TrayPane.White : Artwork.Dim;
            Font face = label;
            if (row == null)
            {
                if (item.Checked)
                {
                    ink = Artwork.Mint;
                    Symbol(g, 0xE73E, glyph, ink);
                }
            }
            else
            {
                if (row.Symbol == MenuSymbol.Status)
                {
                    face = heading;
                    ink = item.ForeColor;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var brush = new SolidBrush(ink))
                        g.FillEllipse(brush, Px(18), (height - Px(8)) / 2, Px(8), Px(8));
                }
                else
                {
                    if (row.Symbol == MenuSymbol.Shield) { face = small; ink = TrayPane.Muted; }
                    Color icon = item.Selected && item.Enabled ? Artwork.Mint : TrayPane.Muted;
                    if (row.Symbol == MenuSymbol.Remove && item.Enabled) icon = Artwork.Red;
                    Symbol(g, (int)row.Symbol, glyph, icon);
                }
                if (item.HasDropDownItems) right -= Px(20);
                if (row.Value != null)
                {
                    int width = TextWidth(row.Value, small) + Px(2);
                    TextRenderer.DrawText(g, row.Value, small, new Rectangle(right - width, 0, width, height),
                        row.Symbol == MenuSymbol.Mode ? Artwork.Mint : TrayPane.Muted, Flags | TextFormatFlags.Right);
                    right -= width + Px(8);
                }
                if (item.CheckOnClick || item is StartupMenuItem)
                {
                    DrawSwitch(g, new Rectangle(right - Px(29), (height - Px(16)) / 2, Px(29), Px(16)), item.Checked);
                    right -= Px(36);
                }
            }
            int left = Px(row == null ? 39 : 43);
            TextRenderer.DrawText(g, item.Text, face, new Rectangle(left, 0, right - left, height), ink, Flags);
        }

        private void DrawSwitch(Graphics g, Rectangle box, bool on)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = TrayPane.Rounded(box, box.Height / 2))
            using (var brush = new SolidBrush(on ? Artwork.Mint : Color.FromArgb(68, 84, 105))) g.FillPath(brush, path);
            int inset = Px(3), d = box.Height - 2 * inset;
            using (var brush = new SolidBrush(on ? TrayPane.Surface : TrayPane.White))
                g.FillEllipse(brush, on ? box.Right - inset - d : box.Left + inset, box.Top + inset, d, d);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            int x = e.Item.Width - Px(20), y = e.Item.Height / 2, d = Px(4);
            int offset = e.Direction == ArrowDirection.Left ? Px(-2) : Px(2);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(TrayPane.Muted, 1.4f * scale))
                e.Graphics.DrawLines(pen, new[] { new Point(x - offset, y - d), new Point(x + offset, y),
                    new Point(x - offset, y + d) });
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            // The indicator is drawn with the row text so it aligns across nested menus.
        }

        public void Dispose()
        {
            label.Dispose();
            small.Dispose();
            heading.Dispose();
            icons.Dispose();
        }
    }
}
