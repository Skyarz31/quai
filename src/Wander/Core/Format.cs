using System;
using System.Globalization;

namespace Wander.Core;

public static class Format
{
    private static string[] Units => new[] { Tr("B"), Tr("KB"), Tr("MB"), Tr("GB"), Tr("TB"), Tr("PB") };

    public static string Size(long bytes)
    {
        if (bytes < 0) return "";
        if (bytes < 1024) return bytes.ToString(CultureInfo.CurrentCulture) + " " + Tr("B");
        double v = bytes; int u = 0;
        while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        string f = v >= 100 ? "0" : v >= 10 ? "0.#" : "0.##";
        return v.ToString(f, CultureInfo.CurrentCulture) + " " + Units[u];
    }

    /// <summary>"12 s", "3 min 05 s", "1 h 20 min" — short and without a unit table, from a number of seconds.</summary>
    public static string Duration(double seconds)
    {
        int s = (int)Math.Ceiling(Math.Max(0, seconds));
        if (s < 60) return s + " " + Tr("s");
        if (s < 3600) return $"{s / 60} {Tr("min")} {s % 60:00} {Tr("s")}";
        return $"{s / 3600} {Tr("h")} {s % 3600 / 60:00} {Tr("min")}";
    }

    public static string Date(DateTime d) => d == default ? "" : d.ToString("g", CultureInfo.CurrentCulture);

    public static string Count(int n, string one, string many) => n.ToString(CultureInfo.CurrentCulture) + " " + Tr(n <= 1 ? one : many);
}
