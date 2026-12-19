using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutoVPN
{
    // Use the dashboard's single DPI conversion for both fonts and spacing.
    // The footer owns its own row, outside both scrollable regions.
    internal class RemovalWindow : Form
    {
        protected static readonly Color Surface = Color.FromArgb(30, 43, 61);
        protected static readonly Color Muted = Color.FromArgb(179, 196, 216);
        protected static readonly Color Divider = Color.FromArgb(54, 71, 93);
        protected readonly Font Small, Strong, Heading, PathFont;
        private readonly Font regular;
        protected readonly Panel Body;
        protected readonly TableLayoutPanel Footer;
        private readonly float scale;
        private readonly Icon shield;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Older Windows releases ignore the unsupported title-bar attribute.
            const int UseImmersiveDarkMode = 20;
            int enabled = 1;
            DwmSetWindowAttribute(Handle, UseImmersiveDarkMode, ref enabled, sizeof(int));
        }

        protected int Px(int value) { return (int)Math.Round(value * scale); }

        protected RemovalWindow(string title, Size size, float dpi = 0, Size workArea = default(Size))
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;
            if (dpi <= 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX;
            scale = dpi / 96f;
            if (workArea.IsEmpty) workArea = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            Text = "NTUT AutoVPN  ·  " + title;
            Icon = shield = Artwork.Make(Artwork.Mint, null);
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = MaximizeBox = false;
            BackColor = Color.FromArgb(21, 30, 44);
            ForeColor = Color.FromArgb(241, 246, 252);
            Font = regular = new Font("Microsoft JhengHei UI", Px(14), FontStyle.Regular, GraphicsUnit.Pixel);
            Small = new Font(Font.FontFamily, Px(13), FontStyle.Regular, GraphicsUnit.Pixel);
            PathFont = new Font("Segoe UI", Px(13), FontStyle.Regular, GraphicsUnit.Pixel);
            Strong = new Font(Font.FontFamily, Px(14), FontStyle.Bold, GraphicsUnit.Pixel);
            Heading = new Font(Font.FontFamily, Px(21), FontStyle.Bold, GraphicsUnit.Pixel);
            ClientSize = new Size(Px(size.Width), Px(size.Height));
            Size = new Size(Math.Min(Width, workArea.Width), Math.Min(Height, workArea.Height));
            MinimumSize = new Size(Math.Min(Width, Px(528)), Math.Min(Height, Px(464)));

            var frame = Grid(100);
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(74)));
            Body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, AutoScroll = true };
            frame.Controls.Add(Body, 0, 0);
            Footer = Grid(100);
            Footer.Padding = new Padding(Px(24), Px(16), Px(24), Px(18));
            Footer.Paint += delegate(object sender, PaintEventArgs e) {
                using (var pen = new Pen(Divider)) e.Graphics.DrawLine(pen, 0, 0, Footer.Width, 0);
            };
            frame.Controls.Add(Footer, 0, 1);
            Controls.Add(frame);
            ResumeLayout(true);
        }

        protected static TableLayoutPanel Grid(params int[] widths)
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = widths.Length };
            foreach (var width in widths) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
            return grid;
        }

        protected Label Caption(string text, Color color, Font face = null)
        {
            return new Label { AutoSize = true, Dock = DockStyle.Fill, Text = text, ForeColor = color,
                Font = face ?? Font, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty };
        }

        protected Button ActionButton(string text, DialogResult result, int width)
        {
            int column = Footer.ColumnCount++;
            Footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(width + 10)));
            var button = new Button { Text = text, DialogResult = result, Dock = DockStyle.Fill, Font = Strong,
                FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(44, 60, 81), Cursor = Cursors.Hand,
                Margin = new Padding(Px(10), 0, 0, 0), UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderSize = 0;
            Footer.Controls.Add(button, column, 0);
            return button;
        }

        private void ShowReport(string report, bool success)
        {
            Body.Padding = new Padding(Px(24), Px(20), Px(24), Px(14));
            Body.Controls.Add(new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true,
                ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = BackColor,
                ForeColor = ForeColor, Text = report.Replace("\r\n", "\n").Replace("\n", "\r\n") });
            var ok = ActionButton("關閉", DialogResult.OK, 110);
            ok.BackColor = success ? Artwork.Mint : Artwork.Amber;
            ok.ForeColor = BackColor;
            AcceptButton = CancelButton = ok;
            ActiveControl = ok;
            ShowDialog();
        }

        internal static void ShowResult(string summary, bool success)
        {
            using (var window = new RemovalWindow(success ? "移除結果" : "移除未完成", new Size(510, 414)))
                window.ShowReport(summary, success);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && regular != null)
            {
                regular.Dispose();
                PathFont.Dispose();
                Small.Dispose();
                Strong.Dispose();
                Heading.Dispose();
                shield.Dispose();
            }
        }
    }

    internal sealed class RemovalDialog : RemovalWindow
    {
        private readonly RemovalPlan plan;
        private readonly RadioButton data, full;
        private readonly CheckBox keep;
        private readonly Button apply;
        private readonly Label files, preserved, note;
        private readonly Panel preview;
        internal bool Full { get { return full.Checked; } }
        internal bool KeepLog { get { return keep.Checked; } }

        internal RemovalDialog(RemovalPlan plan, float dpi = 0, Size workArea = default(Size))
            : base("移除", new Size(580, 578), dpi, workArea)
        {
            this.plan = plan;
            var layout = Grid(100);
            layout.Padding = new Padding(Px(24), Px(18), Px(24), Px(18));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(32)));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(76)));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var header = Grid(66, 34);
            header.Controls.Add(Caption("移除 AutoVPN", ForeColor, Heading), 0, 0);
            bool connected = plan.Session.Online;
            var status = Caption(plan.Busy ? "●  狀態待確認" : connected ? "●  VPN 已連線" : "●  VPN 未連線",
                plan.Busy ? Artwork.Amber : connected ? Artwork.Mint : Muted, Strong);
            status.TextAlign = ContentAlignment.MiddleRight;
            header.Controls.Add(status, 1, 0);
            layout.Controls.Add(header, 0, 0);
            var path = Caption(plan.Root, Muted, PathFont);
            path.Name = "Location";
            path.Margin = new Padding(0, Px(4), 0, Px(15));
            layout.Controls.Add(path, 0, 1);

            var warning = Caption(Notice(), plan.NeedsAdmin || plan.Busy ? Color.FromArgb(255, 219, 166) : Muted);
            warning.BackColor = plan.NeedsAdmin || plan.Busy ? Color.FromArgb(56, 47, 42) : Surface;
            warning.Padding = new Padding(Px(14), Px(11), Px(14), Px(11));
            warning.Margin = new Padding(0, 0, 0, Px(16));
            layout.Controls.Add(warning, 0, 2);

            var modes = Grid(50, 50);
            data = Choice("僅清除個人資料", "保留 AutoVPN 與連線工具");
            full = Choice("完整移除", "一併移除內附的 OpenConnect");
            data.Margin = new Padding(0, 0, Px(6), 0);
            full.Margin = new Padding(Px(6), 0, 0, 0);
            full.Enabled = plan.FullAllowed;
            modes.Controls.Add(data, 0, 0);
            modes.Controls.Add(full, 1, 0);
            layout.Controls.Add(modes, 0, 3);

            var options = Grid(35, 65);
            options.AutoSize = true;
            options.Margin = new Padding(0, Px(13), 0, Px(14));
            keep = new CheckBox { AutoSize = true, Text = "保留連線日誌", Enabled = plan.HasLog,
                Anchor = AnchorStyles.Left, Margin = Padding.Empty, Cursor = Cursors.Hand };
            options.Controls.Add(keep, 0, 0);
            var reason = Caption(plan.LimitedReason ?? "", Muted, Small);
            reason.TextAlign = ContentAlignment.MiddleRight;
            options.Controls.Add(reason, 1, 0);
            layout.Controls.Add(options, 0, 4);

            preview = new Panel { Name = "Preview", Dock = DockStyle.Fill, AutoScroll = true, BackColor = Surface,
                Margin = Padding.Empty, Padding = new Padding(Px(15), Px(4), Px(15), Px(6)) };
            var groups = Grid(100);
            groups.Dock = DockStyle.Top;
            groups.AutoSize = true;
            groups.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            groups.ColumnCount = 2;
            groups.ColumnStyles.Insert(0, new ColumnStyle(SizeType.Absolute, Px(88)));
            files = Group(groups, 0, "將移除", Color.FromArgb(255, 172, 159));
            preserved = Group(groups, 1, "將保留", Artwork.Mint);
            var pending = Group(groups, 2, "需要處理", Artwork.Amber);
            pending.Text = plan.Busy ? "請先確認目前的 VPN 狀態。" : plan.NeedsAdmin ?
                String.Join("\r\n", new[] { "先核對並清理本次 VPN 路由，若無法確認就停止移除。" }.Concat(plan.RouteFiles)) : "無";
            preview.Controls.Add(groups);
            layout.Controls.Add(preview, 0, 5);
            // A short desktop can scroll the body without moving the action buttons.
            Body.AutoScrollMinSize = new Size(Px(516), Px(422));
            Body.Controls.Add(layout);

            note = Caption("", Muted, Small);
            Footer.Controls.Add(note, 0, 0);
            var cancel = ActionButton("取消", DialogResult.Cancel, 90);
            apply = ActionButton("", DialogResult.OK, 184);
            apply.Paint += delegate(object sender, PaintEventArgs e) {
                if (apply.Enabled) return;
                e.Graphics.Clear(apply.BackColor);
                TextRenderer.DrawText(e.Graphics, apply.Text, Strong, apply.ClientRectangle, Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            };
            AcceptButton = CancelButton = cancel;
            ActiveControl = cancel;
            data.CheckedChanged += delegate { RefreshList(); };
            full.CheckedChanged += delegate { RefreshList(); };
            keep.CheckedChanged += delegate { RefreshList(); };
            RefreshList();
        }

        private string Notice()
        {
            if (plan.Busy) return "連線正在變更或無法辨識 VPN 程序，請稍後重新開啟。";
            if (plan.Session.Online)
                return "繼續會中斷 VPN、SSH 和遠端桌面，請先儲存工作。\r\n停止連線與清理路由需要管理員確認。";
            if (plan.NeedsAdmin) return "上次的 VPN 路由尚待清理，需要管理員確認。";
            return "移除不會登入 VPN，也不需要管理員權限。";
        }

        private Label Group(TableLayoutPanel groups, int row, string title, Color color)
        {
            groups.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var key = Caption(title, color, Strong);
            var value = Caption("", ForeColor, Small);
            key.TextAlign = value.TextAlign = ContentAlignment.TopLeft;
            key.Margin = value.Margin = new Padding(0, Px(9), 0, Px(5));
            groups.Controls.Add(key, 0, row);
            groups.Controls.Add(value, 1, row);
            return value;
        }

        private RadioButton Choice(string title, string description)
        {
            var option = new RadioButton { Text = title, AccessibleDescription = description,
                Dock = DockStyle.Fill, Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand, UseVisualStyleBackColor = false, Font = Strong };
            option.FlatAppearance.BorderSize = 0;
            option.Paint += delegate(object sender, PaintEventArgs e) {
                var g = e.Graphics;
                bool active = option.Checked;
                Color color = active ? Artwork.Mint : option.Enabled ? Muted : Artwork.Dim;
                g.Clear(active ? Color.FromArgb(25, 59, 62) : Surface);
                using (var pen = new Pen(active || option.Focused ? Artwork.Mint : Divider, Px(1)))
                    g.DrawRectangle(pen, 0, 0, option.Width - 1, option.Height - 1);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var circle = new Rectangle(Px(14), (option.Height - Px(16)) / 2, Px(16), Px(16));
                using (var pen = new Pen(color, Px(2))) g.DrawEllipse(pen, circle);
                circle.Inflate(-Px(4), -Px(4));
                if (active) using (var brush = new SolidBrush(color)) g.FillEllipse(brush, circle);
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                var line = new Rectangle(Px(42), Px(13), option.Width - Px(48), Px(24));
                TextRenderer.DrawText(g, title, Strong, line, option.Enabled ? ForeColor : Artwork.Dim, flags);
                line.Y += Px(25);
                TextRenderer.DrawText(g, description, Small, line, option.Enabled ? Muted : Artwork.Dim, flags);
            };
            return option;
        }

        private void RefreshList()
        {
            bool selected = data.Checked || Full;
            bool available = Full || plan.HasData(KeepLog);
            apply.Enabled = selected && !plan.Busy && available;
            apply.Text = (plan.Session.Online ? "中斷 VPN 並" : "") + (data.Checked ? "清除資料" : "移除");
            apply.BackColor = apply.Enabled ? Artwork.Mint : Surface;
            apply.ForeColor = BackColor;
            note.Text = !selected ? "請選擇移除方式" : !available ? "沒有可清除的資料" : "刪除後無法復原";
            note.ForeColor = selected && available ? Artwork.Amber : Muted;

            var targets = plan.Targets(Full, KeepLog).Select(plan.Display).ToList();
            if (Full) targets.Insert(0, "AutoVPN.exe");
            files.Text = !selected ? "選擇上方的移除方式後，這裡會列出檔案。" :
                targets.Count == 0 ? "沒有可清除的個人資料。" : String.Join("\r\n", targets);
            var retained = new[] { "其他副本、共用驅動程式與系統網路設定" }.Concat(plan.Keep).ToList();
            if (data.Checked) retained.Insert(0, "AutoVPN 和隨附的程式檔案");
            if (KeepLog) retained.Insert(0, "連線日誌");
            preserved.Text = String.Join("\r\n", retained);
            preview.AutoScrollPosition = Point.Empty;
        }
    }
}
