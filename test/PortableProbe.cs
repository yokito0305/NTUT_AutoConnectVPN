using System;
using System.IO;
using System.Linq;

namespace AutoVPN
{
    // Only test/Check-Portable.ps1 builds this entry point. The production tray
    // and UI are excluded. No real status lookup, startup folder, VPN or UAC.
    internal static class PortableProbe
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Guid id;
                if (args.Length != 1 || !Guid.TryParseExact(args[0], "N", out id)) return 1;
                string scratch = Path.Combine(Path.GetTempPath(), "AutoVPN-test-" + id.ToString("N"));
                string root = Path.Combine(scratch, "portable copy");
                if (AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\') != root || AdminPipe.IsAdmin()) return 2;

                var offline = new Session();
                var service = new VpnServiceClient(root);
                var link = new StartupShortcut(Path.Combine(scratch, "Startup"), Path.Combine(root, "AutoVPN.exe"));
                var plan = new RemovalPlan(service, link, offline, RemovalPlan.PackageManifest(), pid => true);
                if (!plan.FullAllowed || plan.NeedsAdmin || plan.HasData(false) ||
                    plan.Targets(true, false).Any(file => file.PathName == Path.Combine(root, "LICENSE") ||
                        file.PathName.StartsWith(Path.Combine(root, "docs") + "\\")))
                    throw new IOException("Unsafe package scope.");

                // Cancelling before commit must close the worker without waiting for this process to exit.
                using (var worker = RemovalFinish.Start(plan.Executable))
                {
                    worker.StandardInput.Close();
                    if (!worker.WaitForExit(5000) || worker.ExitCode != 0)
                        throw new IOException("Finalizer did not stop on cancellation.");
                }
                plan.Revalidate(true, false, false);
                string gate = @"Local\NTUT_AutoVPN_Test_" + id.ToString("N");
                var workflow = new RemovalWorkflow(() => offline, _ => { throw new Exception("Unexpected UAC"); },
                    () => { }, gate, gate + "_monitor");
                var result = workflow.Execute(plan, true, false);
                if (!result.Completed || !result.Finishing || !File.Exists(plan.Executable.PathName))
                    throw new IOException(result.Status);
                Console.WriteLine("Staged files removed before exit: " + result.Removed.Count);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 3; }
        }
    }

    // Stand-in for the final results dialog, invoked only inside the test worker.
    internal static class RemovalDialog
    {
        internal static void ShowResult(string report, bool success)
        {
            if (!success) throw new IOException(report);
        }
    }
}
