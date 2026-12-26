using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static partial class TrayTests
    {
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);

        private static Version ReleaseVersion(string tag, bool draft = false, bool preview = false)
        {
            var json = "{\"tag_name\":\"" + tag + "\",\"draft\":" + (draft ? "true" : "false") +
                ",\"prerelease\":" + (preview ? "true" : "false") + ",\"body\":\"v99.99.99\"}";
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json))) return ReleaseCheck.Parse(stream);
        }

        private static void UpdateTests()
        {
            Check(AppDomain.CurrentDomain.SetupInformation.TargetFrameworkName == ".NETFramework,Version=v4.8",
                "the tray process targets .NET Framework 4.8");
            Check(ServicePointManager.SecurityProtocol == SecurityProtocolType.SystemDefault,
                "release checks use Windows TLS defaults");
            Check(AppVersion.Status(ReleaseVersion("v1.10.0"), "1.9.1") == "發現新版本", "numeric version ordering");
            Check(AppVersion.Status(ReleaseVersion("1.5.0"), "1.5.0-dev") == "發現新版本", "stable replaces preview");
            Check(AppVersion.Status(ReleaseVersion("v1.4.0"), "1.4.0") == "已是最新版本", "equal versions");
            Check(AppVersion.Status(ReleaseVersion("v1.4.0"), "1.5.0-dev") == "暫無可用更新", "no downgrade");
            foreach (var invalid in new Func<Version>[] { () => ReleaseVersion("v1.2.3", true),
                () => ReleaseVersion("v1.2.3", false, true), () => ReleaseVersion("v1.2.3-rc"),
                () => ReleaseVersion("v1.2"), () => ReleaseVersion("https://example.invalid/1.2.3") })
            {
                bool rejected = false;
                try { invalid(); }
                catch (InvalidDataException) { rejected = true; }
                Check(rejected, "invalid or unpublished tag must not be compared");
            }

            var pending = new TaskCompletionSource<Version>();
            var cancel = CancellationToken.None;
            int calls = 0;
            using (var panel = new Dashboard(c => { }, p => { }, "example.invalid", m => { }))
            using (var dialog = new UpdateDialog(t => { calls++; cancel = t; return pending.Task; }))
            {
                Check(calls == 0, "constructing a dialog makes no requests");
                dialog.Opacity = 0;
                panel.Opacity = 0;
                panel.Show();
                panel.Expand(true);
                dialog.Reveal(panel);
                Application.DoEvents();
                Check(calls == 1 && !cancel.IsCancellationRequested, "manual check starts once");
                Check(dialog.Owner == panel && IsWindowVisible(dialog.Handle) && IsWindowVisible(panel.Handle),
                    "checking for updates keeps both windows visible");

                // Reproduce a hidden launch where Visible is true but Windows has hidden the window.
                const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_HIDEWINDOW = 0x80;
                SetWindowPos(dialog.Handle, IntPtr.Zero, 0, 0, 0, 0,
                    SWP_HIDEWINDOW | SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
                Check(dialog.Visible && !IsWindowVisible(dialog.Handle), "hidden native window with a visible form");
                dialog.Reveal(panel);
                Application.DoEvents();
                Check(IsWindowVisible(dialog.Handle) && calls == 1, "repeat click restores the same check");
                dialog.Close();
                Check(cancel.IsCancellationRequested, "closing cancels a request");
                pending.SetCanceled();
                Application.DoEvents();
                Check(panel.Controls.OfType<DetailsPane>().Single().Visible && panel.OwnedForms.Length == 0,
                    "closing the update window preserves the expanded dashboard");
            }
            using (var panel = new Dashboard(c => { }, p => { }, "example.invalid", m => { }))
            using (var dialog = new UpdateDialog(t => { throw new RateLimitException(); }))
            {
                dialog.Opacity = 0;
                dialog.Reveal(panel);
                Application.DoEvents();
                Check(dialog.Owner == null && !panel.Visible && IsWindowVisible(dialog.Handle),
                    "checking from the tray opens only the update window");
                Check(DialogControls(dialog).Any(c => c.Text == "暫時無法檢查更新") &&
                    DialogControls(dialog).Any(c => c.Text.Contains("暫時限制查詢")), "update failure and rate limit");
            }
        }

        private static void MenuTests(int dpi)
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var prefs = new Preferences(root) { Mode = TransportMode.HttpsOnly, Warning = 10 };
            var startup = new StartupShortcut(root, Path.Combine(root, "AutoVPN.exe"));
            var startupItem = new StartupMenuItem(startup, message => { throw new Exception(message); });
            var actions = new List<Command>();
            int saves = 0;
            using (var menu = new TrayMenu(prefs, startupItem, actions.Add, mode => prefs.Mode = mode, () => saves++, dpi))
            {
                Func<string, TrayMenuItem> row = name => (TrayMenuItem)menu.Items[name];
                Check(row("Updates").Value == AppVersion.Display && row("Updates").Text == "檢查更新…", "manual version row");
                var live = SampleChannel();
                var left = TimeSpan.FromMinutes(90);
                menu.Opacity = 0;
                menu.SetAuthority(true);
                menu.RefreshSession(live, left, false, false);
                menu.Show(new Point(-30000, -30000));
                Check(!row("Connect").Available && row("Reconnect").Enabled && row("Disconnect").Available &&
                    row("Repair").Enabled && menu.Release.Available, "online menu actions " + dpi);
                Check(row("Status").Value.Contains("01:30:00") && row("Mode").Value == "僅 HTTPS" &&
                    row("Reminder").Value == "提前 10 分鐘" && row("Duration").Value == "4 小時", "menu summaries " + dpi);
                var bounds = menu.Bounds;
                menu.RefreshSession(live, left.Add(TimeSpan.FromSeconds(-1)), false, false);
                Check(menu.Bounds == bounds && row("Status").Value.Contains("01:29:59"), "no resizing on tick " + dpi);
                Check(menu.Items.Cast<ToolStripItem>().Where(i => i.Available).All(i =>
                    menu.ClientRectangle.Contains(i.Bounds)), "all visible menu items fit " + dpi);
                using (var image = new Bitmap(menu.Width, menu.Height)) menu.DrawToBitmap(image, menu.ClientRectangle);
                foreach (string group in new[] { "Mode", "Reminder", "Duration" })
                {
                    var parent = row(group);
                    parent.DropDown.Opacity = 0;
                    parent.ShowDropDown();
                    var children = parent.DropDownItems.Cast<ToolStripMenuItem>().ToArray();
                    Check(parent.DropDown.Renderer == menu.Renderer &&
                        children.Single(i => i.Checked).Text.StartsWith(parent.Value), "submenu selection " + group);
                    Check(children.All(item => TextRenderer.MeasureText(item.Text, item.Font, Size.Empty,
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width <= item.Width - 54 * dpi / 96),
                        "full submenu label " + group);
                    parent.HideDropDown();
                }
                menu.Hide();
                row("Mode").DropDownItems[0].PerformClick();
                row("Reminder").DropDownItems[0].PerformClick();
                row("Duration").DropDownItems[0].PerformClick();
                row("Numeric").PerformClick();
                Check(actions.Count == 0 && prefs.Mode == TransportMode.EspPreferred && prefs.Warning == 0 &&
                    prefs.Duration == 2 && prefs.Numeric && saves == 3, "preferences do not operate VPN " + dpi);
                row("Reconnect").PerformClick();
                row("Disconnect").PerformClick();
                row("Repair").PerformClick();
                row("Credentials").PerformClick();
                row("Log").PerformClick();
                Check(actions.SequenceEqual(new[] { Command.Reconnect, Command.Disconnect, Command.Repair,
                    Command.Credentials, Command.Log }), "menu dispatch " + dpi);
                menu.RefreshSession(live, left, true, true);
                Check(!menu.Updates.Enabled, "version check disabled during administration");
                Check(!row("Reconnect").Enabled && !row("Mode").Enabled && !menu.Release.Enabled &&
                    !menu.Remove.Enabled && !menu.Exit.Enabled, "busy operation guards " + dpi);
                menu.SetAuthority(false);
                menu.RefreshSession(new Session { Detail = "未連線" }, TimeSpan.Zero, false, false);
                menu.Show(new Point(-30000, -30000));
                Check(row("Status").Value == null && row("Connect").Visible && !row("Reconnect").Available &&
                    !row("Disconnect").Available && !row("Repair").Available && !menu.Release.Available &&
                    row("Numeric").Checked && !startupItem.Checked, "offline menu actions " + dpi);
                row("Connect").PerformClick();
                Check(actions.Last() == Command.Connect && !Directory.Exists(root), "connect callback only " + dpi);
            }
            using (var dialog = new UpdateDialog(t => Task.FromResult(new Version("1.4.0")), dpi))
            {
                dialog.Opacity = 0;
                dialog.Show();
                Application.DoEvents();
                var labels = DialogControls(dialog).OfType<Label>().ToArray();
                Check(labels.Any(c => c.Text == AppVersion.Display) && labels.Any(c => c.Text == "v1.4.0"),
                    "installed and published versions at " + dpi);
                Check(labels.All(c => c.PreferredSize.Width <= c.Width && c.PreferredSize.Height <= c.Height),
                    "update dialog captions fit at " + dpi);
            }
        }
    }
}
