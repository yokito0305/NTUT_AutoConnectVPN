using System;
using System.Drawing;
using System.Windows.Forms;

namespace AutoVPN
{
    internal sealed class DetailsPane : TrayPane
    {
        internal const int LogicalHeight = 574;
        private const int PageSize = 13;
        private readonly string server;
        private readonly Button close, history, back, previousPage, nextPage;
        private Session session = new Session();
        private DateTime refreshed;
        private int page;
        internal bool History { get; private set; }

        internal DetailsPane(float scale, string server, Action collapse) : base(scale, LogicalHeight)
        {
            this.server = server;
            AccessibleName = "詳細連線資訊";
            close = Link("closeDetails", "", Box(306, 11, 34, 34), collapse);
            close.AccessibleName = "關閉詳細資訊";
            close.Paint += delegate(object sender, PaintEventArgs e) {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var pen = new Pen(White, 1.5f))
                {
                    g.DrawLine(pen, Px(12), Px(12), Px(22), Px(22));
                    g.DrawLine(pen, Px(22), Px(12), Px(12), Px(22));
                }
            };
            history = Link("showHistory", "全部紀錄  ›", Box(247, 381, 94, 32), () => ShowHistory(true));
            back = Link("backToDetails", "‹  返回資訊", Box(15, 63, 93, 33), () => ShowHistory(false));
            previousPage = Link("previousPage", "‹  上一頁", Box(15, 516, 90, 37), () => TurnPage(-1));
            nextPage = Link("nextPage", "下一頁  ›", Box(251, 516, 90, 37), () => TurnPage(1));
            ShowHistory(false);
        }

        private int Pages { get { return Math.Max(1, (session.Tunnel.Events.Count + PageSize - 1) / PageSize); } }
        internal void FocusClose() { close.Focus(); }
        internal void ShowHistory(bool open)
        {
            History = open;
            history.Visible = !open;
            back.Visible = open;
            page = 0;
            TurnPage(0);
            if (Visible) (open ? back : history).Focus();
        }

        private void TurnPage(int delta)
        {
            page = Math.Min(Pages - 1, Math.Max(0, page + delta));
            previousPage.Enabled = page > 0;
            nextPage.Enabled = page + 1 < Pages;
            previousPage.Visible = History && previousPage.Enabled;
            nextPage.Visible = History && nextPage.Enabled;
            Invalidate();
        }

        internal void RefreshSession(Session current, DateTime now)
        {
            if (session.LastAttempt != current.LastAttempt) page = 0;
            if (session != current) refreshed = now;
            session = current;
            TurnPage(0);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (History && e.Delta != 0) TurnPage(e.Delta < 0 ? 1 : -1);
            base.OnMouseWheel(e);
        }

        private void Field(Graphics g, int y, string name, string value, Color? color = null, string suffix = null)
        {
            LabelText(g, name, 20, y, 86, 24, 13, Muted);
            LabelText(g, value, 109, y, 227, 24, 13, color ?? White, true, style: FontStyle.Bold, suffix: suffix);
        }

        private void Section(Graphics g, int y, string title)
        {
            using (var pen = new Pen(Artwork.Mint, Math.Max(1, Px(1))))
            {
                if (title == "VPN 隧道")
                {
                    g.DrawRectangle(pen, Box(21, y + 6, 14, 5));
                    g.DrawRectangle(pen, Box(21, y + 14, 14, 5));
                    for (int row = 0; row < 2; row++)
                        g.DrawLine(pen, Px(23), Px(y + 8 + 8 * row), Px(25), Px(y + 8 + 8 * row));
                }
                else if (title == "最近事件")
                {
                    g.DrawEllipse(pen, Box(21, y + 5, 14, 14));
                    g.DrawLines(pen, new[] { new Point(Px(28), Px(y + 8)), new Point(Px(28), Px(y + 12)),
                        new Point(Px(31), Px(y + 14)) });
                }
                else
                {
                    g.DrawRectangle(pen, Box(21, y + 6, 14, 10));
                    g.DrawLine(pen, Px(28), Px(y + 16), Px(28), Px(y + 19));
                    g.DrawLine(pen, Px(24), Px(y + 19), Px(32), Px(y + 19));
                }
            }
            LabelText(g, title, 44, y, 190, 24, 14, White, style: FontStyle.Bold);
        }

