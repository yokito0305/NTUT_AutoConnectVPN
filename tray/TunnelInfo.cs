using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace AutoVPN
{
    // The requested policy is fixed for a service's lifetime. The data channel can
    // change several times without a process restart or a new authentication.
    internal enum TransportMode : byte { EspPreferred, HttpsOnly }
    internal enum Channel { Unknown, Esp, Https }

    internal static class Transport
    {
        internal static string Label(this TransportMode mode)
        {
            return mode == TransportMode.HttpsOnly ? "僅 HTTPS" : "ESP 優先";
        }

        internal static string Option(this TransportMode mode)
        {
            return mode == TransportMode.HttpsOnly ? "僅 HTTPS（連線不穩時建議使用）" : mode.Label();
        }

        internal static bool IsIPv4(string value)
        {
            IPAddress ip;
            return IPAddress.TryParse(value, out ip) && ip.AddressFamily == AddressFamily.InterNetwork &&
                ip.ToString() == value;
        }
    }

    internal sealed class TunnelEvent
    {
        internal readonly DateTime When;
        internal readonly string Text;
        internal readonly bool Warning;
        internal TunnelEvent(DateTime when, string text, bool warning)
        {
            When = when;
            Text = text;
            Warning = warning;
        }
    }

    internal sealed class TunnelInfo
    {
        internal readonly List<TunnelEvent> Events = new List<TunnelEvent>();
        internal TransportMode? StartedWith;
        internal Channel Current;
        internal bool Fallback;
        internal string Gateway;
        internal int Port;
        internal string Address;

        internal string DataChannel
        {
            get
            {
                if (Current == Channel.Esp) return "ESP / UDP";
                if (Current == Channel.Https) return "HTTPS / TCP";
                return "待確認";
            }
        }

        private void Add(DateTime when, string text, bool warning = false)
        {
            Events.Add(new TunnelEvent(when, text, warning));
        }

        private void SetChannel(Channel value, bool fallback = false)
        {
            Current = value;
            Fallback = fallback;
        }

        // Only recognized messages from the most recent attempt enter the UI.
        // An HTTPS control request alone does not mean ESP traffic has stopped.
        internal void Record(DateTime when, string message)
        {
            const string prefix = "OpenConnect event: ";
            const string gateway = prefix + "Gateway ";
            if (message.StartsWith(gateway, StringComparison.Ordinal))
            {
                string[] parts = message.Substring(gateway.Length).Split(':');
                ushort port;
                if (parts.Length == 2 && Transport.IsIPv4(parts[0]) && UInt16.TryParse(parts[1], out port) && port > 0)
                {
                    Gateway = parts[0];
                    Port = port;
                }
                return;
            }
            switch (message)
            {
                case "VPN transport mode: EspPreferred": StartedWith = TransportMode.EspPreferred; break;
                case "VPN transport mode: HttpsOnly": StartedWith = TransportMode.HttpsOnly; break;
                case "VPN tunnel established.":
                    if (StartedWith == TransportMode.HttpsOnly) SetChannel(Channel.Https);
                    Add(when, "VPN 已連線");
                    break;
                case prefix + "TLS only":
                    SetChannel(Channel.Https);
                    Add(when, "使用 HTTPS 通道");
                    break;
                case prefix + "ESP connected":
                    SetChannel(Channel.Esp);
                    Add(when, "ESP 連線成功");
                    break;
                case prefix + "ESP fallback to HTTPS":
                    SetChannel(Channel.Https, true);
                    Add(when, "自動切換至 HTTPS");
                    break;
                case prefix + "ESP peer timeout":
                    SetChannel(Channel.Unknown);
                    Add(when, "ESP 連線逾時", true);
                    break;
                case prefix + "GPST peer timeout":
                    SetChannel(Channel.Unknown);
                    Add(when, "HTTPS 連線逾時", true);
                    break;
                case prefix + "Rekey due":
                    SetChannel(Channel.Unknown);
                    Add(when, "開始更新 VPN 金鑰");
                    break;
                case prefix + "HIP check due": Add(when, "開始檢查裝置狀態"); break;
                case prefix + "HTTPS connected":
                    if (StartedWith == TransportMode.HttpsOnly) SetChannel(Channel.Https);
                    Add(when, "已建立 HTTPS 連線");
                    break;
                case prefix + "TLS read error":
                case prefix + "TLS write error":
                case prefix + "Gateway closed tunnel request":
                case prefix + "Tunnel response error":
                    if (Current == Channel.Https) SetChannel(Channel.Unknown);
                    Add(when, "HTTPS 通訊異常", true);
                    break;
                case prefix + "Reconnect failed":
                    SetChannel(Channel.Unknown);
                    Add(when, "VPN 重新連線失敗", true);
                    break;
                case "VPN disconnected from tray.": Add(when, "已中斷 VPN"); break;
                case "Authentication failed or additional input required. No retry.":
                    Add(when, "驗證失敗，已停止重試", true);
                    break;
                case "Tunnel setup timed out. No retry.": Add(when, "建立連線逾時", true); break;
                default:
                    if (message.StartsWith("OpenConnect exited (code ", StringComparison.Ordinal))
                        Add(when, "OpenConnect 已結束");
                    break;
            }
        }
    }
}
