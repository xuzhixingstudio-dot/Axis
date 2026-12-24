namespace UniHub.Core.Updates;

internal sealed class UpdateVersion(string[] core, string[] preview) : IComparable<UpdateVersion>
{
    readonly string[] numbers = core, prerelease = preview;

    static bool Numeric(string s) => s.All(char.IsAsciiDigit);
    static bool Number(string s) => s.Length > 0 && (s.Length == 1 || s[0] != '0') && Numeric(s);
    static bool Identifier(string s) => s.Length > 0 && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public static UpdateVersion? Parse(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return null;
        var parts = (tag.StartsWith('v') ? tag[1..] : tag).Split('+', 2);
        if (parts.Length == 2 && !parts[1].Split('.').All(Identifier)) return null;
        var version = parts[0].Split('-', 2);
        var core = version[0].Split('.');
        if (core.Length != 3 || !core.All(Number)) return null;
        string[] preview = version.Length == 2 ? version[1].Split('.') : [];
        return preview.All(s => Identifier(s) && (!Numeric(s) || Number(s))) ? new(core, preview) : null;
    }

    // Numeric identifiers have no size limit. Leading zeros were rejected when parsing.
    static int Compare(string a, string b)
    {
        if (Numeric(a) != Numeric(b)) return Numeric(a) ? -1 : 1;
        if (Numeric(a) && a.Length != b.Length) return a.Length.CompareTo(b.Length);
        return string.CompareOrdinal(a, b);
    }

    public int CompareTo(UpdateVersion? other)
    {
        if (other == null) return 1;
        for (int i = 0; i < 3; i++)
            if (Compare(numbers[i], other.numbers[i]) is var diff && diff != 0) return diff;
        if (prerelease.Length == 0 || other.prerelease.Length == 0)
            return other.prerelease.Length.CompareTo(prerelease.Length);
        for (int i = 0; i < Math.Min(prerelease.Length, other.prerelease.Length); i++)
            if (Compare(prerelease[i], other.prerelease[i]) is var diff && diff != 0) return diff;
        return prerelease.Length.CompareTo(other.prerelease.Length);
    }
}
