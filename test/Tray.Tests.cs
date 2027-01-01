using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static partial class TrayTests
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

        private static void RouteTests()
        {
            const string network = "140.124.0.0/16";
            const string local = "192.0.2.9";
            var samples = CampusRoutes.Samples(network).ToArray();
            Check(samples.Length == 2 && samples[0].Value == "140.124.0.1" &&
                samples[1].Value == "140.124.128.1", "both campus halves");
            Check(CampusRoutes.Samples("10.0.0.0/10").Last().Key == "10.32.0.0/11", "non-octet prefix");
            Check(CampusRoutes.Samples("192.0.2.0/30").Last().Value == "192.0.2.2", "small subnet");
            Check(!CampusRoutes.Samples("0.0.0.0/0").Any() && !CampusRoutes.Samples("192.0.2.9/32").Any(),
                "ignore default and host routes");
            var session = new Session { RouteIndex = 21, Networks = new[] { network } };
            var parents = new[] { new CampusRoutes.Path { Index = 21, InterfaceAlias = "區域連線", Source = local, Prefix = network } };
            var first = new CampusRoutes.Path { Index = 21, Source = local, Prefix = network, NextHop = local };
            var second = new CampusRoutes.Path { Index = 21, Source = local, Prefix = network, NextHop = local };
            Func<string, CampusRoutes.Path> find = sample => sample == samples[0].Value ? first : second;
            Func<RouteState> assess = () => CampusRoutes.Assess(session, parents, find);
            session.Routing = assess();
            Check(session.Route == "正常", "both paths use the assigned address");
            Check(session.RouteAlias == "區域連線", "matched VPN route supplies the interface name");
            parents[0].InterfaceAlias = null;
            Check(assess() == RouteState.Normal && session.RouteAlias == null && session.RouteIndex == 21,
                "missing name keeps the interface index and route status");
            parents[0].InterfaceAlias = "VPN 介面";
            var checkedAddresses = new System.Collections.Generic.List<string>();
            CampusRoutes.Assess(session, parents, address => {
                checkedAddresses.Add(address);
                return find(address);
            });
            Check(checkedAddresses.SequenceEqual(samples.Select(sample => sample.Value)),
                "check only addresses derived from the VPN network");
            second.NextHop = "192.0.2.8";
            session.Routing = assess();
            Check(session.Route == "待確認" && !session.RouteError, "old next hop on the right interface");
            second.NextHop = local;
            first.Source = "192.0.2.8";
            Check(assess() == RouteState.Pending, "old source address");
            first.Source = local;
            first.Index = 22;
            first.InterfaceAlias = "Wi-Fi";
            Check(assess() == RouteState.Pending, "different adapter");
            first.Prefix = "0.0.0.0/0";
            Check(assess() == RouteState.Error, "fallback to ordinary gateway");
            Check(session.RouteAlias == "VPN 介面", "fallback never substitutes another adapter name");
            first.Prefix = network;
            first.Index = 21;
            Check(CampusRoutes.Assess(session, parents, sample => null) == RouteState.Pending, "no selection");
            session.RouteIndex = 22;
            Check(assess() == RouteState.Pending, "wrong parent interface");
            Check(session.RouteAlias == null, "unmatched route cannot retain an old name");
            session.RouteIndex = 21;
            session.Networks = new[] { network, "10.0.0.0/8" };
            Check(assess() == RouteState.Pending, "missing second parent");
            session.Networks = new[] { network };
            session.Repairs = new[] { samples[0].Key };
            Check(assess() == RouteState.Error, "lost repair");
            first.Prefix = samples[0].Key;
            first.NextHop = "0.0.0.0";
            session.Routing = assess();
            Check(session.Route == "已修復", "verified direct child and healthy second half");
            second.Prefix = samples[1].Key;
            second.NextHop = "0.0.0.0";
            var defaults = new Session { RouteIndex = 21, Networks = new[] { network } };
            defaults.Routing = CampusRoutes.Assess(defaults, parents, find);
            Check(defaults.Route == "正常", "both default campus routes selected without a repair");
            second.Prefix = network;
            second.NextHop = "192.0.2.8";
            Check(assess() == RouteState.Pending, "partial repair cannot mask stale path");
            second.NextHop = local;
            var other = new CampusRoutes.Path { Index = 30, Source = "192.0.2.7", Prefix = network };
            Check(CampusRoutes.Assess(new Session(), new[] { parents[0], other }, find) == RouteState.Pending,
                "legacy log with ambiguous tunnel");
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
            var recorded = at.ToUniversalTime();
            Check(!VpnServiceClient.IsMonitor("acpowernotification.exe", recorded, recorded), "unrelated PID owner");
            Check(!VpnServiceClient.IsMonitor("pwsh.exe", recorded.AddSeconds(1), recorded), "reused PowerShell PID");
            Check(VpnServiceClient.IsMonitor("powershell.exe", recorded.AddSeconds(-1), recorded), "original monitor PID");
            var online = Session.Read(new[] { start, attempt, up, routes }, 11, 22, at);
            Check(online.Online && !online.CanStart, "live session");
            Check(online.Repairs.Length == 2 && !online.RouteError, "temporary routes");
            const string scope = "[2026-04-01 10:00:03] VPN route scope: 21 140.124.0.0/16";
            const string unchanged = "[2026-04-01 10:00:04] No eligible split route requires repair.";
            var scoped = Session.Read(new[] { start, up, scope, unchanged }, 11, 22, at);
            Check(scoped.RouteIndex == 21 && scoped.Networks.Single() == "140.124.0.0/16", "current scope");
            Check(scoped.Route == "待確認", "no repair log alone never proves route health");
            var next = Session.Read(new[] { start, up, scope, routes, attempt, up }, 11, 23, at);
            Check(next.Route == "檢查中" && next.RouteIndex == 0 && next.Networks.Length == 0 &&
                next.Repairs.Length == 0, "new session clears route evidence");
            var routeFailure = Session.Read(new[] { start, up, "[2026-04-01 10:00:05] Route check failed." }, 11, 22, at);
            Check(routeFailure.Route == "異常" && routeFailure.RouteError, "route failure");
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
            const string runtime = "[2026-04-01 10:00:03] Tray runtime check failed. Login cancelled. No retry.";
            Check(Session.Read(new[] { runtime }, 0, 0, at).State == State.Failed, "runtime failure is visible");
            const string credentials = "[2026-04-01 10:00:03] No valid saved credential. Stopping.";
            Check(Session.Read(new[] { credentials }, 0, 0, at).Detail.Contains("重新設定"), "credential setup hint");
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
            online.Routing = RouteState.Error;
            Check(TrayText.Tooltip(online, at, 4).Contains("路由異常"), "preserve route warning");
            online.Routing = RouteState.Repaired;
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
                if (args.Length > 0 && args[0] == AdminPipe.Mode) return FakeController(args);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var session = Offline();
                RouteTests();
                TransportTests(args[0]);
                UpdateTests();
                StartupTests();
                foreach (int dpi in new[] { 96, 120, 144, 168, 192 }) MenuTests(dpi);
                RemovalTests();
                Console.WriteLine("Removal checks passed.");
                AdminTests(args[0]);
                var now = session.Started.AddMinutes(61);
                if (args[1] != "live")
                {
                    session = SampleChannel();
                    now = session.Started.AddHours(2).AddMinutes(42).AddSeconds(10);
                }
                Console.WriteLine("Offline checks passed: " + passed);
                if (args[1] == "live")
                {
                    session = new VpnServiceClient(args[0]).Snapshot();
                    now = DateTime.Now;
                    Console.WriteLine("State={0} monitor={1} client={2} route={3} start={4:T} deadline={5:T} estimate={6} left={7}",
                        session.State, session.MonitorId, session.ClientId, session.Route, session.Started, session.Deadline(4),
                        !session.Expires.HasValue, Session.Clock(session.Remaining(now, 4)));
                    Check(session.Online && !session.RouteError, "current tunnel or route unavailable");
                    var parents = CampusRoutes.ActiveParents();
                    if (session.RouteIndex > 0 && session.Routing == RouteState.Normal)
                    {
                        Check(parents.Any(p => p.Index == session.RouteIndex && p.InterfaceAlias == session.RouteAlias),
                            "live interface name matches the VPN route");
                        Console.WriteLine("VPN interface: {0} ({1})", session.RouteAlias, session.RouteIndex);
                    }
                    int samples = 0;
                    using (var routes = new ManagementClass(@"root\StandardCimv2:MSFT_NetRoute"))
                    {
                        var status = CampusRoutes.Assess(session, parents, sample =>
                        {
                            var chosen = CampusRoutes.Find(routes, sample);
                            Check(chosen != null && !String.IsNullOrEmpty(chosen.Source), "missing CIM selection");
                            Console.WriteLine("Sample={0} interface={1} prefix={2} sourceMatchesParent={3} hop={4}",
                                sample, chosen.Index, chosen.Prefix,
                                parents.Any(p => p.Index == chosen.Index && p.Source == chosen.Source),
                                chosen.NextHop == "0.0.0.0" ? "on-link" : chosen.NextHop == chosen.Source ? "self" : "other");
                            samples++;
                            return chosen;
                        });
                        Check(samples >= 2 && status == session.Routing, "live route checks agree");
                    }
                }
                using (var view = new Dashboard(c => { throw new Exception("Unexpected command"); }, p => {},
                    "vpn.ntut.edu.tw", m => {}))
                {
                    view.RefreshSession(session, now, 4, 5, false);
                    view.Opacity = 0;
                    view.Location = new Point(-30000, -30000);
                    view.Show();
                    if (args.Length > 2 && args[2].Length > 0) view.Expand(true);
                    using (var bitmap = new Bitmap(view.Width, view.Height))
                    {
                        view.DrawToBitmap(bitmap, view.ClientRectangle);
                        if (args.Length > 2 && args[2].Length > 0)
                        {
                            // DrawToBitmap ignores the window region between the two panes.
                            using (var g = Graphics.FromImage(bitmap))
                            {
                                g.ExcludeClip(view.Region);
                                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                                g.FillRectangle(Brushes.Transparent, view.ClientRectangle);
                            }
                            bitmap.Save(args[2], ImageFormat.Png);
                        }
                    }
                }
                Console.WriteLine("Dashboard render passed.");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
