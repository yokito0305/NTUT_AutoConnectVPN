using System;
using System.Diagnostics;
using System.IO;

namespace AutoVPN
{
    // Explicit interactive test only. No reference to the real command dispatcher,
    // the credential store or a VPN monitor. Never included in the distributed EXE.
    internal static class UacProbe
    {
        private static Session Sample() { return new Session { State = State.Offline }; }

        private static int Responder(string[] args)
        {
            int pid;
            Guid id;
            if (!AdminPipe.IsAdmin() || !AdminPipe.Parse(args, out pid, out id)) return AdminPipe.Unavailable;
            using (var tray = Process.GetProcessById(pid))
            {
                if (!AdminPipe.SameTray(tray)) return AdminPipe.WrongUser;
                var deny = new AdminSession(Sample, (action, mode) => false,
                    (action, state, mode) => { throw new InvalidOperationException(); }, () => !tray.HasExited);
                try { AdminPipe.Serve(id, tray, deny); }
                catch (EndOfStreamException) { }
                return 0;
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length != 0) return Responder(args);
                if (AdminPipe.IsAdmin()) throw new InvalidOperationException("Run the probe from a standard window.");
                Console.WriteLine("UAC probe: two simulated requests, no VPN or credential access.");
                int launches = 0;
                Process child = null;
                using (var client = new AdminClient(info => {
                    if (++launches != 1) throw new InvalidOperationException("Unexpected second elevation.");
                    var process = Process.Start(info);
                    child = Process.GetProcessById(process.Id);
                    return process;
                }))
                {
                    for (int i = 0; i < 2; ++i)
                        if (client.Run(Command.Connect, Sample()) != AdminResult.Cancelled) return 1;
                }
                using (child)
                    if (!child.WaitForExit(5000)) return 1;
                Console.WriteLine("UAC probe passed: one elevation, two denials, worker exited.");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
        }
    }
}
