using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;

namespace AutoVPN
{
    // One connection per tray. Only the user-initiated command path can call Open.
    internal sealed class AdminClient : IDisposable
    {
        private readonly Func<ProcessStartInfo, Process> launch;
        private NamedPipeServerStream pipe;
        private Process worker;
        private long number;

        internal AdminClient(Func<ProcessStartInfo, Process> launch) { this.launch = launch; }

        internal bool Active
        {
            get { return pipe != null && pipe.IsConnected && worker != null && !worker.HasExited; }
        }

        internal static ProcessStartInfo StartInfo(Guid id)
        {
            using (var self = Process.GetCurrentProcess())
                return new ProcessStartInfo(self.MainModule.FileName,
                    AdminPipe.Mode + " " + self.Id + " " + id.ToString("N")) {
                    UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory
                };
        }

        private void Open()
        {
            Dispose();
            Guid id = Guid.NewGuid();
            pipe = AdminPipe.Listen(id);
            try
            {
                worker = launch(StartInfo(id));
                if (worker == null) throw new InvalidOperationException();
                var connected = pipe.WaitForConnectionAsync();
                var wait = Stopwatch.StartNew();
                while (!connected.Wait(100))
                {
                    if (worker.HasExited)
                    {
                        if (worker.ExitCode == AdminPipe.WrongUser)
                            throw new UnauthorizedAccessException();
                        throw new IOException("Controller exited with code " + worker.ExitCode);
                    }
                    if (wait.Elapsed.TotalSeconds >= 10) throw new TimeoutException();
                }
                if (!AdminPipe.IsWorker(pipe, worker)) throw new IOException();
                AdminPipe.Receive(pipe, 0, 5);
                number = 0;
            }
            catch (Exception error)
            {
                Dispose();
                var reason = error as Win32Exception;
                if (reason != null && reason.NativeErrorCode == 1223) throw;
                if (error is UnauthorizedAccessException)
                    throw new InvalidOperationException("請使用原本的 Windows 帳戶授權，無法使用其他帳戶的 VPN 憑證。");
                throw new InvalidOperationException("無法建立管理員連線，已取消操作。", error);
            }
        }

        // Call serially from the UI's busy section. An incomplete reply is never replayed.
        internal AdminResult Run(Command action, Session expected, TransportMode mode = TransportMode.EspPreferred)
        {
            if (!AdminRequest.IsAdminAction(action) || !VpnServiceClient.Allowed(action, expected))
                return AdminResult.Changed;
            long issued = DateTime.UtcNow.Ticks;
            if (!Active) Open();
            var request = new AdminRequest(++number, action, expected, issued, mode);
            if (!request.ValidAt(DateTime.UtcNow))
            {
                Dispose();
                return AdminResult.Expired;
            }
            try
            {
                request.Write(new BinaryWriter(pipe));
                return AdminPipe.Receive(pipe, number, AdminRequest.LifetimeSeconds + 45);
            }
            catch (Exception)
            {
                Dispose();
                return AdminResult.Uncertain;
            }
        }

        internal void ReleaseForRemoval()
        {
            try
            {
                if (pipe != null) { pipe.Dispose(); pipe = null; }
                if (worker != null && !worker.WaitForExit(5000))
                    throw new IOException("管理員程序尚未結束，已停止移除。");
            }
            finally { Dispose(); }
        }

        public void Dispose()
        {
            // Closing the pipe stops only the controller, never a VPN monitor or route guard.
            if (pipe != null) { pipe.Dispose(); pipe = null; }
            if (worker != null) { worker.Dispose(); worker = null; }
        }
    }
}
