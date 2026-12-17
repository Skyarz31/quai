using System;
using System.Globalization;

namespace Quai.Core;

public static class Format
{
    private static readonly string[] Units = { "o", "Ko", "Mo", "Go", "To", "Po" };

    public static string Size(long bytes)
    {
        if (bytes < 0) return "";
        if (bytes < 1024) return bytes.ToString(CultureInfo.CurrentCulture) + " o";
        double v = bytes; int u = 0;
        while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        string f = v >= 100 ? "0" : v >= 10 ? "0.#" : "0.##";
        return v.ToString(f, CultureInfo.CurrentCulture) + " " + Units[u];
    }

    public static string Date(DateTime d) => d == default ? "" : d.ToString("g", CultureInfo.CurrentCulture);

    public static string Count(int n, string one, string many) => n.ToString(CultureInfo.CurrentCulture) + " " + (n <= 1 ? one : many);
}
