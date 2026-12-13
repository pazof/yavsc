using System.Text.RegularExpressions;

namespace Yavsc.Abstract.Updates;
#nullable enable

/// <summary>Compares the SemVer subset used by PostIt release tags.</summary>
public sealed partial class ApplicationSemanticVersion : IComparable<ApplicationSemanticVersion>
{
    private ApplicationSemanticVersion(int major, int minor, int patch, string[] prerelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = prerelease;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public IReadOnlyList<string> Prerelease { get; }
    public bool IsPrerelease => Prerelease.Count > 0;

    public static bool TryParse(string? value, out ApplicationSemanticVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var match = Pattern().Match(value.Trim());
        if (!match.Success
            || !int.TryParse(match.Groups["major"].Value, out var major)
            || !int.TryParse(match.Groups["minor"].Value, out var minor)
            || !int.TryParse(match.Groups["patch"].Value, out var patch))
            return false;

        var prerelease = match.Groups["prerelease"].Success
            ? match.Groups["prerelease"].Value.Split('.')
            : [];
        version = new ApplicationSemanticVersion(major, minor, patch, prerelease);
        return true;
    }

    public int CompareTo(ApplicationSemanticVersion? other)
    {
        if (other is null) return 1;
        var comparison = Major.CompareTo(other.Major);
        if (comparison != 0) return comparison;
        comparison = Minor.CompareTo(other.Minor);
        if (comparison != 0) return comparison;
        comparison = Patch.CompareTo(other.Patch);
        if (comparison != 0) return comparison;
        if (!IsPrerelease && !other.IsPrerelease) return 0;
        if (!IsPrerelease) return 1;
        if (!other.IsPrerelease) return -1;

        for (var index = 0; index < Math.Min(Prerelease.Count, other.Prerelease.Count); index++)
        {
            var left = Prerelease[index];
            var right = other.Prerelease[index];
            var leftNumeric = int.TryParse(left, out var leftNumber);
            var rightNumeric = int.TryParse(right, out var rightNumber);
            comparison = (leftNumeric, rightNumeric) switch
            {
                (true, true) => leftNumber.CompareTo(rightNumber),
                (true, false) => -1,
                (false, true) => 1,
                _ => CompareTextIdentifiers(left, right)
            };
            if (comparison != 0) return comparison;
        }

        return Prerelease.Count.CompareTo(other.Prerelease.Count);
    }

    private static int CompareTextIdentifiers(string left, string right)
    {
        if (TrySplitTrailingNumber(left, out var leftPrefix, out var leftNumber)
            && TrySplitTrailingNumber(right, out var rightPrefix, out var rightNumber)
            && string.Equals(leftPrefix, rightPrefix, StringComparison.Ordinal))
            return leftNumber.CompareTo(rightNumber);

        return string.Compare(left, right, StringComparison.Ordinal);
    }

    private static bool TrySplitTrailingNumber(string value, out string prefix, out int number)
    {
        var digit = value.Length;
        while (digit > 0 && char.IsDigit(value[digit - 1]))
            digit--;
        prefix = value[..digit];
        number = 0;
        return digit > 0 && digit < value.Length
            && int.TryParse(value[digit..], out number);
    }

    [GeneratedRegex(@"^(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)(?:-(?<prerelease>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$")]
    private static partial Regex Pattern();
}
