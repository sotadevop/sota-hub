using System.Globalization;

namespace SotaHub.Core;

/// <summary>
/// A release version such as v1.2.3 or 1.3.0-beta.2, ordered the way Semantic Versioning orders them. One addition:
/// of two that are otherwise equal, 3.4.3+port.2 is newer than 3.4.3+port.1, because mods that someone else ports count that way.
/// </summary>
public sealed class AppVersion : IComparable<AppVersion>
{
    private readonly int[] _numbers;
    private readonly string[] _pre;
    private readonly string[] _build;

    private AppVersion(string text, int[] numbers, string[] pre, string[] build)
    {
        Text = text;
        _numbers = numbers;
        _pre = pre;
        _build = build;
    }

    /// <summary>The version without a leading "v".</summary>
    public string Text { get; }

    public static AppVersion? TryParse(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var text = tag.Trim();
        if (text[0] is 'v' or 'V') text = text[1..];

        var halves = text.Split('+', 2);
        var parts = halves[0].Split('-', 2);
        var numberTexts = parts[0].Split('.');
        if (numberTexts.Length is < 1 or > 4) return null;

        var numbers = new int[4];
        for (var i = 0; i < numberTexts.Length; i++)
        {
            if (!int.TryParse(numberTexts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return null;
        }

        var pre = parts.Length == 2 ? parts[1].Split('.') : [];
        var build = halves.Length == 2 ? halves[1].Split('.') : [];
        return pre.Any(string.IsNullOrEmpty) ? null : new AppVersion(text, numbers, pre, build);
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null) return 1;
        var byRelease = CompareWithoutBuild(other);
        return byRelease != 0 ? byRelease : CompareParts(_build, other._build);
    }

    /// <summary>Leaves out what follows a "+", as Semantic Versioning and Fabric do.</summary>
    internal int CompareWithoutBuild(AppVersion other)
    {
        for (var i = 0; i < _numbers.Length; i++)
        {
            var byNumber = _numbers[i].CompareTo(other._numbers[i]);
            if (byNumber != 0) return byNumber;
        }

        // 1.3.0-beta.1 comes before the finished 1.3.0.
        if (_pre.Length == 0 || other._pre.Length == 0) return other._pre.Length.CompareTo(_pre.Length);
        return CompareParts(_pre, other._pre);
    }

    /// <summary>Whether the first numbers are the same, for example 26.3 and 26.3.1 for a count of 2.</summary>
    internal bool StartsLike(AppVersion other, int count) => _numbers.Take(count).SequenceEqual(other._numbers.Take(count));

    private static int CompareParts(string[] one, string[] two)
    {
        for (var i = 0; i < Math.Min(one.Length, two.Length); i++)
        {
            var leftIsNumber = int.TryParse(one[i], NumberStyles.None, CultureInfo.InvariantCulture, out var left);
            var rightIsNumber = int.TryParse(two[i], NumberStyles.None, CultureInfo.InvariantCulture, out var right);
            var byPart = (leftIsNumber, rightIsNumber) switch
            {
                (true, true) => left.CompareTo(right),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(one[i], two[i]),
            };
            if (byPart != 0) return byPart;
        }

        return one.Length.CompareTo(two.Length);
    }

    public override string ToString() => Text;
}
