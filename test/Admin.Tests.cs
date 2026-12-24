using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace AutoVPN
{
    internal static partial class TrayTests
    {
        private static Session FakeTunnel()
        {
            return new Session { State = State.Online, MonitorId = 11, ClientId = 22, Started = DateTime.Today };
        }

        private static AdminRequest Request(long number, Command action, Session session)
        {
            return new AdminRequest(number, action, session, DateTime.UtcNow.Ticks);
        }

        // Test entry point only. No elevation, user prompts, VPN executable, script or real session.
        private static int FakeController(string[] args)
        {
            int pid;
            Guid id;
            if (!AdminPipe.Parse(args, out pid, out id)) return 10;
            using (var tray = Process.GetProcessById(pid))
            {
                if (!AdminPipe.SameTray(tray)) return 11;
                var controller = new AdminSession(FakeTunnel, (action, mode) => action != Command.Disconnect,
                    (action, session, mode) => {
                        if (action == Command.Reconnect) Environment.Exit(15); // Lost reply.
                        return AdminResult.Submitted;
                    }, () => !tray.HasExited);
                try { AdminPipe.Serve(id, tray, controller); }
                catch (EndOfStreamException) { }
                return 0;
            }
        }

        private static void PipeTests()
        {
            int pid;
            Guid nonce;
            Check(!AdminPipe.Parse(new[] { "--elevated" }, out pid, out nonce), "no standalone controller");
            Check(!AdminPipe.Parse(new[] { "--elevated", "1", @"..\foo" }, out pid, out nonce), "no arbitrary pipe path");
            Check(!AdminPipe.Parse(new[] { "--elevated", "1", Guid.NewGuid().ToString("N"), "Connect" },
                out pid, out nonce), "no CLI commands");
            var session = FakeTunnel();
            int launches = 0;
            using (var denied = new AdminClient(psi => { ++launches; throw new Win32Exception(1223); }))
            {
                bool cancelled = false;
                try { denied.Run(Command.Reconnect, session); }
                catch (Win32Exception e) { cancelled = e.NativeErrorCode == 1223; }
                Check(cancelled && !denied.Active && launches == 1, "UAC cancellation closes the pipe, no retry");
            }
            launches = 0;
            int workerId = 0;
            using (var admin = new AdminClient(psi => {
                launches++;
                Check(psi.Verb == "runas" && psi.UseShellExecute && psi.Arguments.StartsWith("--elevated ") &&
                    !psi.Arguments.Contains("Connect") && !psi.Arguments.Contains(".ps1"), "only launch the same EXE");
                // Construct a separate non-shell start info; never run the supplied runas verb.
                var process = Process.Start(new ProcessStartInfo(psi.FileName, psi.Arguments) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
                });
                process.ErrorDataReceived += (sender, e) => { if (e.Data != null) Console.Error.WriteLine(e.Data); };
                process.BeginErrorReadLine();
                workerId = process.Id;
                return process;
            }))
            {
                Check(!admin.Active && launches == 0, "startup is passive");
                Check(admin.Run(Command.Credentials, session) == AdminResult.Changed &&
                    admin.Run(Command.Log, session) == AdminResult.Changed &&
                    admin.Run(Command.Connect, session) == AdminResult.Changed && launches == 0, "no privileged local actions");
                Check(admin.Run(Command.Disconnect, session) == AdminResult.Cancelled && admin.Active, "actual IPC cancel");
                Check(admin.Run(Command.Repair, session) == AdminResult.Submitted && launches == 1, "same worker after cancel");
                using (var worker = Process.GetProcessById(workerId))
                {
                    var handle = worker.Handle; // Retain the original process even after the PID disappears.
                    admin.Dispose();
                    Check(handle != IntPtr.Zero && worker.WaitForExit(5000) && worker.ExitCode == 0 && !admin.Active,
                        "release stops only the worker");
                }
                Check(admin.Run(Command.Reconnect, session) == AdminResult.Uncertain &&
                    !admin.Active && launches == 2, "lost reply never reopens or replays");
            }
        }

        private static void RequestTests()
        {
            int submits = 0, prompts = 0;
            var original = FakeTunnel();
            var current = FakeTunnel();
            bool connected = true, consent = false;
            Action whilePrompting = () => { };
            var session = new AdminSession(() => current,
                (action, mode) => { prompts++; whilePrompting(); return consent; },
                (action, state, mode) => { ++submits; return AdminResult.Submitted; }, () => connected);
            Check(session.Handle(Request(1, Command.Reconnect, original)) == AdminResult.Cancelled &&
                submits == 0, "consent required after elevation");
            bool refused = false;
            try { session.Handle(Request(1, Command.Reconnect, original)); }
            catch (InvalidDataException) { refused = true; }
            Check(refused && prompts == 1, "reject replay even if cancelled");
            consent = true;
            whilePrompting = () => current.ClientId++;
            Check(session.Handle(Request(2, Command.Reconnect, original)) == AdminResult.Changed &&
                submits == 0, "reject stale tunnel after consent");
            current = FakeTunnel();
            whilePrompting = () => connected = false;
            Check(session.Handle(Request(3, Command.Reconnect, original)) == AdminResult.Expired &&
                submits == 0, "tray disappeared during confirmation");
            connected = true;
            whilePrompting = () => { };
            var expired = new AdminRequest(4, Command.Reconnect, original, DateTime.UtcNow.AddMinutes(-5).Ticks);
            Check(session.Handle(expired) == AdminResult.Expired && prompts == 3, "expired request ignored");
            Check(session.Handle(Request(5, Command.Reconnect, original)) == AdminResult.Submitted &&
                submits == 1, "single approved submission");
            Check(session.Handle(Request(6, Command.Reconnect, original)) == AdminResult.Cooldown &&
                submits == 1 && prompts == 4, "server also enforces cooldown");
            foreach (var action in new[] { Command.Log, Command.Credentials, (Command)255 })
            {
                refused = false;
                try { session.Handle(Request(7, action, original)); }
                catch (InvalidDataException) { refused = true; }
                Check(refused && submits == 1, "unknown/local command refused " + action);
            }
            var before = new Session { State = State.Failed };
            var after = new Session { State = State.Failed, LastAttempt = DateTime.Now };
            Check(!Request(1, Command.Connect, before).Matches(after), "another login attempt during UAC");
            using (var stream = new MemoryStream(new byte[9]))
            {
                refused = false;
                try { AdminPipe.Receive(stream, 1, 1); }
                catch (InvalidDataException) { refused = true; }
                Check(refused, "reply number checked");
            }
        }

        private static void PackageTests(string root)
        {
            var manifest = RuntimePackage.Manifest();
            Check(manifest.Any(line => line.EndsWith(@"|config\config.ps1")) &&
                manifest.Any(line => line.EndsWith(@"|src\Invoke_TrayAction.ps1")), "embedded manifest");
            using (var package = new RuntimePackage())
                package.Verify(root, manifest, manifest.Any(line => line.EndsWith(@"|bin\openconnect.exe")));
            var temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            string file = Path.Combine(temp.FullName, "test.ps1");
            try
            {
                File.WriteAllText(file, "# original");
                string digest;
                using (var sha = SHA256.Create())
                    digest = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-", "");
                var files = new[] { digest + "|test.ps1" };
                using (var package = new RuntimePackage())
                {
                    package.Verify(temp.FullName, files, false);
                    bool locked = false;
                    try { File.WriteAllText(file, "# replaced"); }
                    catch (IOException) { locked = true; }
                    Check(locked, "runtime stays read-locked through launch");
                }
                File.WriteAllText(file, "# modified");
                bool refused = false;
                try { using (var package = new RuntimePackage()) package.Verify(temp.FullName, files, false); }
                catch (InvalidDataException) { refused = true; }
                Check(refused, "modified script rejected");
            }
            finally { File.Delete(file); temp.Delete(); }
        }

        private static void AdminTests(string root)
        {
            RequestTests();
            PipeTests();
            PackageTests(root);
            HandoffTest();
            var client = new VpnServiceClient(root);
            var removal = FakeTunnel();
            removal.MonitorTicks = 123400;
            removal.ClientTicks = 123500;
            var stop = client.PowerShell(Command.PrepareRemoval, removal);
            Check(stop.Verb == "" && stop.Arguments.Contains("Prepare_Removal.ps1\" -MonitorId 11 -OpenConnectId 22 -MonitorTicks 123400 -ClientTicks 123500") &&
                !stop.Arguments.Contains("Credential") && !stop.Arguments.Contains("AutoVPN_Service"), "fixed stop-only command");
            foreach (var command in new[] { Command.Connect, Command.Reconnect, Command.Disconnect, Command.Repair })
            {
                var info = client.PowerShell(command, command == Command.Connect ? new Session() : FakeTunnel());
                Check(info.Verb == "" && info.Arguments.Contains("-NonInteractive") &&
                    info.Arguments.Contains(command == Command.Connect ? "-AlreadyElevated -TrayMode" :
                        "-Action " + command + " -MonitorId 11 -OpenConnectId 22"), "fixed child, no second UAC " + command);
            }
        }

        // Exercise the Windows PowerShell -> Start-Process hop with two inert temporary
        // scripts. Nothing here references the installed scripts or saved credentials.
        private static void HandoffTest()
        {
            string root = Path.Combine(Path.GetTempPath(), "AutoVPN test " + Guid.NewGuid().ToString("N"));
            string config = Path.Combine(root, @"config\config.ps1");
            string action = Path.Combine(root, @"src\Invoke_TrayAction.ps1");
            string probe = Path.Combine(root, @"src\probe.ps1");
            string previous = Environment.GetEnvironmentVariable("NTUT_TRAY_RUNTIME");
            Directory.CreateDirectory(Path.GetDirectoryName(config));
            Directory.CreateDirectory(Path.GetDirectoryName(action));
            try
            {
                File.WriteAllText(config, "# empty");
                File.WriteAllText(action, @"param($Action, $MonitorId, $OpenConnectId, $Transport)
if ($Action -ne 'Reconnect' -or $MonitorId -ne 11 -or $OpenConnectId -ne 22 -or $Transport -ne 'HttpsOnly') { exit 1 }
$probe = Join-Path $PSScriptRoot 'probe.ps1'
$child = Start-Process ""$PSHOME\powershell.exe"" -ArgumentList '-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',('""' + $probe + '""') -WindowStyle Hidden -Wait -PassThru
exit $child.ExitCode");
                File.WriteAllText(probe, "if ($env:NTUT_TRAY_RUNTIME -ne ('one' + [char]10 + 'two')) { exit 2 }; exit 0");
                Environment.SetEnvironmentVariable("NTUT_TRAY_RUNTIME", "one\ntwo");
                var settings = new VpnServiceClient(root).PowerShell(Command.Reconnect, FakeTunnel(), TransportMode.HttpsOnly);
                using (var process = Process.Start(settings))
                    Check(process.WaitForExit(15000) && process.ExitCode == 0, "runtime passed through Windows PowerShell");
            }
            finally
            {
                Environment.SetEnvironmentVariable("NTUT_TRAY_RUNTIME", previous);
                File.Delete(probe);
                File.Delete(action);
                File.Delete(config);
                Directory.Delete(Path.GetDirectoryName(action));
                Directory.Delete(Path.GetDirectoryName(config));
                Directory.Delete(root);
            }
        }
    }
}
