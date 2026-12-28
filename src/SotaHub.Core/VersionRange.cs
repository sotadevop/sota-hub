namespace SotaHub.Core;

/// <summary>
/// The version rules in a Fabric mod, for example "~26.3" or ">=0.19.5". They work the way Fabric's own
/// VersionPredicateParser reads them: https://wiki.fabricmc.net/documentation:fabric_mod_json_spec
/// </summary>
internal static class VersionRange
{
    // The longer ones come first, otherwise ">=" would be read as ">".
    private static readonly string[] Operators = [">=", "<=", ">", "<", "=", "~", "^"];

    /// <summary>Null when a version is written in a way that can't be compared, such as the snapshot 26w14a.</summary>
    public static bool? Allows(IEnumerable<string> ranges, string version)
    {
        // Several entries mean that one of them has to fit.
        bool? result = false;
        foreach (var range in ranges)
        {
            switch (Allows(range, version))
            {
                case true: return true;
                case null: result = null; break;
            }
        }

        return result;
    }

    public static bool? Allows(string range, string version)
    {
        // The parts of one entry all have to fit, for example ">=1.0 <2.0".
        bool? result = true;
        foreach (var part in range.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (AllowsPart(part, version))
            {
                case false: return false;
                case null: result = null; break;
            }
        }

        return result;
    }

    /// <summary>For people: "26.3" or "0.19.5 or newer". Empty when every version is fine.</summary>
    public static string Describe(IEnumerable<string> ranges) => string.Join(" or ", ranges.Where(r => r != "*").Select(r => r switch
    {
        _ when r.Contains(' ') => r,
        ['>', '=', .. var version] => $"{version} or newer",
        ['~' or '^' or '=', .. var version] => version,
        _ => r,
    }));

    private static bool? AllowsPart(string part, string version)
    {
        if (part == "*") return true;
        var sign = Operators.FirstOrDefault(o => part.StartsWith(o, StringComparison.Ordinal)) ?? "";
        var text = part[sign.Length..];

        var pieces = text.Split('.');
        var wildcard = Array.FindIndex(pieces, p => p is "x" or "X" or "*");
        if (wildcard > 0)
        {
            // 1.x means the same as ^1-, and 1.2.x the same as ~1.2-.
            text = string.Join('.', pieces[..wildcard]) + "-";
            sign = wildcard switch { 1 => "^", 2 => "~", _ => "x" };
        }

        // "26.3-" stands for the very first test version of 26.3.
        if (AppVersion.TryParse(text.EndsWith('-') ? text + "0" : text) is not { } wanted || AppVersion.TryParse(version) is not { } actual)
        {
            return text == version && sign is not (">" or "<") ? true : null;
        }

        var order = actual.CompareWithoutBuild(wanted);
        return sign switch
        {
            ">=" => order >= 0,
            "<=" => order <= 0,
            ">" => order > 0,
            "<" => order < 0,
            "^" => order >= 0 && actual.StartsLike(wanted, 1),
            "~" => order >= 0 && actual.StartsLike(wanted, 2),
            "x" => order >= 0 && actual.StartsLike(wanted, wildcard),
            _ => order == 0,
        };
    }
}
