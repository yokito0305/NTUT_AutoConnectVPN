using System;
using System.IO;

namespace AutoVPN
{
    internal enum AdminResult : byte
    {
        Ready, Submitted, Cancelled, Changed, Expired, Cooldown, InvalidPackage,
        MissingCredentials, Failed, Uncertain
    }

    // Fixed-size wire format. Never deserialize CLR objects, paths, credentials or command lines.
    // Each pipe has a new random name and its own strictly increasing request numbers.
    internal sealed class AdminRequest
    {
        internal const int LifetimeSeconds = 120;
        internal const int CooldownSeconds = 15;
        internal readonly long Number;
        internal readonly Command Action;
        internal readonly TransportMode Mode;
        private readonly Session expected;
        private readonly long issued;

        internal AdminRequest(long number, Command action, Session expected, long issued,
            TransportMode mode = TransportMode.EspPreferred)
        {
            if (mode != TransportMode.EspPreferred && (mode != TransportMode.HttpsOnly || !LogsIn(action)))
                throw new InvalidDataException("無效的連線模式。");
            Number = number;
            Action = action;
            Mode = mode;
            this.expected = expected;
            this.issued = issued;
        }

        internal static bool IsAdminAction(Command action)
        {
            return action == Command.Connect || action == Command.Reconnect ||
                action == Command.Disconnect || action == Command.Repair || action == Command.PrepareRemoval;
        }

        internal static bool LogsIn(Command action)
        {
            return action == Command.Connect || action == Command.Reconnect;
        }

        internal bool ValidAt(DateTime now)
        {
            return issued > 0 && issued <= now.Ticks && now.Ticks - issued <= LifetimeSeconds * TimeSpan.TicksPerSecond;
        }

        internal bool Matches(Session current)
        {
            return IsAdminAction(Action) && VpnServiceClient.Allowed(Action, current) &&
                current.State == expected.State && current.Key == expected.Key && current.LastAttempt == expected.LastAttempt &&
                current.MonitorTicks == expected.MonitorTicks && current.ClientTicks == expected.ClientTicks;
        }

        internal void Write(BinaryWriter output)
        {
            output.Write(Number);
            output.Write(issued);
            output.Write((byte)Action);
            output.Write((byte)Mode);
            output.Write((byte)expected.State);
            output.Write(expected.MonitorId);
            output.Write(expected.ClientId);
            output.Write(expected.Started.Ticks);
            output.Write(expected.LastAttempt.Ticks);
            output.Write(expected.MonitorTicks);
            output.Write(expected.ClientTicks);
            output.Flush();
        }

        internal static AdminRequest Read(BinaryReader input)
        {
            long number = input.ReadInt64(), issued = input.ReadInt64();
            var action = (Command)input.ReadByte();
            var mode = (TransportMode)input.ReadByte();
            var expected = new Session {
                State = (State)input.ReadByte(), MonitorId = input.ReadInt32(), ClientId = input.ReadInt32(),
                Started = new DateTime(input.ReadInt64()), LastAttempt = new DateTime(input.ReadInt64()),
                MonitorTicks = input.ReadInt64(), ClientTicks = input.ReadInt64()
            };
            return new AdminRequest(number, action, expected, issued, mode);
        }
    }

    internal sealed class AdminSession
    {
        private readonly Func<Session> snapshot;
        private readonly Func<Command, TransportMode, bool> confirm;
        private readonly Func<Command, Session, TransportMode, AdminResult> submit;
        private readonly Func<bool> connected;
        private long lastRequest;
        private DateTime cooldown;

        internal AdminSession(Func<Session> snapshot, Func<Command, TransportMode, bool> confirm,
            Func<Command, Session, TransportMode, AdminResult> submit, Func<bool> connected)
        {
            this.snapshot = snapshot;
            this.confirm = confirm;
            this.submit = submit;
            this.connected = connected;
        }

        internal AdminResult Handle(AdminRequest request)
        {
            if (request.Number != lastRequest + 1 || !AdminRequest.IsAdminAction(request.Action))
                throw new InvalidDataException("無效或重複的要求。");
            lastRequest = request.Number; // Even cancelled and failed requests are consumed.
            if (!request.ValidAt(DateTime.UtcNow) || !connected()) return AdminResult.Expired;
            if (DateTime.UtcNow < cooldown) return AdminResult.Cooldown;
            if (!request.Matches(snapshot())) return AdminResult.Changed;
            if (!confirm(request.Action, request.Mode)) return AdminResult.Cancelled;

            // Never trust the tray's PIDs or the state from before UAC / confirmation.
            Session current = snapshot();
            if (!request.Matches(current)) return AdminResult.Changed;
            if (!request.ValidAt(DateTime.UtcNow) || !connected()) return AdminResult.Expired;
            var result = submit(request.Action, current, request.Mode);
            if (AdminRequest.LogsIn(request.Action) &&
                (result == AdminResult.Submitted || result == AdminResult.Uncertain || result == AdminResult.Failed))
                cooldown = DateTime.UtcNow.AddSeconds(AdminRequest.CooldownSeconds);
            return result;
        }
    }
}