        internal int VisibleEventCount
        {
            get
            {
                int count = session.Tunnel.Events.Count;
                return History ? Math.Min(PageSize, count - page * PageSize) : Math.Min(4, count);
            }
        }

        internal TunnelEvent EventAt(int row)
        {
            // Log order distinguishes events that share the same second.
            var events = session.Tunnel.Events;
            return events[History ? page * PageSize + row : events.Count - 1 - row];
        }

        private void DrawEvents(Graphics g, int startY, int spacing)
        {
            int shown = VisibleEventCount;
            if (shown == 0)
            {
                LabelText(g, "尚無連線紀錄", 20, startY, 300, 25, 13, Muted);
                return;
            }
            int dot = History ? 134 : 91;
            if (shown > 1)
                using (var pen = new Pen(Line))
                    g.DrawLine(pen, Px(dot + 4), Px(startY + 12), Px(dot + 4), Px(startY + 12 + (shown - 1) * spacing));
            for (int i = 0; i < shown; i++)
            {
                var item = EventAt(i);
                int y = startY + i * spacing;
                LabelText(g, item.When.ToString(History ? "MM/dd  HH:mm:ss" : "HH:mm:ss"), 20, y, dot - 24, 24, 12, Muted, face: Latin);
                Dot(g, dot, y + 8, item.Warning ? Artwork.Amber : Artwork.Mint);
                LabelText(g, item.Text, dot + 19, y, 317 - dot, 24, 13, White);
            }
        }

        private void DrawRoute(Graphics g)
        {
            Section(g, 247, "校網路由");
            Field(g, 280, "分流網段", session.Networks.Length > 0 ? String.Join(", ", session.Networks) : null);
            if (session.RouteIndex > 0 && !String.IsNullOrWhiteSpace(session.RouteAlias))
                Field(g, 308, "網路介面", session.RouteAlias, suffix: "（" + session.RouteIndex + "）");
            else
                Field(g, 308, "網路介面", session.RouteIndex > 0 ? "編號 " + session.RouteIndex : null);
            Field(g, 336, "選路狀態", session.Online ? session.Route : null);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            string title = History ? "連線事件紀錄" : session.Online ? "詳細連線資訊" : "上次連線資訊";
            LabelText(g, title, 20, 10, 260, 35, 16, White, style: FontStyle.Bold);
            if (History)
            {
                LabelText(g, session.Online ? "本次連線紀錄" : "上次連線紀錄", 124, 66, 212, 27, 13, Muted, true);
                DrawEvents(g, 105, 31);
                Divider(g, 508);
                var position = Pages == 1 ? "共 " + VisibleEventCount + " 筆" : page + 1 + " / " + Pages;
                LabelText(g, position, 157, 519, 90, 30, 13, Muted);
                return;
            }
            var tunnel = session.Tunnel;
            Section(g, 67, "VPN 隧道");
            Field(g, 99, "伺服器", server);
            Field(g, 127, "閘道 IP", tunnel.Gateway);
            Field(g, 155, "VPN IP", session.Online ? tunnel.Address : null);
            Field(g, 183, "啟動模式", tunnel.StartedWith.HasValue ? tunnel.StartedWith.Value.Label() : null);
            string channel = tunnel.DataChannel;
            if (tunnel.Current == Channel.Https && tunnel.Port > 0) channel += " " + tunnel.Port;
            Field(g, 211, session.Online ? "實際傳輸" : "最後傳輸", channel,
                session.Online && tunnel.Current != Channel.Unknown ? Artwork.Mint : Muted);
            Divider(g, 241);
            DrawRoute(g);
            Divider(g, 371);
            Section(g, 385, "最近事件");
            DrawEvents(g, 419, 28);
            string stamp = session.Online ? "更新於 " + refreshed.ToString("MM/dd HH:mm:ss") :
                session.LastAttempt == default(DateTime) ? "尚無連線資料" : "上次嘗試  " + session.LastAttempt.ToString("MM/dd HH:mm:ss");
            LabelText(g, stamp, 20, 534, 316, 25, 12, Muted);
        }
    }
}
