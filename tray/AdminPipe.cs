using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace AutoVPN
{
    internal static class AdminPipe
    {
        internal const string Mode = "--elevated";
        internal const int WrongUser = 12;
        internal const int Unavailable = 13;

        [DllImport("kernel32.dll")]
        private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
        [DllImport("kernel32.dll")]
        private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
        [DllImport("advapi32.dll")]
        private static extern bool OpenProcessToken(IntPtr process, int access, out SafeAccessTokenHandle token);

        internal static bool IsAdmin()
        {
            using (var user = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
        }

        internal static bool SameTray(Process owner)
        {
            const int TokenQuery = 8;
            SafeAccessTokenHandle token;
            using (var current = Process.GetCurrentProcess())
            {
                if (current.SessionId != owner.SessionId || owner.HasExited ||
                    !String.Equals(current.MainModule.FileName, owner.MainModule.FileName, StringComparison.OrdinalIgnoreCase) ||
                    !OpenProcessToken(owner.Handle, TokenQuery, out token)) return false;
            }
            using (token)
            using (var other = new WindowsIdentity(token.DangerousGetHandle()))
            using (var user = WindowsIdentity.GetCurrent())
                return user.User == other.User;
        }

        internal static bool Parse(string[] args, out int owner, out Guid id)
        {
            owner = 0;
            id = Guid.Empty;
            return args.Length == 3 && args[0] == Mode && Int32.TryParse(args[1], out owner) && owner > 0 &&
                Guid.TryParseExact(args[2], "N", out id) && id != Guid.Empty;
        }

        private static string Name(Guid id) { return "NTUT.AutoVPN." + id.ToString("N"); }

        // The tray owns the only server instance. A connecting process must also match
        // the live process handle returned by the user's runas invocation.
        internal static NamedPipeServerStream Listen(Guid id)
        {
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            using (var user = WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new PipeAccessRule(user.User, PipeAccessRights.FullControl, AccessControlType.Allow));
            return new NamedPipeServerStream(Name(id), PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 4096, 4096, acl);
        }

        internal static bool IsWorker(NamedPipeServerStream server, Process worker)
        {
            int pid;
            return GetNamedPipeClientProcessId(server.SafePipeHandle, out pid) && pid == worker.Id && !worker.HasExited;
        }

        internal static void Serve(Guid id, Process owner, AdminSession session)
        {
            // A less-privileged pipe server must never be able to impersonate the administrator.
            using (var pipe = new NamedPipeClientStream(".", Name(id), PipeDirection.InOut,
                PipeOptions.None, TokenImpersonationLevel.Anonymous))
            {
                pipe.Connect(5000);
                int pid;
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid) || pid != owner.Id || owner.HasExited)
                    throw new UnauthorizedAccessException();

                var input = new BinaryReader(pipe);
                var output = new BinaryWriter(pipe);
                Reply(output, 0, AdminResult.Ready);
                while (!owner.HasExited)
                {
                    AdminRequest request = AdminRequest.Read(input);
                    Reply(output, request.Number, session.Handle(request));
                }
            }
        }

        private static void Reply(BinaryWriter output, long number, AdminResult result)
        {
            output.Write(number);
            output.Write((byte)result);
            output.Flush();
        }

        internal static AdminResult Receive(Stream pipe, long number, int seconds)
        {
            var buffer = new byte[sizeof(long) + 1];
            int read = 0;
            var clock = Stopwatch.StartNew();
            while (read < buffer.Length)
            {
                var task = pipe.ReadAsync(buffer, read, buffer.Length - read);
                int remaining = seconds * 1000 - (int)clock.ElapsedMilliseconds;
                if (remaining <= 0 || !task.Wait(remaining)) throw new TimeoutException();
                if (task.Result == 0) throw new EndOfStreamException();
                read += task.Result;
            }
            var result = (AdminResult)buffer[sizeof(long)];
            if (BitConverter.ToInt64(buffer, 0) != number || !Enum.IsDefined(typeof(AdminResult), result) ||
                (number == 0) != (result == AdminResult.Ready)) throw new InvalidDataException();
            return result;
        }
    }
}
