using Meitou.Data.Gameplay.Combat;

namespace KuoRaces.Gestures;

/// <summary>
/// Finds the technique each clip of kuo-gestures.json plays (KUO 3.1.2). The file names a clip by a Kenshi Races record id and its anim name,
/// but Kenshi Races numbers its clips itself and has renumbered them: 0.14.0 moved its clips 200- to 234-KenshiRaces.mod to 400- to 434-, off
/// the records of its introducer. So the id is tried first and kept only when it holds a technique with the clip's anim name; otherwise the
/// clip is found by its anim name among every loaded technique (letter case ignored; when several hold it, the one in the file's own .mod,
/// then the lowest id, so the pick never depends on load order). A clip held under neither is left out (the catalog drops it).
/// </summary>
public static class ClipResolver
{
    /// <summary>The techniques found, keyed by the id the file names (the catalog looks clips up by it), and how many were found by name.</summary>
    public sealed record Result(IReadOnlyDictionary<string, CombatTechnique> Loaded, int ByName);

    /// <param name="specs">The file's clips.</param>
    /// <param name="byId">The technique with this record id, or null when the loaded data has no technique there.</param>
    /// <param name="all">Every loaded technique; read only when a clip is not where its id says.</param>
    /// <param name="ownFile">The .mod the clips come from (kenshi_races.file, e.g. KenshiRaces.mod): preferred when several techniques
    /// share an anim name.</param>
    public static Result Resolve(IEnumerable<ClipSpec?> specs, Func<string, CombatTechnique?> byId, Func<IEnumerable<CombatTechnique>> all,
        string? ownFile)
    {
        var loaded = new Dictionary<string, CombatTechnique>(StringComparer.Ordinal);
        Dictionary<string, CombatTechnique>? byAnim = null;
        int byName = 0;
        foreach (var spec in specs)
        {
            if (spec is null || string.IsNullOrEmpty(spec.Technique)) continue;
            if (byId(spec.Technique) is { } t && string.Equals(t.AnimName, spec.Anim, StringComparison.OrdinalIgnoreCase))
            {
                loaded[spec.Technique] = t;
                continue;
            }
            if (string.IsNullOrEmpty(spec.Anim)) continue;
            byAnim ??= Index(all(), ownFile);
            if (byAnim.TryGetValue(spec.Anim, out var found))
            {
                loaded[spec.Technique] = found;
                byName++;
            }
        }
        return new Result(loaded, byName);
    }

    static Dictionary<string, CombatTechnique> Index(IEnumerable<CombatTechnique> all, string? ownFile)
    {
        string? suffix = string.IsNullOrEmpty(ownFile) ? null : "-" + ownFile;
        var index = new Dictionary<string, CombatTechnique>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in all)
        {
            if (string.IsNullOrEmpty(t.AnimName)) continue;
            if (!index.TryGetValue(t.AnimName, out var have) || Better(t, have, suffix)) index[t.AnimName] = t;
        }
        return index;
    }

    static bool Better(CombatTechnique a, CombatTechnique b, string? suffix)
    {
        bool ownA = suffix is not null && a.StringId.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        bool ownB = suffix is not null && b.StringId.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        if (ownA != ownB) return ownA;
        return string.CompareOrdinal(a.StringId, b.StringId) < 0;
    }
}
