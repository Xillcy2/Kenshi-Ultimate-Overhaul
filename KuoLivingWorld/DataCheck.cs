namespace KuoLivingWorld;

/// <summary>
/// (3.1.1) The data files of the session checked against what Kenshi Ultimate Overhaul is built on (a Discord report 2026-11-27: the game
/// stuttered for seconds and crashed after half an hour with the original Kenshi Kaizo enabled beside Kaizo Expanded; smooth once it was
/// gone). Steam subscribes a KUO player to the original Kaizo: KUO requires the UWE - Kaizo Compatibility Patch, and the patch lists the
/// original Kaizo as its own requirement. The two Kaizos share 6,378 record ids; whichever loads later undoes the other's version of them, and
/// the original brings back the Dust Lords and ~1,000 records Kaizo Expanded removed (MeitouClient Notes/kaizo-expanded/report.md).
/// A data mod has no manifest, so the launcher's `incompatible` cannot say it: KUO's code says it, as a game message at every new game and
/// load, and in log.txt. Pure (the offline check drives it); <see cref="KuoLivingWorldMod"/> runs it on <c>GameDatabase.Files</c>.
/// </summary>
public static class DataCheck
{
    public const string Kaizo = "Kaizo.mod", KaizoExpanded = "Kaizo Expanded.mod", Uwe = "Universal Wasteland Expansion.mod",
        Patch = "UWE - Kaizo Compatibility Patch.mod";

    /// <summary>What KUO needs above it, in the order its README gives.</summary>
    static readonly string[] Required = [KaizoExpanded, Uwe, Patch];

    /// <summary>The warnings of this session (set by <see cref="KuoLivingWorldMod"/>, posted at every world's start).</summary>
    internal static IReadOnlyList<string> Warnings { get; set; } = [];

    /// <summary>The player closed the warning panel this session (ChronicleWindow).</summary>
    internal static volatile bool Hidden;

    /// <summary>
    /// The problems of a session's data files (<paramref name="files"/>, in load order, file names), with <paramref name="own"/> the file name
    /// of KUO's own .mod (null when unknown: no order check). Plain sentences for the player, at most one per problem.
    /// </summary>
    public static List<string> Problems(IReadOnlyList<string> files, string? own)
    {
        var names = files.Select(f => Path.GetFileName(f)).ToList();
        int Index(string name) => names.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        bool kaizo = Index(Kaizo) >= 0, expanded = Index(KaizoExpanded) >= 0;
        var problems = new List<string>();
        if (kaizo && expanded)
        {
            problems.Add("Kenshi Ultimate Overhaul: the original Kenshi Kaizo (Kaizo.mod) is enabled beside Kaizo Expanded, which replaces it. "
                + "Together they make the game stutter and crash. Disable Kaizo in the launcher or unsubscribe from it on Steam "
                + "(Steam subscribes you to it because the UWE - Kaizo Compatibility Patch lists it).");
        }
        else if (kaizo)
        {
            problems.Add("Kenshi Ultimate Overhaul needs Kaizo Expanded instead of the original Kenshi Kaizo (since KUO 3.0): "
                + "subscribe to Kaizo Expanded and disable Kaizo.");
        }

        var missing = Required.Append(WarBanners.File).Where(r => Index(r) < 0 && !(r == KaizoExpanded && kaizo)).ToList();     // (3.21.0) the banners
        if (missing.Count > 0)
            problems.Add($"Kenshi Ultimate Overhaul needs {Join(missing)}, which {(missing.Count == 1 ? "is" : "are")} not enabled.");

        int self = own is null ? -1 : Index(Path.GetFileName(own));
        if (self >= 0)
        {
            var below = Required.Where(r => Index(r) > self).ToList();
            if (below.Count > 0)
                problems.Add($"Kenshi Ultimate Overhaul must load after {Join(below)}: put it below {(below.Count == 1 ? "it" : "them")} "
                    + "in the launcher (Arrange does it), or best at the end of your list.");
        }
        // (3.21.0) the banner mod was saved over the base game's towns: after the big mods it puts old town names and shops back
        int banners = Index(WarBanners.File);
        var above = new[] { KaizoExpanded, Uwe }.Where(r => Index(r) >= 0 && Index(r) < banners).ToList();
        if (above.Count > 0)
            problems.Add($"{Join([WarBanners.File])} must load before {Join(above)}: put it above {(above.Count == 1 ? "it" : "them")} in the launcher. "
                + "Below, some towns get their old names back and lose shops.");
        // (KUO Standalone) both editions enabled: only one of the two code mods runs, and it may be this one
        if (Index("KUO Standalone.mod") >= 0)
            problems.Add("Kenshi Ultimate Overhaul and KUO Standalone are both enabled. Use only one: this one with Universal Wasteland Expansion, "
                + "or KUO Standalone with the base game.");
        return problems;
    }

    /// <summary>(KUO Standalone) The problems for another edition (its facts' `edition` block; null: the normal KUO's check above). Only the first
    /// conflict shows (one panel, one answer); then any missing requirements, in the edition's name.</summary>
    internal static List<string> Problems(IReadOnlyList<string> files, string? own, EditionFact? edition)
    {
        if (edition is null) return Problems(files, own);
        var names = files.Select(f => Path.GetFileName(f)).ToList();
        bool Has(string name) => names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        var problems = new List<string>();
        if (edition.Conflicts.FirstOrDefault(c => Has(c.File)) is { } clash) problems.Add(clash.Say);
        var missing = edition.Required.Where(r => !Has(r)).ToList();
        if (missing.Count > 0) problems.Add($"{edition.Name} needs {Join(missing)}, which {(missing.Count == 1 ? "is" : "are")} not enabled.");
        return problems;
    }

    /// <summary>(KUO Standalone) The session's warnings: the edition's check once its facts are read; without readable facts the normal KUO's check, but
    /// only when our .mod is Kenshi Ultimate Overhaul.mod or unknown, as in 3.3.0 (another edition would otherwise tell the player it needs UWE).</summary>
    internal static List<string> Session(IReadOnlyList<string> files, string? own, bool factsRead, EditionFact? edition)
    {
        if (factsRead) return Problems(files, own, edition);
        return own is null || string.Equals(own, "Kenshi Ultimate Overhaul.mod", StringComparison.OrdinalIgnoreCase) ? Problems(files, own) : [];
    }

    static string Join(List<string> files)
    {
        // the banner mod's file is called only "Banner": the player needs the name on its page
        var names = files.Select(f => f == WarBanners.File ? "Sashimono: Banners of the Wasteland (Banner)" : Path.GetFileNameWithoutExtension(f)).ToList();
        return names.Count switch
        {
            1 => names[0],
            2 => $"{names[0]} and {names[1]}",
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
    }
}
