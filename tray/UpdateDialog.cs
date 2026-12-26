using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AutoVPN
{
    internal sealed class UpdateDialog : TrayDialog
    {
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly Label status, latest, note;

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        internal void Reveal(Dashboard panel)
        {
            Owner = panel.Visible ? panel : null;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            // A hidden process launch can leave WinForms.Visible true without WS_VISIBLE.
            const int SW_SHOW = 5;
            if (!IsWindowVisible(Handle)) ShowWindow(Handle, SW_SHOW);
            Activate();
        }

        internal UpdateDialog(Func<CancellationToken, Task<Version>> check, float dpi = 0)
            : base("檢查更新", new Size(396, 262), dpi)
        {
            var layout = Grid(100);
            layout.Padding = new Padding(Px(24), Px(14), Px(24), Px(14));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(42)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(76)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            status = Caption("正在檢查更新…", ForeColor, Heading);
            layout.Controls.Add(status, 0, 0);
            var versions = Grid(54, 46);
            versions.BackColor = Surface;
            versions.Padding = new Padding(Px(14), Px(6), Px(14), Px(6));
            versions.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            versions.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            versions.Controls.Add(Caption("目前版本", Muted), 0, 0);
            versions.Controls.Add(Caption("GitHub 最新正式版", Muted), 0, 1);
            var current = Caption(AppVersion.Display, ForeColor, Strong);
            latest = Caption("查詢中…", Artwork.Mint, Strong);
            current.TextAlign = latest.TextAlign = ContentAlignment.MiddleRight;
            versions.Controls.Add(current, 1, 0);
            versions.Controls.Add(latest, 1, 1);
            layout.Controls.Add(versions, 0, 1);
            note = Caption("僅檢查版本，不會自動下載或安裝。", Muted, Small);
            layout.Controls.Add(note, 0, 2);
            Body.Controls.Add(layout);

            var visit = ActionButton("查看發行頁", DialogResult.None, 124);
            visit.Click += delegate {
                try
                {
                    using (Process.Start(new ProcessStartInfo(ReleaseCheck.ReleasePage) { UseShellExecute = true })) { }
                }
                catch (Exception) { note.Text = "無法開啟瀏覽器，請檢查預設瀏覽器設定。"; }
            };
            var close = ActionButton("關閉", DialogResult.Cancel, 86);
            close.BackColor = Artwork.Mint;
            close.ForeColor = BackColor;
            close.Click += delegate { Close(); };
            AcceptButton = CancelButton = close;
            ActiveControl = close;
            Shown += async delegate {
                try
                {
                    var version = await check(lifetime.Token);
                    if (IsDisposed) return;
                    latest.Text = "v" + version;
                    status.Text = AppVersion.Status(version);
                }
                catch (Exception e)
                {
                    if (IsDisposed || lifetime.IsCancellationRequested) return;
                    status.Text = "暫時無法檢查更新";
                    latest.Text = "—";
                    latest.ForeColor = Muted;
                    note.Text = e is RateLimitException ? "GitHub 暫時限制查詢，請稍後再試。" :
                        "請檢查網路連線，或開啟發行頁確認版本。";
                }
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !lifetime.IsCancellationRequested)
            {
                lifetime.Cancel();
                lifetime.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
