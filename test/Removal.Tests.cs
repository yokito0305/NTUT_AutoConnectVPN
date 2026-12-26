using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static partial class TrayTests
    {
        // The tests own a new tree and a fake Startup folder. Do not call Snapshot,
        // AdminClient, the real monitor mutex, or any real VPN action here.
        private sealed class RemovalFixture : IDisposable
        {
            internal readonly string Temp = Path.Combine(Path.GetTempPath(), "AutoVPN 移除 " + Guid.NewGuid().ToString("N"));
            internal readonly string Root, Exe, Config, Bin, Settings, State, Lease, Extra;
            internal readonly StartupShortcut Link;
            internal readonly VpnServiceClient Service;
            internal readonly string[] Manifest;
            internal readonly string Gate = @"Local\AutoVPN_Test_" + Guid.NewGuid().ToString("N");
            internal Session Current = new Session();
            internal bool InUse;
            internal int Requests, Released;
            internal Func<AdminResult> OnPrepare = () => AdminResult.Failed;

            internal RemovalFixture()
            {
                Root = Path.Combine(Temp, "本機副本");
                Directory.CreateDirectory(Path.Combine(Root, "config"));
                Directory.CreateDirectory(Path.Combine(Root, "bin"));
                Exe = Path.Combine(Root, "AutoVPN.exe");
                Link = new StartupShortcut(Path.Combine(Temp, "Fake Startup"), Exe);
                Config = Path.Combine(Root, @"config\config.ps1");
                Bin = Path.Combine(Root, @"bin\openconnect.exe");
                Settings = Path.Combine(Root, "AutoVPN.ini");
                State = Path.Combine(Root, "vpn_routes.state");
                Lease = State + ".lease";
                Extra = Path.Combine(Root, "my notes.txt");
                File.WriteAllText(Config, "# inert");
                Service = new VpnServiceClient(Root + "\\");
                foreach (var path in new[] { Exe, Bin, Settings, Service.CredentialFile, Service.LogFile })
                    File.WriteAllText(path, "scratch");
                Manifest = new[] { new RemovalFile(Config, "").Hash + @"|config\config.ps1",
                    new RemovalFile(Bin, "").Hash + @"|bin\openconnect.exe" };
            }

            internal RemovalPlan Plan(string[] manifest = null)
            {
                return new RemovalPlan(Service, Link, Current, manifest ?? Manifest, id => InUse);
            }

            internal RemovalOutcome Run(RemovalPlan plan, bool keep = false)
            {
                return new RemovalWorkflow(() => Current, s => { Requests++; return OnPrepare(); },
                    () => Released++, Gate, Gate + "_monitor").Execute(plan, false, keep);
            }

            internal void Online()
            {
                Current = FakeTunnel();
                Current.MonitorTicks = 1234;
                Current.ClientTicks = 2345;
                File.WriteAllText(Service.PidFile, "11");
            }

            public void Dispose()
            {
                foreach (string file in new[] { Config, Exe, Bin, Extra, Settings, State, Lease, Service.PidFile, Service.LogFile,
                    Service.PreviousLogFile, Service.CredentialFile, Link.LinkPath, Path.Combine(Temp, ".git"), Path.Combine(Root, "old") })
                    if (File.Exists(file)) File.Delete(file);
                foreach (string directory in new[] { Path.GetDirectoryName(Bin), Path.GetDirectoryName(Config),
                    Path.GetDirectoryName(Link.LinkPath), Path.Combine(Root, ".git"), Root, Temp })
                    if (Directory.Exists(directory)) Directory.Delete(directory);
            }
        }

        private static void RefuseRemoval(Action action, string name)
        {
            bool refused = false;
            try { action(); }
            catch (IOException) { refused = true; }
            catch (InvalidDataException) { refused = true; }
            catch (InvalidOperationException) { refused = true; }
            Check(refused, name);
        }

        private static void RemovalTests()
        {
            Check(RemovalPlan.PackageManifest().Length == 0, "development build has no package");
            Check(!AdminRequest.LogsIn(Command.PrepareRemoval), "removal never authenticates");
            using (var f = new RemovalFixture())
            {
                string archive = Path.Combine(f.Root, "vpn_history.previous.log");
                File.WriteAllText(archive, "older session");
                File.WriteAllText(f.Extra, "unrelated");
                var plan = f.Plan();
                Check(plan.LogNames.Count() == 2 && plan.LogNames.Any(n => n.StartsWith("vpn_history.previous.log")),
                    "preview names current and previous logs");
                Check(f.Run(plan, true).Completed && File.Exists(f.Service.LogFile) && File.Exists(archive),
                    "keep log retains both generations");
                File.Delete(f.Service.LogFile);
                var archiveOnly = f.Plan();
                Check(archiveOnly.HasLog && !archiveOnly.HasData(true) && archiveOnly.HasData(false),
                    "log retention also works when only the archive exists");
                Check(f.Run(archiveOnly).Completed && !File.Exists(archive) && File.Exists(f.Extra),
                    "confirmed cleanup removes only the reserved archive");
            }
            using (var f = new RemovalFixture())
            {
                Check(Program.RemovalSignal(f.Root) == Program.RemovalSignal(f.Root.ToLowerInvariant() + "\\") &&
                    Program.RemovalSignal(f.Root) != Program.RemovalSignal(f.Temp), "signal tied to one copy");
                f.Link.Toggle(StartupState.Off);
                var plan = f.Plan();
                using (var preview = new RemovalDialog(plan))
                {
                    var controls = DialogControls(preview).ToArray();
                    var options = controls.OfType<RadioButton>().ToArray();
                    var apply = controls.OfType<Button>().Single(b => b.DialogResult == DialogResult.OK);
                    Check(preview.AcceptButton == preview.CancelButton && !apply.Enabled && !options.Any(r => r.Checked),
                        "preview defaults to cancel");
                    options[0].Checked = true;
                    Check(apply.Enabled && !preview.Full && !preview.KeepLog, "opt in to data cleanup");
                    options[1].Checked = true;
                    Check(apply.Enabled && preview.Full && !controls.Any(t => t.Text.Contains("scratch")),
                        "preview uses filenames, never data contents");
                }
                Check(File.Exists(f.Service.CredentialFile) && f.Link.Read() == StartupState.On && f.Requests == 0,
                    "closing preview is passive");
                var result = f.Run(plan, true);
                Check(result.Completed && f.Requests == 0 && f.Released == 1 && result.Removed.Count == 3,
                    "offline removal without UAC: " + result.Status);
                Check(f.Link.Read() == StartupState.Off && !File.Exists(f.Settings) && !File.Exists(f.Service.CredentialFile) &&
                    File.Exists(f.Service.LogFile) && File.Exists(f.Bin) && File.Exists(f.Exe), "only personal data, optional log");
                Check(!f.Plan().HasData(true) && f.Run(f.Plan()).Completed && !File.Exists(f.Service.LogFile), "idempotent next pass");
            }
            using (var f = new RemovalFixture())
            {
                var other = new StartupShortcut(Path.GetDirectoryName(f.Link.LinkPath), Path.Combine(f.Temp, "AutoVPN.exe"));
                other.Toggle(StartupState.Off);
                var dev = f.Plan(new string[0]);
                Check(!dev.FullAllowed && dev.Keep.Any(s => s.Contains("捷徑")), "missing manifest and other shortcut");
                using (var dialog = new RemovalDialog(dev))
                    Check(!DialogControls(dialog).OfType<RadioButton>().Last().Enabled, "full disabled in development build");
                RefuseRemoval(() => dev.RemoveFiles(true, false, new List<string>()), "cannot force full mode");
                File.WriteAllText(Path.Combine(f.Temp, ".git"), "gitdir: nowhere");
                Check(!f.Plan().FullAllowed, "ancestor worktree marker");
                Directory.CreateDirectory(Path.Combine(f.Root, ".git"));
                File.Delete(Path.Combine(f.Temp, ".git"));
                Check(!f.Plan().FullAllowed && f.Run(f.Plan()).Completed && File.Exists(f.Exe) &&
                    File.Exists(f.Config) && File.Exists(f.Bin) && other.Read() == StartupState.On, "protect Git and wrong target");
            }
            RemovalSafetyTests();
            RemovalSessionTests();
            RemovalPackageTests();
            RemovalLayoutTests();
        }

        private static IEnumerable<Control> DialogControls(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var nested in DialogControls(child)) yield return nested;
            }
        }

        private static void RemovalLayoutTests()
        {
            using (var fixture = new RemovalFixture())
            {
                fixture.Online();
                File.WriteAllText(fixture.State, "mock");
                var plan = fixture.Plan();
                foreach (int dpi in new[] { 96, 120, 144, 168, 192 })
                using (var dialog = new RemovalDialog(plan, dpi, new Size(2300, 1440)))
                {
                    // Only a disposable, inert form is rendered. Never click its submit button.
                    dialog.Opacity = 0;
                    dialog.ShowInTaskbar = false;
                    dialog.StartPosition = FormStartPosition.Manual;
                    dialog.Location = new Point(-30000, -30000);
                    dialog.Show();
                    var controls = DialogControls(dialog).ToArray();
                    var preview = (Panel)controls.Single(c => c.Name == "Preview");
                    var path = (Label)controls.Single(c => c.Name == "Location");
                    var actions = controls.OfType<Button>().ToArray();
                    var options = controls.OfType<RadioButton>().ToArray();
                    var apply = actions.Single(b => b.DialogResult == DialogResult.OK);
                    Check(!apply.Enabled && !options.Any(b => b.Checked) && path.Text == plan.Root,
                        "no implicit removal at " + dpi);
                    var client = dialog.RectangleToScreen(dialog.ClientRectangle);
                    var region = preview.RectangleToScreen(preview.ClientRectangle);
                    Check(actions.Length == 2 && actions.All(b => client.Contains(b.RectangleToScreen(b.ClientRectangle)) &&
                        b.PointToScreen(Point.Empty).Y > region.Bottom), "preview cannot cover footer " + dpi);
                    var before = apply.Bounds;
                    path.Text = @"C:\測試副本\AutoVPN\" + new string('W', 94) + @"\AutoVPN";
                    options[1].Checked = true;
                    Check(path.Height >= path.Font.Height * 2 && preview.ClientSize.Height > 0 &&
                        apply.Enabled && apply.Bounds == before, "long path wraps without displacing actions " + dpi);
                    Check(actions.All(b => TextRenderer.MeasureText(b.Text, b.Font).Width <= b.Width) &&
                        options.All(r => !String.IsNullOrEmpty(r.AccessibleDescription)), "legible actions " + dpi);
                    using (var hint = new Font("Microsoft JhengHei UI", (int)Math.Round(ConnectionPane.WarningFontSize * dpi / 96f),
                        FontStyle.Regular, GraphicsUnit.Pixel))
                        Check(new[] { TrayText.LockoutWarning, TrayText.LockoutRetry }.All(line =>
                            TextRenderer.MeasureText(line, hint, Size.Empty, TextFormatFlags.SingleLine |
                                TextFormatFlags.NoPadding).Width <= ConnectionPane.OfflineTextWidth * dpi / 96), "complete warning " + dpi);
                    dialog.Size = dialog.MinimumSize;
                    var compact = dialog.RectangleToScreen(dialog.ClientRectangle);
                    Check(actions.All(b => compact.Contains(b.RectangleToScreen(b.ClientRectangle))) &&
                        preview.VerticalScroll.Visible, "short window keeps buttons accessible " + dpi);
                    preview.AutoScrollPosition = new Point(0, preview.VerticalScroll.Maximum);
                    Check(preview.AutoScrollPosition.Y < 0 && preview.Controls[0].Bottom <= preview.ClientSize.Height,
                        "last file group remains reachable " + dpi);
                }
            }
        }

        private static void RemovalSafetyTests()
        {
            using (var f = new RemovalFixture())
            {
                File.WriteAllText(f.Config, "$global:Config_CredentialFileName = 'other.xml'");
                RefuseRemoval(() => f.Plan(), "stale config parsed before preview");
                var other = new VpnServiceClient(f.Root);
                RefuseRemoval(() => new RemovalPlan(other, f.Link, f.Current, f.Manifest), "no new targets from unverified config");
            }
            using (var f = new RemovalFixture())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(f.Link.LinkPath));
                File.WriteAllText(f.Link.LinkPath, "unrelated");
                Check(f.Run(f.Plan()).Completed && File.ReadAllText(f.Link.LinkPath) == "unrelated", "preserve unrelated .lnk");
            }
            using (var f = new RemovalFixture())
            {
                var plan = f.Plan();
                f.Link.Toggle(StartupState.Off);
                Check(!f.Run(plan).Completed && f.Link.Read() == StartupState.On, "shortcut changed during preview");
                plan = f.Plan();
                File.Move(f.Settings, Path.Combine(f.Root, "old"));
                File.WriteAllText(f.Settings, "scratch");
                Check(!f.Run(plan).Completed && File.Exists(f.Service.CredentialFile), "replacement even with same bytes");
                plan = f.Plan();
                using (var locked = File.Open(f.Settings, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var result = f.Run(plan);
                    Check(!result.Completed && result.Removed.Count == 0 && File.Exists(f.Service.CredentialFile) &&
                        result.Status.Contains("AutoVPN.ini"), "reserve every file before deleting");
                }
                using (var busy = new Mutex(false, f.Gate))
                    Check(!f.Run(plan).Completed && f.Requests == 0 && File.Exists(f.Settings), "concurrent start gate");
                File.WriteAllText(f.Lease, "mock");
                Check(!f.Run(plan).Completed && f.Requests == 0 && File.Exists(f.Lease), "new route lease invalidates preview");
            }
            using (var f = new RemovalFixture())
            {
                File.WriteAllText(f.Service.PidFile, "11");
                Check(!f.Run(f.Plan()).Completed && File.Exists(f.Service.PidFile), "no proof for stale PID");
                File.WriteAllText(f.Service.LogFile, "=== VPN monitor started (Service PID: 11) ===\r\n=== VPN monitor started (Service PID: 22) ===");
                Check(!f.Run(f.Plan()).Completed, "unrelated earlier PID is insufficient");
                File.AppendAllText(f.Service.LogFile, "\r\n=== VPN monitor started (Service PID: 11) ===");
                f.InUse = true;
                Check(!f.Run(f.Plan()).Completed && File.Exists(f.Service.PidFile), "reused PID is protected");
                f.InUse = false;
                Check(f.Run(f.Plan()).Completed && !File.Exists(f.Service.PidFile), "confirmed stopped PID");
            }
        }

        private static void RemovalSessionTests()
        {
            using (var f = new RemovalFixture())
            {
                f.Current = new Session { State = State.Unknown };
                Check(f.Plan().Busy && !f.Run(f.Plan()).Completed && f.Requests == 0, "unrecognized session");
                f.Online();
                f.Current.Routing = RouteState.Checking;
                Check(f.Plan().Busy && !f.Run(f.Plan()).Completed && f.Requests == 0, "defer during route initialization");
                f.Current.Routing = RouteState.Normal;
                var plan = f.Plan();
                f.Current = FakeTunnel();
                f.Current.MonitorTicks = 1235;
                f.Current.ClientTicks = 2345;
                Check(!f.Run(plan).Completed && f.Requests == 0, "replacement monitor before prompt");
                plan = f.Plan();
                f.OnPrepare = () => { throw new Win32Exception(1223); };
                Check(!f.Run(plan).Completed && f.Requests == 1 && File.Exists(f.Settings), "UAC declined once");
                f.OnPrepare = () => AdminResult.Cancelled;
                Check(!f.Run(plan).Completed && f.Requests == 2 && f.Released == 0 && File.Exists(f.Service.PidFile),
                    "admin declined, no file changes");
                f.OnPrepare = () => { f.Current = new Session(); return AdminResult.Failed; };
                var stopped = f.Run(plan);
                Check(!stopped.Completed && stopped.Status.Contains("VPN 已中斷") && f.Released == 0 &&
                    File.Exists(f.Service.CredentialFile), "disconnected before cleanup failed");
            }
            using (var f = new RemovalFixture())
            {
                File.WriteAllText(f.State, "mock routes");
                File.WriteAllText(f.Lease, "mock lease");
                var plan = f.Plan();
                Check(plan.NeedsAdmin && !plan.Targets(true, false).Any(x => x.PathName.StartsWith(f.State)), "route files are never ordinary targets");
                f.OnPrepare = () => AdminResult.Submitted;
                Check(!f.Run(plan).Completed && File.Exists(f.State) && File.Exists(f.Lease) && File.Exists(f.Settings), "residual state blocks deletion");
                f.OnPrepare = () => { File.Delete(f.Lease); File.Delete(f.State); return AdminResult.Submitted; };
                Check(f.Run(plan).Completed && !File.Exists(f.Settings), "verified mock recovery");
            }
            using (var f = new RemovalFixture())
            {
                f.Online();
                var plan = f.Plan();
                f.OnPrepare = () => { f.Current = new Session(); File.AppendAllText(f.Service.LogFile, "cleanup"); return AdminResult.Submitted; };
                Check(f.Run(plan).Completed && f.Requests == 1 && f.Released == 1 && !File.Exists(f.Service.PidFile), "online stop, release, remove");
            }
        }

        private static void RemovalPackageTests()
        {
            using (var f = new RemovalFixture())
            {
                File.Delete(f.Config);
                var partial = new VpnServiceClient(f.Root, true);
                var plan = new RemovalPlan(partial, f.Link, f.Current, f.Manifest, id => false);
                Check(plan.FullAllowed && !plan.HasLog, "retry only with explicit removal and package manifest");
                File.WriteAllText(f.State, "mock");
                RefuseRemoval(() => new RemovalPlan(partial, f.Link, f.Current, f.Manifest), "require config for pending recovery");
                File.Delete(f.State);
                plan.RemoveFiles(true, false, new List<string>());
                Check(!Directory.Exists(Path.GetDirectoryName(f.Config)) && !File.Exists(f.Bin) &&
                    File.Exists(f.Service.LogFile) && File.Exists(f.Service.CredentialFile), "retry preserves data without config");
            }
            using (var f = new RemovalFixture())
            {
                var plan = f.Plan();
                Directory.CreateDirectory(Path.Combine(f.Root, ".git"));
                RefuseRemoval(() => plan.RemoveFiles(true, false, new List<string>()), "git marker appeared after preview");
                Check(File.Exists(f.Exe) && File.Exists(f.Service.CredentialFile), "newly detected worktree intact");
            }
            using (var f = new RemovalFixture())
            {
                string hash = new RemovalFile(f.Bin, "").Hash + "|";
                foreach (var invalid in new[] { @"..\other.exe", @"C:\temp\file", "x:stream", @"bin\..\file", @"bin\\file" })
                    RefuseRemoval(() => f.Plan(new[] { hash + invalid }), "reject invalid manifest " + invalid);
                var plan = f.Plan();
                File.AppendAllText(f.Bin, "modified");
                RefuseRemoval(() => plan.RemoveFiles(true, false, new List<string>()), "changed after preview");
                Check(File.Exists(f.Settings), "validation failure has no partial delete");
                File.WriteAllText(f.Extra, "personal notes");
                plan = f.Plan();
                var dir = new RemovalFile(f.Root, null, true);
                Check(plan.Keep.Any(line => line.Contains("openconnect.exe")) && plan.Keep.Contains("my notes.txt"), "preview preserved items");
                plan.RemoveFiles(true, false, new List<string>());
                Check(!RemovalFinish.Finish(dir, plan.Executable) && File.Exists(f.Bin) && File.Exists(f.Extra) &&
                    !File.Exists(f.Exe), "modified runtime and unknown files survive, keep folder");
            }
            using (var f = new RemovalFixture())
            {
                var plan = f.Plan();
                var dir = new RemovalFile(f.Root, null, true);
                plan.RemoveFiles(true, false, new List<string>());
                Check(File.Exists(f.Exe) && !File.Exists(f.Bin) && !File.Exists(f.Config), "exe deferred to finalizer");
                Check(RemovalFinish.Finish(dir, plan.Executable) && !Directory.Exists(f.Root), "only empty package folders removed");
            }
            using (var f = new RemovalFixture())
            {
                var plan = f.Plan();
                var dir = new RemovalFile(f.Root, null, true);
                File.AppendAllText(f.Exe, "changed");
                RefuseRemoval(() => RemovalFinish.Finish(dir, plan.Executable), "changed exe retained");
                Check(File.Exists(f.Exe), "no fallback delete");
            }
        }
    }
}
