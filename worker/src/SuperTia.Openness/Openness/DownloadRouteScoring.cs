using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperTia.Openness.Openness;

/// <summary>Pure route ranking: prefer the PG/PC adapter sharing an IPv4 /24 with the CPU it
/// must reach (separates the PLCSIM virtual adapter from WLAN/VPN on a multi-NIC PC). The
/// mask is an assumption (addresses carry no mask) and only ever RANKS — never rejects.</summary>
public static class DownloadRouteScoring
{
    public static bool SameIpv4Subnet24(string a, string b)
    {
        var left = a.Split('.');
        var right = b.Split('.');
        if (left.Length != 4 || right.Length != 4) return false;
        return left[0] == right[0] && left[1] == right[1] && left[2] == right[2];
    }

    public static int ScoreRoute(IReadOnlyList<string> pcAddresses, IReadOnlyList<string> targetAddresses)
        => pcAddresses.Any(p => targetAddresses.Any(t => SameIpv4Subnet24(p, t))) ? 2 : 0;
}
