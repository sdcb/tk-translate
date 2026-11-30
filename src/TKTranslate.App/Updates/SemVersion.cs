using System.Globalization;
using System.Reflection;

namespace TKTranslate.Updates;

/// <summary>
/// A release version: <c>X.Y.Z</c> or <c>X.Y.Z-preview.N</c> (the tag formats CI accepts). A release is newer than the
/// previews of the same number.
/// </summary>
public readonly record struct SemVersion(int Major, int Minor, int Patch, int? Preview) : IComparable<SemVersion>
{
    public bool IsPreview => Preview is not null;

    public static bool TryParse(string? text, out SemVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
        {
            s = s[1..];
        }
        var plus = s.IndexOf('+');
        if (plus >= 0)
        {
            s = s[..plus];
        }
        int? preview = null;
        var dash = s.IndexOf('-');
        if (dash >= 0)
        {
            var suffix = s[(dash + 1)..];
            s = s[..dash];
            const string prefix = "preview.";
            if (!suffix.StartsWith(prefix, StringComparison.Ordinal) ||
                !int.TryParse(suffix.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            {
                return false;
            }
            preview = n;
        }
        var parts = s.Split('.');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }
        version = new SemVersion(major, minor, patch, preview);
        return true;
    }

    public int CompareTo(SemVersion other)
    {
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0)
        {
            return c;
        }
        return (Preview, other.Preview) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            ({ } a, { } b) => a.CompareTo(b),
        };
    }

    public static bool operator >(SemVersion a, SemVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(SemVersion a, SemVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(SemVersion a, SemVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(SemVersion a, SemVersion b) => a.CompareTo(b) <= 0;

    public override string ToString() => Preview is { } p ? $"{Major}.{Minor}.{Patch}-preview.{p}" : $"{Major}.{Minor}.{Patch}";
}

/// <summary>The version of this build: CI passes <c>-p:Version=X.Y.Z</c>; a local build is 0.0.0 (it never updates).</summary>
public static class AppVersion
{
    public static string Text { get; } = Read();

    /// <summary>Null for a development build (no release version).</summary>
    public static SemVersion? Current => SemVersion.TryParse(Text, out var v) && v != default ? v : null;

    private static string Read()
    {
        // For trying the update flow with a local build: TKTRANSLATE_VERSION=0.0.1 makes it act as that release.
        if (Environment.GetEnvironmentVariable("TKTRANSLATE_VERSION") is { Length: > 0 } overridden)
        {
            return overridden;
        }
        var informational = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(informational))
        {
            return "0.0.0";
        }
        var plus = informational.IndexOf('+');
        return plus >= 0 ? informational[..plus] : informational;
    }
}
