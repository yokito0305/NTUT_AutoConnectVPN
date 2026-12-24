using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static partial class TrayTests
    {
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
        }
    }
}
