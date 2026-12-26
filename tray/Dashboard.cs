using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AutoVPN
{
    // One activation boundary for the split button, its popup and the details pane.
    // No focus changes between these controls should dismiss the tray.
    internal sealed class Dashboard : Form
    {
        private const int Inset = 10;
        private readonly ConnectionPane main;
        private readonly DetailsPane details;
        private Point anchor;
        private Point? draggedPosition;
        private Rectangle work;
        private bool expanded;

        internal Dashboard(Action<Command> execute, Action<Point> menu, string server,
            Action<TransportMode> selectMode, float dpi = 0, Rectangle area = default(Rectangle))
        {
            Text = "NTUT AutoVPN";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = DoubleBuffered = KeyPreview = true;
            BackColor = TrayPane.Surface;
            work = area.IsEmpty ? Screen.FromPoint(Cursor.Position).WorkingArea : area;
            anchor = new Point(work.Right, work.Bottom);
            if (dpi <= 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX;
            float scale = Math.Min(dpi / 96f, Math.Min((work.Height - 2 * Inset) / (float)DetailsPane.LogicalHeight,
                (work.Width - 2 * Inset) / (float)TrayPane.LogicalWidth));
            main = new ConnectionPane(scale, execute, menu, selectMode, () => Expand(!expanded), server);
            details = new DetailsPane(scale, server, () => Expand(false));
            details.Left = main.Width + (int)Math.Round(10 * scale);
            details.Visible = false;
            // Reserve a stable native window. The region exposes only the panes in use.
            ClientSize = new Size(details.Right, details.Height);
            Controls.AddRange(new Control[] { main, details });
            EnableDrag(main);
            EnableDrag(details);
            LayoutPanes();
            // Moving focus to the panel's own update window should keep the current page.
            Deactivate += delegate { if (OwnedForms.Length == 0) Hide(); };
            VisibleChanged += delegate { if (!Visible) { main.CloseModes(false); Expand(false); } };
        }

        internal void Reveal(Point point)
        {
            PositionAt(point, Screen.FromPoint(point).WorkingArea);
            Show();
            Activate();
        }

        internal void PositionAt(Point point, Rectangle area)
        {
            anchor = point;
            if (work != area) draggedPosition = null;
            work = area;
            LayoutPanes();
        }

        // Painted text and background belong to the pane. Buttons handle their own mouse input.
        private void EnableDrag(TrayPane pane)
        {
            Point? grab = null;
            pane.MouseDown += (sender, e) => {
                if (e.Button == MouseButtons.Left)
                    grab = new Point(pane.Left + e.X, pane.Top + e.Y - main.Top);
            };
            pane.MouseMove += (sender, e) => {
                if (!grab.HasValue || e.Button != MouseButtons.Left) return;
                var cursor = pane.PointToScreen(e.Location);
                MovePanel(new Point(cursor.X - grab.Value.X, cursor.Y - grab.Value.Y),
                    Screen.FromPoint(cursor).WorkingArea);
            };
            pane.MouseUp += delegate { grab = null; };
            pane.MouseCaptureChanged += delegate { if (!pane.Capture) grab = null; };
        }

        internal void MovePanel(Point location, Rectangle area)
        {
            work = area;
            // Keep both panes together while dragging. A collapsed pane can travel the full height.
            var target = FitMain(location);
            Location = new Point(target.X, FitTop(target.Y - main.Top, Height));
            if (!expanded && main.Top != target.Y - Top)
            {
                main.Top = target.Y - Top;
                UpdateRegion();
            }
            draggedPosition = new Point(Left, Top + main.Top);
        }

        private int FitTop(int top, int height)
        {
            return Math.Max(work.Top + Inset, Math.Min(top, work.Bottom - height - Inset));
        }

        private Point FitMain(Point point)
        {
            int left = work.Left + Inset;
            // On a narrow monitor allow pulling the details into view, leaving a grip on the main pane.
            if (expanded) left = Math.Min(left, Math.Max(work.Right - Width - Inset, work.Left - main.Width + 48));
            return new Point(Math.Max(left, Math.Min(point.X, work.Right - main.Width - Inset)),
                FitTop(point.Y, main.Height));
        }

        internal void Expand(bool open)
        {
            if (expanded == open) return;
            expanded = open;
            main.CloseModes();
            main.ShowingDetails(open);
            if (!open) main.FocusDetails();
            details.Visible = open;
            UpdateRegion();
            if (open) details.FocusClose();
            else details.ShowHistory(false);
        }

        private void LayoutPanes()
        {
            var start = new Point(Math.Min(anchor.X - Width / 2, work.Right - Width - Inset),
                anchor.Y >= work.Top + Inset + main.Height + 12 ? anchor.Y - main.Height - 12 : anchor.Y + 16);
            var point = FitMain(draggedPosition ?? start);
            int frameTop = point.Y + main.Height / 2 >= work.Top + work.Height / 2
                ? point.Y + main.Height - Height : point.Y;
            Location = new Point(point.X, FitTop(frameTop, Height));
            main.Top = point.Y - Top;
            UpdateRegion();
        }

        private void UpdateRegion()
        {
            var shape = new Region();
            shape.MakeEmpty();
            main.IncludeBounds(shape);
            if (expanded) details.IncludeBounds(shape);
            Region = shape;
        }

        internal void RefreshSession(Session session, DateTime now, int hours, int warning, bool busy,
            TransportMode mode = TransportMode.EspPreferred)
        {
            int previousHeight = main.Height;
            main.RefreshSession(session, now, hours, warning, busy, mode);
            details.RefreshSession(session, now);
            if (previousHeight != main.Height) LayoutPanes();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape)
            {
                if (main.CloseModes()) return true;
                if (details.History) details.ShowHistory(false);
                else if (expanded) Expand(false);
                else Hide();
                return true;
            }
            if (key == (Keys.Alt | Keys.Down) && main.Visible) { main.OpenModes(); return true; }
            return base.ProcessCmdKey(ref msg, key);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }
    }

    internal abstract class TrayPane : UserControl
    {
        internal const int LogicalWidth = 356;
        internal static readonly Color Surface = Color.FromArgb(21, 30, 44);
        internal static readonly Color Soft = Color.FromArgb(41, 55, 74);
        internal static readonly Color White = Color.FromArgb(242, 247, 252);
        internal static readonly Color Muted = Color.FromArgb(173, 190, 210);
        internal static readonly Color Line = Color.FromArgb(48, 65, 87);
        internal const string Chinese = "Microsoft JhengHei UI";
        protected const string Latin = "Segoe UI Semibold";
        private readonly float scale;

        protected TrayPane(float scale, int height)
        {
            this.scale = scale;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            BackColor = Surface;
            Size = new Size(Px(LogicalWidth), Px(height));
        }

        protected int Px(int units) { return (int)Math.Round(units * scale); }

        protected Rectangle Box(int x, int y, int width, int height)
        {
            return Rectangle.FromLTRB(Px(x), Px(y), Px(x + width), Px(y + height));
        }

        internal static GraphicsPath Rounded(Rectangle box, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(box.Left, box.Top, d, d, 180, 90);
            path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
            path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
            path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal void IncludeBounds(Region region)
        {
            using (var path = Rounded(Bounds, Px(13))) region.Union(path);
        }

        protected void Frame(Graphics g, Control control, int radius)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Rounded(new Rectangle(0, 0, control.Width - 1, control.Height - 1), Px(radius)))
            using (var pen = new Pen(Line)) g.DrawPath(pen, path);
        }

        protected Button AddButton(string name, string text, Rectangle bounds, Action click, Control parent = null)
        {
            var button = new Button {
                Name = name, Bounds = bounds, Text = text, BackColor = Soft, ForeColor = White,
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, UseMnemonic = false,
                Font = new Font(Chinese, Px(14), FontStyle.Bold, GraphicsUnit.Pixel)
            };
            button.FlatAppearance.BorderSize = 0;
            Round(button, 8);
            button.Click += delegate { click(); };
            (parent ?? this).Controls.Add(button);
            return button;
        }

        protected void Round(Control control, int radius, bool flatLeft = false, bool flatRight = false)
        {
            var rect = control.ClientRectangle;
            if (flatLeft) rect.X -= Px(radius);
            if (flatLeft || flatRight) rect.Width += Px(radius);
            using (var path = Rounded(rect, Px(radius))) control.Region = new Region(path);
        }

        protected Button Link(string name, string text, Rectangle bounds, Action click)
        {
            var button = AddButton(name, text, bounds, click);
            button.Font = new Font(Chinese, Px(13), FontStyle.Regular, GraphicsUnit.Pixel);
            button.BackColor = Surface;
            button.ForeColor = Artwork.Mint;
            button.FlatAppearance.MouseOverBackColor = Soft;
            return button;
        }

        protected void LabelText(Graphics g, string value, int x, int y, int width, int height, int size,
            Color color, bool right = false, string face = Chinese, FontStyle style = FontStyle.Regular,
            string suffix = null)
        {
            const TextFormatFlags measure = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            var flags = measure | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            if (right) flags |= TextFormatFlags.Right;
            var bounds = Box(x, y, width, height);
            using (var font = new Font(face, Px(size), style, GraphicsUnit.Pixel))
            {
                // Keep the index visible when the interface name needs an ellipsis.
                if (suffix != null)
                {
                    TextRenderer.DrawText(g, suffix, font, bounds, color, flags | TextFormatFlags.Right);
                    bounds.Width -= TextRenderer.MeasureText(g, suffix, font, Size.Empty, measure).Width;
                }
                TextRenderer.DrawText(g, value ?? "—", font, bounds, color, flags);
            }
        }

        protected void Divider(Graphics g, int y)
        {
            using (var pen = new Pen(Line)) g.DrawLine(pen, Px(20), Px(y), Px(336), Px(y));
        }

        protected void Dot(Graphics g, int x, int y, Color color)
        {
            using (var brush = new SolidBrush(color)) g.FillEllipse(brush, Box(x, y, 8, 8));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Frame(e.Graphics, this, 13);
            Divider(e.Graphics, 55);
        }
    }
}
