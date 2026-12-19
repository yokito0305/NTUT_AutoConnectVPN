using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static class TrayTests
    {
        private static int passed;
        private static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            ++passed;
        }

        // All shortcut operations, including the actual WinForms click, use a scratch folder.
        private static void StartupTests()
        {
            string root = Path.Combine(Path.GetTempPath(), "AutoVPN 測試 " + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(root, "Startup");
            string path = Path.Combine(folder, StartupShortcut.FileName);
            string exe = Path.Combine(root, "AutoVPN.exe");
            var original = new StartupShortcut(folder, exe);
            var moved = new StartupShortcut(folder, Path.Combine(root, "New version", "AutoVPN.exe"));
            using (var item = new StartupMenuItem(original, message => { throw new Exception(message); }))
            try
            {
                item.RefreshState();
                Check(!item.Checked && item.Enabled && !Directory.Exists(folder), "startup off without side effects");
                item.PerformClick();
                Check(item.Checked && File.Exists(path), "opt in through the menu");
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                try
                {
                    dynamic link = shell.CreateShortcut(path);
                    try
                    {
                        Check((string)link.TargetPath == exe && (string)link.Arguments == "--startup", "tray only, no BAT or VPN command");
                        Check((string)link.WorkingDirectory == root, "portable working directory");
                    }
                    finally { Marshal.FinalReleaseComObject((object)link); }
                }
                finally { Marshal.FinalReleaseComObject((object)shell); }
                Check(moved.Read() == StartupState.OtherCopy, "recognize a different portable copy");
                moved.Toggle(StartupState.OtherCopy);
                Check(moved.Read() == StartupState.On && original.Read() == StartupState.OtherCopy, "explicit relocation");
                bool refused = false;
                try { original.Toggle(StartupState.On); }
                catch (InvalidOperationException) { refused = true; }
                Check(refused && moved.Read() == StartupState.On, "stale checkbox cannot delete a different copy");
                original.Toggle(StartupState.OtherCopy);
                item.RefreshState();
                item.PerformClick();
                Check(!item.Checked && Directory.GetFiles(folder).Length == 0, "opt out removes only the shortcut");
                File.WriteAllText(path, "unrelated file");
                item.RefreshState();
                Check(!item.Enabled && !item.Checked && File.ReadAllText(path) == "unrelated file", "leave an unrelated file intact");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                if (Directory.Exists(folder)) Directory.Delete(folder);
                if (Directory.Exists(root)) Directory.Delete(root);
            }
        }

        private static Session Offline()
        {
            const string start = "[2026-04-01 10:00:00] === VPN monitor started (Service PID: 11) ===";
            const string attempt = "[2026-04-01 10:00:01] Attempting to connect to example ...";
            const string up = "[2026-04-01 10:00:02] VPN tunnel established.";
            const string failed = "[2026-04-01 10:00:03] Authentication failed or additional input required. No retry.";
            const string routes = "[2026-04-01 10:00:04] Verified temporary VPN routes: 140.124.0.0/17, 140.124.128.0/17";
            const string expiry = "[2026-04-01 10:00:01] Session authentication will expire at Wed Apr  1 12:00:00 2026";
            var at = new DateTime(2026, 4, 1, 10, 0, 1, DateTimeKind.Local);
            var online = Session.Read(new[] { start, attempt, up, routes }, 11, 22, at);
            Check(online.Online && !online.CanStart, "live session");
            Check(online.Repairs.Length == 2 && !online.RouteError, "temporary routes");
            Check(VpnServiceClient.ParentPrefix("140.124.128.0", 17) == "140.124.0.0/16", "parent prefix");
            Check(VpnServiceClient.ParentPrefix("10.32.0.0", 11) == "10.0.0.0/10", "non-octet parent");
            Check(Session.Read(new[] { start, attempt }, 11, 22, at).State == State.Starting, "not established");
            Check(!online.Expires.HasValue && online.Deadline(4) == at.AddHours(4).AddSeconds(1), "estimated time");
            var actual = Session.Read(new[] { start, expiry, up }, 11, 22, at);
            Check(actual.Expires.HasValue && actual.Deadline(4).Hour == 12, "server time overrides estimate");
            var old = Session.Read(new[] { start, expiry, up, attempt, up }, 11, 23, at);
            Check(!old.Expires.HasValue, "new session resets expiry");
            var foreign = Session.Read(new[] { start, up }, 12, 22, at);
            Check(!foreign.Online && !foreign.CanStart, "unrelated process");
            var stale = Session.Read(new[] { start, up }, 11, 23, at.AddSeconds(50));
            Check(!stale.Online && !stale.CanStart, "stale tunnel");
            var offline = Session.Read(new[] { start, up }, 0, 0, at);
            Check(offline.CanStart && !offline.Online, "ended session");
            var waiting = Session.Read(new[] { start, attempt }, 11, 0, at);
            Check(waiting.State == State.Starting && !waiting.CanStart, "service busy");
            var error = Session.Read(new[] { start, attempt, up, failed }, 0, 0, at);
            Check(error.State == State.Failed && !error.Online, "late rejection");
            Check(!VpnServiceClient.Allowed(Command.Connect, online), "no duplicate login");
            foreach (var command in new[] { Command.Connect, Command.Reconnect, Command.Disconnect, Command.Repair })
                Check(!VpnServiceClient.Allowed(command, stale), "block uncertain state " + command);
            Check(!VpnServiceClient.Allowed(Command.Reconnect, error), "no reconnect when failed");
            var reminder = new Reminder();
            var end = online.Deadline(4);
            var tooltip = TrayText.Tooltip(online, end.AddMinutes(-175), 4);
            Check(tooltip == "NTUT AutoVPN · 已連線\n預估剩餘　02:55:00\n預估到期　14:00", "compact three-line tooltip");
            Check(tooltip.Length <= 63 && !tooltip.Contains("路由"), "no clipped route confirmation");
            Check(TrayText.Tooltip(actual, at, 4).Contains("驗證到期　12:00"), "reported expiry label");
            Check(TrayText.Tooltip(offline, at, 4) == "NTUT AutoVPN · 未連線", "no stale countdown");
            online.RouteError = true;
            Check(TrayText.Tooltip(online, at, 4).Contains("路由異常"), "preserve route warning");
            online.RouteError = false;
            Check(reminder.Check(online, end.AddMinutes(-6), 4, 5) == null, "early");
            Check(reminder.Check(online, end.AddMinutes(-5), 4, 5) != null, "five minutes");
            Check(reminder.Check(online, end.AddMinutes(-1), 4, 5) == null, "single warning");
            Check(reminder.Check(online, end, 4, 5) != null, "elapsed");
            Check(reminder.Check(online, end.AddSeconds(1), 4, 5) == null, "single elapsed");
            Check(reminder.Check(old, end, 4, 0) == null && reminder.Check(old, end, 4, 5) != null, "new session");
            Check(Session.Clock(online.Remaining(end.AddDays(1), 4)) == "00:00:00", "no negative time");
            Check(reminder.Check(error, end, 4, 5) == null, "no warning offline");
            using (var icon = Artwork.Make(Artwork.Mint, "120")) Check(icon.Width == 64, "numeric icon");
            return online;
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var session = Offline();
                StartupTests();
                var now = session.Started.AddMinutes(61);
                Console.WriteLine("Offline checks passed: " + passed);
                if (args[1] == "live")
                {
                    session = new VpnServiceClient(args[0]).Snapshot();
                    now = DateTime.Now;
                    Console.WriteLine("State={0} monitor={1} client={2} route={3} start={4:T} deadline={5:T} estimate={6} left={7}",
                        session.State, session.MonitorId, session.ClientId, session.Route, session.Started, session.Deadline(4),
                        !session.Expires.HasValue, Session.Clock(session.Remaining(now, 4)));
                    Check(session.Online && !session.RouteError, "current tunnel or route unavailable");
                }
                using (var view = new Dashboard(c => { throw new Exception("Unexpected command"); }, p => {}))
                using (var bitmap = new Bitmap(view.Width, view.Height))
                {
                    view.RefreshSession(session, now, 4, 5, false);
                    view.Opacity = 0;
                    view.Location = new Point(-30000, -30000);
                    view.Show();
                    view.DrawToBitmap(bitmap, view.ClientRectangle);
                    if (args.Length > 2 && args[2].Length > 0) bitmap.Save(args[2], ImageFormat.Png);
                }
                Console.WriteLine("Dashboard render passed.");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
