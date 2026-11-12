using System.Text.RegularExpressions;

namespace Sae.Screening.Core.Ports;

/// <summary>
/// Safe SharePoint paths and names. A folder or file name never contains a path separator or a dot segment, so a
/// file name from a Monday item ("../../Other Site/x.docx") or a site name with "/" (an erf or portion number)
/// cannot reach another folder; a path with "." or ".." segments is refused before any check or call.
/// </summary>
public static partial class SharePointPaths
{
    [GeneratedRegex(@"[\\/:*?""<>|#%\x00-\x1f]")] private static partial Regex Forbidden();

    public static string SafeName(string? name)
    {
        var s = Forbidden().Replace(name ?? "", "-").Trim().Trim('.').Trim();
        return s.Length == 0 ? "unnamed" : s;
    }

    /// <summary>The path without leading or trailing slashes; throws on "." or ".." segments or empty segments.</summary>
    public static string Checked(string path)
    {
        var p = (path ?? "").Replace('\\', '/').Trim('/');
        if (p.Split('/').Any(seg => seg is "." or ".." || seg.Length == 0 || seg.Trim().Length == 0))
            throw new ArgumentException($"unsafe SharePoint path: {path}");
        return p;
    }

    public static bool IsSafe(string path)
    {
        try { Checked(path); return true; } catch (ArgumentException) { return false; }
    }
}
