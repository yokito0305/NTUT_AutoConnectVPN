using System;
using System.Collections.Generic;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;

namespace AutoVPN
{
    internal enum RouteState { Checking, Pending, Normal, Repaired, Error }

    // All queries are local. This check never requests a connection or modifies a route.
    internal static class CampusRoutes
    {
        private const string Scope = @"root\StandardCimv2";

        internal sealed class Path
        {
            internal int Index;
            internal string Source, Prefix, NextHop, InterfaceAlias;
        }

        // Same two representative addresses as Get-VpnRouteHalves, including /30.
        internal static IEnumerable<KeyValuePair<string, string>> Samples(string prefix)
        {
            string[] parts = prefix.Split('/');
            IPAddress network;
            int bits;
            if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out network) ||
                !Int32.TryParse(parts[1], out bits) || bits < 8 || bits > 30) yield break;
            byte[] bytes = network.GetAddressBytes();
            if (bytes.Length != 4 || bytes[0] == 0 || bytes[0] == 127 || bytes[0] >= 224) yield break;
            int octet = bits / 8;
            for (int half = 0; half < 2; half++)
            {
                bytes[octet] |= (byte)(half << (7 - bits % 8));
                string child = new IPAddress(bytes) + "/" + (bits + 1);
                byte[] sample = (byte[])bytes.Clone();
                if (bits < 30) sample[3]++;
                yield return new KeyValuePair<string, string>(child, new IPAddress(sample).ToString());
            }
        }

        // A self-hop may be left on the same adapter by a previous OpenConnect.
        // Only a currently Preferred IP can identify the active parent route.
        internal static List<Path> ActiveParents()
        {
            var addresses = new HashSet<string>();
            using (var query = new ManagementObjectSearcher(Scope,
                "SELECT InterfaceIndex,IPAddress FROM MSFT_NetIPAddress WHERE AddressFamily=2 AND AddressState=4"))
            using (var rows = query.Get())
            foreach (ManagementObject row in rows)
            using (row) addresses.Add(row["InterfaceIndex"] + "/" + row["IPAddress"]);

            var routes = new List<Path>();
            using (var query = new ManagementObjectSearcher(Scope,
                "SELECT InterfaceIndex,InterfaceAlias,NextHop,DestinationPrefix FROM MSFT_NetRoute WHERE AddressFamily=2 AND Protocol=3"))
            using (var rows = query.Get())
            foreach (ManagementObject row in rows)
            using (row)
            {
                if (!addresses.Contains(row["InterfaceIndex"] + "/" + row["NextHop"])) continue;
                routes.Add(new Path { Index = Convert.ToInt32(row["InterfaceIndex"]), InterfaceAlias = row["InterfaceAlias"] as string,
                    Source = (string)row["NextHop"], Prefix = (string)row["DestinationPrefix"] });
            }
            return routes;
        }

        // The same CIM method as Find-NetRoute. Leave the source and adapter
        // unspecified so Windows reports its actual choice for an ordinary app.
        internal static Path Find(ManagementClass routes, string sample)
        {
            using (var input = routes.GetMethodParameters("Find"))
            {
                input["RemoteIPAddress"] = sample;
                using (var result = routes.InvokeMethod("Find", input, null))
                {
                    if (Convert.ToUInt32(result["ReturnValue"]) != 0) return null;
                    var rows = result["CmdletOutput"] as ManagementBaseObject[];
                    if (rows == null) return null;
                    var path = new Path();
                    int sourceIndex = 0;
                    foreach (var row in rows)
                    using (row)
                    {
                        if (row.ClassPath.ClassName == "MSFT_NetIPAddress")
                        {
                            sourceIndex = Convert.ToInt32(row["InterfaceIndex"]);
                            path.Source = (string)row["IPAddress"];
                        }
                        else if (row.ClassPath.ClassName == "MSFT_NetRoute")
                        {
                            path.Index = Convert.ToInt32(row["InterfaceIndex"]);
                            path.Prefix = (string)row["DestinationPrefix"];
                            path.NextHop = (string)row["NextHop"];
                        }
                    }
                    return path.Index > 0 && sourceIndex == path.Index ? path : null;
                }
            }
        }

        internal static RouteState Check(Session session)
        {
            try
            {
                using (var routes = new ManagementClass(Scope + ":MSFT_NetRoute"))
                    return Assess(session, ActiveParents(), sample => Find(routes, sample));
            }
            catch (ManagementException) { return RouteState.Pending; }
            catch (COMException) { return RouteState.Pending; }
            catch (UnauthorizedAccessException) { return RouteState.Pending; }
        }

        internal static RouteState Assess(Session session, IEnumerable<Path> parents, Func<string, Path> find)
        {
            session.RouteAlias = null;
            var networks = new HashSet<string>();
            var missing = new HashSet<string>(session.Repairs);
            Path binding = null;
            bool uncertain = false;
            foreach (var parent in parents)
            {
                // Older sessions have no recorded scope. Require one unambiguous binding.
                if (session.RouteIndex != 0 && (parent.Index != session.RouteIndex ||
                    Array.IndexOf(session.Networks, parent.Prefix) < 0)) continue;
                // Name the VPN interface, even if Windows selected a different path for a sample.
                if (session.RouteIndex > 0) session.RouteAlias = parent.InterfaceAlias;
                foreach (var sample in Samples(parent.Prefix))
                {
                    if (binding != null && (binding.Index != parent.Index || binding.Source != parent.Source))
                        return RouteState.Pending;
                    binding = parent;
                    networks.Add(parent.Prefix);
                    Path selected = find(sample.Value);
                    if (selected == null) return RouteState.Pending;
                    // A fallback to the ordinary gateway clearly bypasses the VPN.
                    // More specific exceptions and old self-hops are inconclusive.
                    if (selected.Index != parent.Index && selected.Prefix == "0.0.0.0/0")
                        return RouteState.Error;
                    bool direct = selected.NextHop == "0.0.0.0" && selected.Prefix == sample.Key;
                    bool selfHop = selected.Prefix == parent.Prefix && selected.NextHop == parent.Source;
                    if (selected.Index != parent.Index || selected.Source != parent.Source || (!direct && !selfHop))
                        uncertain = true;
                    if (direct && selected.Index == parent.Index) missing.Remove(sample.Key);
                }
            }
            if (binding == null || (session.RouteIndex != 0 && !networks.SetEquals(session.Networks)))
                return session.Repairs.Length > 0 ? RouteState.Error : RouteState.Pending;
            session.Tunnel.Address = binding.Source;
            if (missing.Count > 0) return RouteState.Error;
            if (uncertain) return RouteState.Pending;
            return session.Repairs.Length > 0 ? RouteState.Repaired : RouteState.Normal;
        }
    }
}
