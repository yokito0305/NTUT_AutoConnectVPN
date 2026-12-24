using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AutoVPN
{
    internal sealed class ConnectionPane : TrayPane
    {
        private const int OfflineFooter = 188, OnlineFooter = 276, FooterHeight = 148;
        private const int TextInset = 20;
        internal const int OfflineTextWidth = LogicalWidth - 2 * TextInset, WarningFontSize = 14;
        private readonly Button primary, arrow, secondary, detail;
        private readonly Panel modes;
        private readonly Bitmap brand;
        private readonly string server;
        private readonly Action<TransportMode> select;
        private Session session = new Session();
        private TransportMode preferred;
        private DateTime now;
        private int hours, reminder;
        private bool expanded, modesOpen;
        private int FooterTop { get { return session.Online ? OnlineFooter : OfflineFooter; } }

        internal ConnectionPane(float scale, Action<Command> execute, Action<Point> menu,
            Action<TransportMode> select, Action toggleDetails, string server) : base(scale, OfflineFooter + FooterHeight)
        {
            this.server = server;
            this.select = select;
            AccessibleName = "VPN 連線面板";
            using (var shield = Artwork.Make(Artwork.Mint, null)) brand = shield.ToBitmap();
            const int actionY = OfflineFooter + 46;
            primary = AddButton("connect", "連線", Box(20, actionY, 126, 41), () => {
                CloseModes();
                execute(session.Online ? Command.Reconnect : Command.Connect);
            });
            arrow = AddButton("modes", "", Box(146, actionY, 42, 41), () => {
                if (!CloseModes()) OpenModes();
            });
            Round(primary, 8, flatRight: true);
            Round(arrow, 8, flatLeft: true);
            primary.ForeColor = arrow.ForeColor = Surface;
            arrow.AccessibleName = "選擇連線模式";
            arrow.AccessibleDescription = "下次連線生效，快速鍵 Alt + 向下鍵";
            arrow.BackColor = Artwork.Mint;
            arrow.Paint += DrawArrow;
            secondary = AddButton("secondary", "中斷連線", Box(198, actionY, 138, 41), () => {
                CloseModes();
                execute(session.Online ? Command.Disconnect : Command.Log);
            });
            detail = Link("details", "上次連線資訊  ›", Box(20, actionY + 51, 316, 34), toggleDetails);
            var more = Link("more", "•••", Box(307, 11, 34, 34), () => {
                CloseModes();
                menu(PointToScreen(new Point(Px(222), Px(46))));
            });
            more.ForeColor = Muted;
            more.AccessibleName = "更多操作與設定";

            modes = new Panel { Name = "modeMenu", Bounds = Box(20, actionY - 162, 316, 155), BackColor = Surface,
                Visible = false, AccessibleName = "連線模式" };
            Round(modes, 11);
            modes.Paint += delegate(object sender, PaintEventArgs e) {
                Frame(e.Graphics, modes, 11);
                LabelText(e.Graphics, "連線模式 · 下次連線生效", 17, 4, 280, 30, 12, Muted);
            };
            AddOption(TransportMode.EspPreferred, 33, "使用 UDP，失敗時切換至 HTTPS");
            AddOption(TransportMode.HttpsOnly, 91, "全程使用 TCP，不會切回 ESP");
            Controls.Add(modes);
            modes.BringToFront();
            foreach (var control in new Control[] { primary, arrow, secondary, detail, modes })
                control.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            MouseDown += delegate { CloseModes(); };
            modes.Leave += delegate {
                // A click on the arrow must toggle the existing menu rather than reopen it.
                if (modes.Visible && !arrow.ClientRectangle.Contains(arrow.PointToClient(Cursor.Position)))
                    CloseModes(false);
            };
        }

        private void DrawArrow(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int offset = modes.Visible ? -3 : 3;
            using (var pen = new Pen(Color.FromArgb(90, Surface)))
                g.DrawLine(pen, 0, Px(10), 0, Px(31));
            using (var pen = new Pen(Surface, Px(2)))
                g.DrawLines(pen, new[] { new Point(Px(15), Px(21 - offset)), new Point(Px(21), Px(21 + offset)),
                    new Point(Px(27), Px(21 - offset)) });
        }

        private void AddOption(TransportMode mode, int y, string description)
        {
            var button = AddButton(mode.ToString(), "", Box(8, y, 300, 57), () => {
                CloseModes();
                select(mode);
            }, modes);
            button.AccessibleName = mode.Option();
            button.Tag = description;
            button.AccessibleRole = AccessibleRole.RadioButton;
            button.FlatAppearance.MouseOverBackColor = Soft;
            button.Paint += delegate(object sender, PaintEventArgs e) {
                var g = e.Graphics;
                bool chosen = preferred == mode;
                var ink = chosen ? Artwork.Mint : White;
                LabelText(g, mode.Label(), 10, 5, 250, 23, 14, ink, style: FontStyle.Bold);
                if (mode == TransportMode.HttpsOnly)
                    LabelText(g, "（連線不穩時建議使用）", 81, 6, 183, 22, 12, ink);
                LabelText(g, description, 10, 28, 256, 22, 12, Muted);
                if (chosen)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var pen = new Pen(ink, Px(2)))
                        g.DrawLines(pen, new[] { new Point(Px(273), Px(29)), new Point(Px(278), Px(34)), new Point(Px(287), Px(23)) });
                }
            };
        }

        internal void OpenModes()
        {
            if (!arrow.Enabled) return;
            modesOpen = true;
            modes.Show();
            modes.Controls[preferred.ToString()].Focus();
            arrow.Invalidate();
            Invalidate();
        }

        internal bool CloseModes(bool focus = true)
        {
            if (!modesOpen) return false;
            modesOpen = false;
            modes.Hide();
            arrow.Invalidate();
            Invalidate();
            if (focus) arrow.Focus();
            return true;
        }

        internal void FocusDetails() { detail.Focus(); }
        internal void ShowingDetails(bool open)
        {
            expanded = open;
            detail.Text = open ? "收合連線資訊  ‹" : session.Online ? "詳細連線資訊  ›" : "上次連線資訊  ›";
        }

        internal void RefreshSession(Session current, DateTime time, int fallback, int threshold, bool busy,
            TransportMode mode)
        {
            session = current;
            Height = Px(FooterTop + FooterHeight);
            now = time;
            hours = fallback;
            reminder = threshold;
            preferred = mode;
            primary.Enabled = !busy && (session.Online || session.CanStart);
            primary.Text = busy ? "處理中…" : session.Online ? "重新連線" : "連線";
            primary.AccessibleDescription = preferred.Label();
            primary.BackColor = primary.Enabled ? Artwork.Mint : Artwork.Dim;
            arrow.Enabled = !busy;
            arrow.BackColor = busy ? Artwork.Dim : Artwork.Mint;
            if (busy) CloseModes(false);
            secondary.Text = session.Online ? "中斷連線" : "查看日誌";
            secondary.Enabled = !busy;
            foreach (Button choice in modes.Controls)
            {
                bool chosen = choice.Name == preferred.ToString();
                choice.BackColor = chosen ? Color.FromArgb(25, 55, 55) : Surface;
                choice.AccessibleDescription = (chosen ? "已選取，" : "未選取，") + choice.Tag;
            }
            ShowingDetails(expanded);
            Invalidate();
        }

        private void DrawOffline(Graphics g, Color accent)
        {
            bool ready = session.State == State.Offline;
            LabelText(g, ready ? "準備連線" : session.Detail, TextInset, 67, OfflineTextWidth, 31,
                ready ? 21 : 15, ready ? White : accent, style: FontStyle.Bold);
            LabelText(g, server, TextInset, 98, OfflineTextWidth, 24, 15, Muted, face: Latin);
            LabelText(g, TrayText.LockoutWarning, TextInset, 132, OfflineTextWidth, 22, WarningFontSize, Artwork.Amber);
            LabelText(g, TrayText.LockoutRetry, TextInset, 155, OfflineTextWidth, 22, WarningFontSize, Muted);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            var left = session.Remaining(now, hours);
            var accent = Artwork.Accent(session, left, reminder);
            g.DrawImage(brand, Box(19, 16, 24, 24));
            LabelText(g, "NTUT AutoVPN", 51, 12, 147, 32, 16, White, face: Latin);
            bool warning = session.Online && session.RouteError;
            string status = warning ? "路由異常" : session.Online ? "已連線" :
                session.State == State.Failed ? "連線失敗" : session.State == State.Starting ? "連線中" :
                session.State == State.Unknown ? "待確認" : "未連線";
            Dot(g, status.Length == 4 ? 227 : 240, 24, accent);
            LabelText(g, status, 240, 12, 59, 32, 13, accent, true, style: FontStyle.Bold);
            if (session.Online)
            {
                LabelText(g, TrayText.RemainingLabel(session), 20, 68, 180, 22, 13, Muted);
                LabelText(g, session.DeadlineLabel, 232, 68, 104, 22, 13, Muted, true);
                LabelText(g, Session.Clock(left), 17, 88, 219, 53, 40, White, face: Latin);
                LabelText(g, session.Deadline(hours).ToString("HH:mm"), 236, 98, 100, 40, 23, accent, true, Latin);
                double total = (session.Deadline(hours) - session.Started).TotalSeconds;
                double fraction = total <= 0 ? 1 : Math.Max(0, Math.Min(1, 1 - left.TotalSeconds / total));
                var bar = Box(20, 150, 316, 4);
                using (var track = new SolidBrush(Line)) g.FillRectangle(track, bar);
                using (var fill = new SolidBrush(accent)) g.FillRectangle(fill, bar.X, bar.Y, (int)(bar.Width * fraction), bar.Height);
                if (modesOpen) return;
                LabelText(g, "連線時長", 20, 169, 95, 26, 14, Muted);
                LabelText(g, Session.Clock(now - session.Started), 125, 169, 211, 26, 15, White, true, Latin);
                LabelText(g, "目前傳輸", 20, 202, 95, 26, 14, Muted);
                if (session.Tunnel.Fallback) LabelText(g, "↳ 自動切換", 122, 202, 108, 26, 12, Artwork.Amber, true);
                LabelText(g, session.Tunnel.DataChannel, 232, 202, 104, 26, 14, White, true, Latin);
                LabelText(g, "校網路由", 20, 235, 100, 26, 14, Muted);
                var color = session.RouteError ? Artwork.Red : session.Routing == RouteState.Pending ? Artwork.Amber :
                    session.Routing == RouteState.Checking ? Muted : Artwork.Mint;
                LabelText(g, session.Route, 130, 235, 206, 26, 14, color, true);
            }
            else
            {
                if (modesOpen) return;
                DrawOffline(g, accent);
            }
            Divider(g, FooterTop);
            LabelText(g, session.Online ? "下次連線模式" : "啟動模式", 20, FooterTop + 8, 135, 30, 13, Muted);
            LabelText(g, preferred.Label(), 155, FooterTop + 8, 181, 30, 14, White, true, style: FontStyle.Bold);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) brand.Dispose();
            base.Dispose(disposing);
        }
    }
}
