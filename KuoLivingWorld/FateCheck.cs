namespace KuoLivingWorld;

/// <summary>(KUO Standalone) Other mods that also decide the fate of our towns: replacement towns on their records that aren't in our tables. It
/// compares the game's data with ours, so it needs no list of mods. One log line; nothing is changed.</summary>
static class FateCheck
{
    /// <summary>The line to log, or null. <paramref name="listed"/>: the replacement towns (<c>override town</c>) the game's data lists for a town record.</summary>
    internal static string? Line(Facts facts, Func<string, IEnumerable<string>> listed)
    {
        var byMod = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var t in facts.File.Towns)
        {
            if (!facts.Holdings.TryGetValue(t.Town, out var ours)) continue;
            foreach (var id in listed(t.Town))
            {
                if (ours.ContainsKey(id)) continue;
                string mod = id[(id.IndexOf('-') + 1)..];      // "<number>-<file>": the file in full, hyphens and all
                if (!byMod.TryGetValue(mod, out var towns)) byMod[mod] = towns = new(StringComparer.Ordinal);
                towns.Add(t.Name);
            }
        }
        return byMod.Count == 0 ? null
            : "other mods also decide the fate of these towns: " + string.Join("; ", byMod.Select(m => $"{m.Key} ({string.Join(", ", m.Value)})"));
    }
}
