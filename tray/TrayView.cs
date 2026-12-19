using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static class TrayText
    {
        // NTUT VPN FAQ: https://cnc.ntut.edu.tw/p/404-1004-61679.php?Lang=zh-tw
        internal const string LockoutWarning = "帳密輸錯 3 次會鎖定帳號，請停止重試。";
        internal const string LockoutRetry = "反覆重試可能讓鎖定延長至數小時。";

        internal static string RemainingLabel(Session session)
        {
            return session.Expires.HasValue ? "剩餘時間" : "預估剩餘";
        }

        internal static string Tooltip(Session session, DateTime now, int hours)
        {
            // Keep the native tooltip within the .NET Framework limit without cutting a line.
            var status = session.Online && session.RouteError ? "路由異常" : session.Detail;
            string title = "NTUT AutoVPN · " + status;
            if (!session.Online) return title;
            return title + "\n" + RemainingLabel(session) + "　" + Session.Clock(session.Remaining(now, hours)) +
                "\n" + session.DeadlineLabel + "　" + session.Deadline(hours).ToString("HH:mm");
        }
    }

    internal static class Artwork
    {
        internal static readonly Color Mint = Color.FromArgb(71, 222, 183);
        internal static readonly Color Amber = Color.FromArgb(255, 190, 83);
        internal static readonly Color Red = Color.FromArgb(255, 117, 126);
        internal static readonly Color Dim = Color.FromArgb(154, 172, 194);
        internal static Color Accent(Session s, TimeSpan left, int reminder)
        {
            if (s.RouteError || s.State == State.Failed) return Red;
            if (s.State == State.Starting || s.Online && left.TotalMinutes <= reminder) return Amber;
            return s.Online ? Mint : Dim;
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        internal static Icon Make(Color color, string digits)
        {
            using (var b = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(b))
            using (var fill = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                if (String.IsNullOrEmpty(digits))
                {
                    using (var p = new GraphicsPath())
                    {
                        p.AddLines(new[] { new Point(4, 12), new Point(32, 2), new Point(60, 12) });
                        p.AddBezier(60, 12, 61, 39, 53, 53, 32, 63);
                        p.AddBezier(32, 63, 11, 53, 3, 39, 4, 12);
                        g.FillPath(fill, p);
                    }
                    using (var pen = new Pen(Color.FromArgb(13, 33, 48), 7))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new[] { new Point(17, 40), new Point(17, 23), new Point(32, 36), new Point(47, 23), new Point(47, 40) });
                    }
                }
                else
                {
                    g.FillRectangle(fill, 0, 5, 64, 54);
                    using (var font = new Font("Arial", digits.Length > 2 ? 33 : 46, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(digits, font, Brushes.Black, new RectangleF(-6, 1, 76, 64), center);
                }
                var h = b.GetHicon();
                try { using (var icon = Icon.FromHandle(h)) return (Icon)icon.Clone(); }
                finally { DestroyIcon(h); }
            }
        }
    }

    internal sealed class Dashboard : Form
    {
        private readonly Button primary, secondary;
        private readonly Action<Command> execute;
        private Session session = new Session();
        private DateTime now;
        private int hours, reminder;
        private readonly float scale;
        private const string Chinese = "Microsoft JhengHei UI";
        private const string Latin = "Segoe UI Semibold";
        private static readonly Color White = Color.FromArgb(242, 247, 252);
        private static readonly Color Muted = Color.FromArgb(173, 190, 210);
        private static readonly Color Line = Color.FromArgb(47, 64, 84);
        private bool busy;
        private readonly Bitmap brand;
        internal Dashboard(Action<Command> execute, Action<Point> menu)
        {
            this.execute = execute;
            using (var shield = Artwork.Make(Artwork.Mint, null)) brand = shield.ToBitmap();
            Text = "NTUT AutoVPN";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(21, 30, 44);
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            ClientSize = new Size(Px(352), Px(306));
            primary = AddButton(20, 246, 150, 40, "連線", () => this.execute(session.Online ? Command.Reconnect : Command.Connect));
            secondary = AddButton(182, 246, 150, 40, "中斷連線", () => this.execute(session.Online ? Command.Disconnect : Command.Log));
            var more = AddButton(300, 13, 32, 30, "", () => menu(PointToScreen(new Point(Px(222), Px(46)))));
            more.AccessibleName = "更多操作與設定";
            more.BackColor = BackColor;
            more.FlatAppearance.MouseOverBackColor = Line;
            more.Paint += delegate(object sender, PaintEventArgs args)
            {
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(Muted))
                    for (int offset = -6; offset <= 6; offset += 6)
                        args.Graphics.FillEllipse(brush, Px(16 + offset) - 1.5f * scale,
                            Px(15) - 1.5f * scale, 3 * scale, 3 * scale);
            };
            Deactivate += delegate { Hide(); };
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Hide(); };
        }

        private int Px(int n) { return (int)Math.Round(n * scale); }

        private Button AddButton(int x, int y, int width, int height, string label, Action click)
        {
            var b = new Button {
                Bounds = new Rectangle(Px(x), Px(y), Px(width), Px(height)),
                BackColor = Color.FromArgb(41, 55, 74), ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat, Text = label, Cursor = Cursors.Hand,
                Font = new Font(Chinese, Px(14), FontStyle.Bold, GraphicsUnit.Pixel)
            };
            b.FlatAppearance.BorderSize = 0;
            using (var path = new GraphicsPath())
            {
                int d = Px(14);
                path.AddArc(0, 0, d, d, 180, 90);
                path.AddArc(b.Width - d, 0, d, d, 270, 90);
                path.AddArc(b.Width - d, b.Height - d, d, d, 0, 90);
                path.AddArc(0, b.Height - d, d, d, 90, 90);
                path.CloseFigure();
                b.Region = new Region(path);
            }
            b.Click += delegate { click(); };
            Controls.Add(b);
            return b;
        }

        internal void Reveal(Point anchor)
        {
            Rectangle work = Screen.FromPoint(anchor).WorkingArea;
            Location = new Point(Math.Max(work.Left, Math.Min(anchor.X - Width / 2, work.Right - Width - 10)),
                anchor.Y > work.Top + Height + 14 ? Math.Min(work.Bottom - Height - 10, anchor.Y - Height - 12) :
                Math.Min(work.Bottom - Height, anchor.Y + 16));
            Show();
            Activate();
        }

        internal void RefreshSession(Session s, DateTime time, int fallback, int threshold, bool pending)
        {
            session = s; now = time; hours = fallback; reminder = threshold; busy = pending;
            primary.Enabled = !busy && (s.Online || s.CanStart);
            primary.Text = busy ? "處理中…" : s.Online ? "重新連線" : "連線";
            primary.BackColor = primary.Enabled ? Artwork.Mint : Artwork.Dim;
            primary.ForeColor = BackColor;
            secondary.Text = s.Online ? "中斷連線" : "查看日誌";
            secondary.Enabled = !busy;
            Invalidate();
        }

        private void LabelText(Graphics g, string value, int x, int y, int width, int height, int size,
            Color color, bool right = false, string face = Chinese, FontStyle style = FontStyle.Regular)
        {
            var bounds = Rectangle.FromLTRB(Px(x), Px(y), Px(x + width), Px(y + height));
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (right) flags |= TextFormatFlags.Right;
            using (var font = new Font(face, Px(size), style, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, value, font, bounds, color, flags);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var left = session.Remaining(now, hours);
            var accent = Artwork.Accent(session, left, reminder);
            g.DrawImage(brand, new Rectangle(Px(19), Px(16), Px(24), Px(24)));
            LabelText(g, "NTUT AutoVPN", 51, 12, 149, 32, 16, White, face: Latin);
            using (var line = new Pen(Line)) g.DrawLine(line, Px(20), Px(56), Px(332), Px(56));
            if (session.Online)
            {
                using (var dot = new SolidBrush(accent))
                    g.FillEllipse(dot, Px(session.RouteError ? 220 : 233), Px(24), Px(8), Px(8));
                LabelText(g, session.RouteError ? "路由異常" : "已連線", 231, 12, 58, 32, 13, accent, true, style: FontStyle.Bold);
                LabelText(g, TrayText.RemainingLabel(session), 20, 72, 205, 22, 14, Muted);
                LabelText(g, session.DeadlineLabel, 233, 72, 99, 22, 14, Muted, true);
                LabelText(g, Session.Clock(left), 18, 90, 224, 57, 43, White, face: Latin);
                LabelText(g, session.Deadline(hours).ToString("HH:mm"), 242, 103, 90, 40, 25, accent, true, Latin);
                var elapsed = now - session.Started;
                double total = (session.Deadline(hours) - session.Started).TotalSeconds;
                float fraction = total <= 0 ? 1 : (float)Math.Max(0, Math.Min(1, elapsed.TotalSeconds / total));
                using (var track = new SolidBrush(Line))
                using (var fill = new SolidBrush(accent))
                {
                    g.FillRectangle(track, Px(20), Px(154), Px(312), Px(4));
                    g.FillRectangle(fill, Px(20), Px(154), fraction * Px(312), Px(4));
                }
                LabelText(g, "連線時長", 20, 171, 100, 26, 14, Muted);
                LabelText(g, Session.Clock(elapsed), 132, 171, 200, 26, 16, White, true, Latin);
                LabelText(g, "校網路由", 20, 201, 100, 26, 14, Muted);
                Color routeColor = session.RouteError ? Artwork.Red :
                    session.Routing == RouteState.Pending ? Artwork.Amber :
                    session.Routing == RouteState.Checking ? Muted : Artwork.Mint;
                LabelText(g, session.Route, 132, 201, 200, 26, 14, routeColor, true);
            }
            else
            {
                LabelText(g, session.Detail, 20, 88, 312, 36, 21, accent, style: FontStyle.Bold);
                LabelText(g, session.State == State.Failed ? "請先確認帳密，避免重複登入。" : "開啟面板不會送出登入請求。", 20, 137, 312, 26, 15, Muted);
                LabelText(g, TrayText.LockoutWarning, 20, 173, 312, 24, 14, Artwork.Amber);
                LabelText(g, TrayText.LockoutRetry, 20, 197, 312, 24, 14, Muted);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) brand.Dispose();
            base.Dispose(disposing);
        }
    }
}
