using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static partial class TrayTests
    {
        private const string Start = "[2026-04-01 10:00:00] === VPN monitor started (Service PID: 11) ===";
        private const string Attempt = "[2026-04-01 10:00:00] Attempting to connect to example ...";
        private const string Established = "[2026-04-01 10:00:00] VPN tunnel established.";
        private const string Event = "[2026-04-01 10:00:01] OpenConnect event: ";

        private static Session SampleChannel()
        {
            var session = Session.Read(new[] {
                Start, Attempt, "[2026-04-01 10:00:00] VPN transport mode: EspPreferred",
                "[2026-04-01 10:00:00] OpenConnect event: Gateway 192.0.2.15:443",
                "[2026-04-01 10:00:00] OpenConnect event: ESP connected", Established,
                "[2026-04-01 10:00:01] Session authentication will expire at Wed Apr  1 14:00:00 2026",
                "[2026-04-01 10:00:04] VPN route scope: 21 140.124.0.0/16",
                "[2026-04-01 11:58:00] OpenConnect event: Rekey due",
                "[2026-04-01 11:58:00] OpenConnect event: ESP connected",
                "[2026-04-01 11:58:26] OpenConnect event: ESP peer timeout",
                "[2026-04-01 11:58:26] OpenConnect event: ESP fallback to HTTPS"
            }, 11, 22, DateTime.MinValue);
            session.Routing = RouteState.Normal;
            session.RouteAlias = "區域連線";
            session.Tunnel.Address = "172.24.232.10";
            return session;
        }

        private static void TransportTests(string root)
        {
            var client = new VpnServiceClient(root);
            foreach (Command action in new[] { Command.Connect, Command.Reconnect })
            {
                var expected = action == Command.Connect ? new Session() : FakeTunnel();
                foreach (TransportMode mode in Enum.GetValues(typeof(TransportMode)))
                {
                    var request = new AdminRequest(1, action, expected, DateTime.UtcNow.Ticks, mode);
                    using (var stream = new MemoryStream())
                    {
                        request.Write(new BinaryWriter(stream));
                        stream.Position = 0;
                        var decoded = AdminRequest.Read(new BinaryReader(stream));
                        Check(decoded.Mode == mode && decoded.Matches(expected), "mode survives the pipe");
                        var controller = new AdminSession(() => expected, (op, selected) => selected == mode,
                            (op, state, selected) => client.PowerShell(op, state, selected).Arguments.EndsWith("-Transport " + mode)
                                ? AdminResult.Submitted : AdminResult.Failed, () => true);
                        Check(controller.Handle(decoded) == AdminResult.Submitted, "confirmed mode bound to launch");
                        stream.Position = 2 * sizeof(long) + 1;
                        stream.WriteByte(252);
                        stream.Position = 0;
                        bool rejected = false;
                        try { AdminRequest.Read(new BinaryReader(stream)); }
                        catch (InvalidDataException) { rejected = true; }
                        Check(rejected, "unrecognized mode rejected");
                    }
                }
            }
            var fallback = SampleChannel();
            var data = fallback.Tunnel;
            Check(data.StartedWith == TransportMode.EspPreferred && data.Current == Channel.Https &&
                data.Fallback && data.Port == 443 && data.Gateway == "192.0.2.15", "ESP fallback changes channel only");
            Check(fallback.RouteIndex == 21 && fallback.Networks.SequenceEqual(new[] { "140.124.0.0/16" }) &&
                fallback.Routing == RouteState.Normal, "transport fallback retains VPN route scope");
            var at = fallback.Started;
            data.Record(at, "OpenConnect event: ESP connected");
            data.Record(at, "OpenConnect event: HTTPS connected");
            Check(data.Current == Channel.Esp && !data.Fallback, "HTTPS control request does not mask ESP");
            data.Record(at, "OpenConnect event: ESP peer timeout");
            Check(data.Current == Channel.Unknown, "timeout clears stale channel");
            var forced = Session.Read(new[] { Start, Attempt, "[2026-04-01 10:00:00] VPN transport mode: HttpsOnly",
                Established, Event + "Rekey due", Event + "HTTPS connected", Event + "Gateway 192.0.2.1:443?cookie",
                Event + "unrecognized private text" }, 11, 22, at);
            Check(forced.Tunnel.Current == Channel.Https && !forced.Tunnel.Fallback &&
                forced.Tunnel.StartedWith == TransportMode.HttpsOnly, "HTTPS only stays distinct after rekey");
            Check(forced.Tunnel.Gateway == null && forced.Tunnel.Events.Count == 3, "unknown values are not shown");
            var reset = Session.Read(new[] { Start, Attempt, Event + "Gateway 192.0.2.15:443",
                Event + "ESP connected", Attempt, Established }, 11, 22, at);
            Check(reset.Tunnel.Current == Channel.Unknown && !reset.Tunnel.StartedWith.HasValue &&
                reset.Tunnel.Gateway == null && reset.Tunnel.Events.Count == 1, "new attempt clears stale detail");
            PreferenceTests();
            foreach (float dpi in new[] { 96f, 120f, 144f, 168f, 192f }) DashboardTests(dpi);
        }

        private static void PreferenceTests()
        {
            var temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            var ini = Path.Combine(temp.FullName, "AutoVPN.ini");
            try
            {
                Check(new Preferences(temp.FullName).Mode == TransportMode.EspPreferred && !File.Exists(ini), "default is passive");
                File.WriteAllLines(ini, new[] { "hours=6", "minutes=10", "numeric=1", "moonlightHost=192.0.2.15" });
                string oldSettings = File.ReadAllText(ini);
                var preferences = new Preferences(temp.FullName);
                Check(preferences.Mode == TransportMode.EspPreferred, "legacy defaults to ESP");
                Check(File.ReadAllText(ini) == oldSettings, "reading a legacy ini does not rewrite it");
                preferences.Mode = TransportMode.HttpsOnly;
                preferences.Save();
                Check(File.ReadAllLines(ini).SequenceEqual(new[] { "hours=6", "minutes=10", "numeric=1", "transport=HttpsOnly" }),
                    "saving retains tray preferences without storing a personal host");
                preferences = new Preferences(temp.FullName);
                Check(preferences.Mode == TransportMode.HttpsOnly &&
                    preferences.Warning == 10 && preferences.Duration == 6 && preferences.Numeric, "persist choice and keep tray preferences");
                preferences.Mode = TransportMode.EspPreferred;
                preferences.Save();
                Check(new Preferences(temp.FullName).Mode == TransportMode.EspPreferred, "can restore ESP");
                File.WriteAllLines(ini, new[] { "transport=HttpsOnly --bad" });
                preferences = new Preferences(temp.FullName);
                Check(preferences.Mode == TransportMode.EspPreferred, "reject invalid preferences");
            }
            finally { File.Delete(ini); temp.Delete(); }
        }

        private static Rectangle ScreenBounds(Control control)
        {
            return control.RectangleToScreen(control.ClientRectangle);
        }

        private static void CheckExpansion(Dashboard view, Rectangle screen, bool fits)
        {
            var main = view.Controls.OfType<ConnectionPane>().Single();
            var details = view.Controls.OfType<DetailsPane>().Single();
            var frame = view.Bounds;
            var before = ScreenBounds(main);
            var button = ScreenBounds(main.Controls["details"]);
            int changes = 0;
            EventHandler changed = delegate { changes++; };
            view.LocationChanged += changed;
            view.SizeChanged += changed;
            main.LocationChanged += changed;
            main.VisibleChanged += changed;
            view.Expand(true);
            Check(main.Visible && details.Visible && ScreenBounds(details).Left > before.Right &&
                screen.Contains(ScreenBounds(details)) == fits, "details always open on the right, including past the edge");
            Check(ScreenBounds(main) == before && ScreenBounds(main.Controls["details"]) == button,
                "expanding leaves summary and button at the same screen coordinates");
            Check(view.Region.IsVisible(details.Left + 30, 30) && !view.Region.IsVisible(main.Right + 1, main.Top + 5),
                "details are exposed with a click-through gap");
            view.Expand(false);
            view.LocationChanged -= changed;
            view.SizeChanged -= changed;
            main.LocationChanged -= changed;
            main.VisibleChanged -= changed;
            Check(changes == 0 && view.Bounds == frame && ScreenBounds(main) == before,
                "no transient move, resize or hide while toggling");
            Check(!details.Visible && !view.Region.IsVisible(details.Left + 30, 30) &&
                view.Region.IsVisible(main.Left + 30, main.Top + 30), "collapsed region accepts clicks on summary only");
        }

        private static void PlacementTests(Dashboard view, Rectangle screen, bool wide)
        {
            var main = view.Controls.OfType<ConnectionPane>().Single();
            var details = view.Controls.OfType<DetailsPane>().Single();
            var home = ScreenBounds(main);
            CheckExpansion(view, screen, wide);
            view.MovePanel(new Point(screen.Left + 35, screen.Top + 42), screen);
            var moved = ScreenBounds(main);
            Check(moved.Left == screen.Left + 35 && moved.Top == screen.Top + 42, "free drag");
            CheckExpansion(view, screen, wide);
            view.Hide();
            view.PositionAt(new Point(screen.Right - 1, screen.Bottom - 1), screen);
            view.Show();
            Check(ScreenBounds(main) == moved, "dragged position survives tray reopen");
            view.Expand(true);
            view.MovePanel(new Point(screen.Right, screen.Bottom), screen);
            Check(screen.Contains(ScreenBounds(main)) && ScreenBounds(details).Right > screen.Right,
                "drag to right edge keeps main accessible and permits overflow");
            view.MovePanel(new Point(screen.Left - view.Width, screen.Top), screen);
            Check(screen.Contains(ScreenBounds(details)) && ScreenBounds(main).Right > screen.Left,
                "dragging left recovers details on narrow screens");
            var dragged = ScreenBounds(main);
            view.Expand(false);
            Check(ScreenBounds(main) == dragged, "collapse keeps dragged main pane in place");
            view.MovePanel(new Point(screen.Right, screen.Top - 15), screen);
            Check(screen.Contains(ScreenBounds(main)), "dragging summary respects work area");
            CheckExpansion(view, screen, false);
            view.MovePanel(home.Location, screen);
        }

        private static void DashboardTests(float dpi)
        {
            // WinForms caps even an off-screen form at the host desktop's tracking size.
            int height = Math.Min(1300, SystemInformation.MaxWindowTrackSize.Height);
            var screen = new Rectangle(-32000, -32000, dpi == 96 ? 600 : 1920, height);
            var commands = new System.Collections.Generic.List<Command>();
            var mode = TransportMode.EspPreferred;
            var live = SampleChannel();
            using (var view = new Dashboard(commands.Add, p => {}, "example.com",
                m => mode = m, dpi, screen))
            {
                Func<string, Button> button = name => (Button)view.Controls.Find(name, true).Single();
                view.Opacity = 0;
                view.RefreshSession(new Session(), DateTime.Now, 4, 5, false, mode);
                view.Show();
                var pane = view.Controls.OfType<DetailsPane>().Single();
                Check(view.ClientRectangle.Contains(pane.Bounds),
                    "the native window contains the entire details pane at DPI " + dpi);
                PlacementTests(view, screen, dpi != 96);
                var main = button("connect").Parent;
                var compact = ScreenBounds(main);
                button("modes").PerformClick();
                Check(ScreenBounds(main) == compact && button("modes").Top > button("HttpsOnly").Parent.Bottom,
                    "compact menu fits above actions without moving window");
                Check(button("HttpsOnly").Visible && !button("EspPreferred").Bounds.IntersectsWith(button("HttpsOnly").Bounds),
                    "separate choices at DPI " + dpi);
                view.Hide();
                view.Show();
                Check(!button("HttpsOnly").Visible, "hide closes mode menu");
                button("modes").PerformClick();
                button("HttpsOnly").PerformClick();
                Check(commands.Count == 0 && mode == TransportMode.HttpsOnly && !button("HttpsOnly").Visible,
                    "choosing HTTPS does not connect");
                view.RefreshSession(new Session(), DateTime.Now, 4, 5, false, mode);
                button("connect").PerformClick();
                view.RefreshSession(live, live.Started.AddMinutes(2), 4, 5, false, mode);
                Check(main.Height > compact.Height && button("details").Bottom < main.Height &&
                    button("modes").Top > button("HttpsOnly").Parent.Bottom, "online footer resizes with panel");
                CheckExpansion(view, screen, dpi != 96);
                button("modes").PerformClick();
                button("EspPreferred").PerformClick();
                Check(mode == TransportMode.EspPreferred && commands.Single() == Command.Connect &&
                    live.Tunnel.Current == Channel.Https, "selection never changes a running tunnel");
                button("connect").PerformClick();
                Check(commands.Count == 2 && commands.Last() == Command.Reconnect, "primary button reconnects");
                for (int i = 0; i < 12; i++) live.Tunnel.Record(live.Started, "OpenConnect event: HIP check due");
                view.RefreshSession(live, live.Started.AddMinutes(2), 4, 5, false, mode);
                button("details").PerformClick();
                Check(button("closeDetails").Visible && button("connect").Visible,
                    "both panes are available even on a narrow work area");
                var details = (DetailsPane)button("showHistory").Parent;
                var events = live.Tunnel.Events;
                Check(details.VisibleEventCount == 4 && details.EventAt(0) == events.Last() &&
                    details.EventAt(3) == events[events.Count - 4], "newest four first in summary");
                button("showHistory").PerformClick();
                Check(!button("previousPage").Enabled && button("nextPage").Enabled &&
                    details.VisibleEventCount == 13 && Enumerable.Range(0, 13).All(i => details.EventAt(i) == events[i]),
                    "full history starts with the first record, even within one second");
                button("nextPage").PerformClick();
                Check(button("previousPage").Enabled && !button("nextPage").Enabled &&
                    details.VisibleEventCount == events.Count - 13 && details.EventAt(0) == events[13] &&
                    details.EventAt(details.VisibleEventCount - 1) == events.Last(), "partial final page is chronological");
                live.Tunnel.Record(live.Started, "OpenConnect event: HTTPS connected");
                view.RefreshSession(live, live.Started.AddMinutes(3), 4, 5, false, mode);
                Check(details.EventAt(0) == events[13] && details.EventAt(details.VisibleEventCount - 1) == events.Last(),
                    "appending does not shift existing rows");
                button("previousPage").PerformClick();
                Check(details.EventAt(0) == events[0] && !button("previousPage").Enabled, "back to first event");
                button("backToDetails").PerformClick();
                Check(details.EventAt(0) == events.Last(), "return restores recent order");
                button("showHistory").PerformClick();
                button("nextPage").PerformClick();
                var fresh = SampleChannel();
                fresh.LastAttempt = live.LastAttempt.AddHours(1);
                view.RefreshSession(fresh, fresh.LastAttempt, 4, 5, false, mode);
                Check(details.EventAt(0) == fresh.Tunnel.Events[0] &&
                    !button("previousPage").Visible && !button("nextPage").Visible, "new attempt resets history and hides unused links");
                button("backToDetails").PerformClick();
                button("closeDetails").PerformClick();
                view.RefreshSession(live, live.Started.AddMinutes(2), 4, 5, true, mode);
                Check(!button("connect").Enabled && !button("modes").Enabled && !button("secondary").Enabled, "busy controls");
                view.RefreshSession(new Session(), DateTime.Now, 4, 5, false, mode);
                Check(ScreenBounds(main) == compact && button("details").Bottom < main.Height,
                    "return to compact layout after disconnect");
            }
        }
    }
}
