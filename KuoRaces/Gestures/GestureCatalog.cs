namespace KuoRaces.Gestures;

/// <summary>One clip the catalog can play: index into <see cref="GestureCatalog.Clips"/>; Seconds is the clip's length (progress runs over
/// it), PlaySeconds the play's (the clip looped up to the design's minimum).</summary>
public sealed record CatalogClip(int Index, string Name, string Technique, string Anim, float Seconds, float PlaySeconds);

public sealed record WeightedClip(CatalogClip Clip, float Weight, int[]? Hours, string? Setting);

public sealed record CatalogContext(Context Context, string Label, float Chance, string? Setting, IReadOnlyList<WeightedClip> Clips, CatalogClip? Bow);

/// <summary>R6: the drill as the loaded data can play it; PlaySeconds the session's length (a whole number of loops of each clip, at least the design's).</summary>
public sealed record CatalogDrill(int[]? Hours, float Chance, int MinSquad, float PlaySeconds, float CooldownHours, IReadOnlyList<WeightedClip> Clips);

/// <summary>R6: an event's clips that play, its radius (metres; 0 = the radius it was posted with), window and share.</summary>
public sealed record CatalogEvent(EventKind Kind, string Label, float RadiusMetres, float WindowSeconds, float Share, IReadOnlyList<WeightedClip> Clips);

/// <summary>R6: a people's clips added in the contexts named; Names the FACTION record names it matches (the gestures part resolves them).</summary>
public sealed record CatalogFlavour(int Index, string Key, string Label, IReadOnlyList<string> Names, IReadOnlySet<Context> Contexts,
    IReadOnlyList<WeightedClip> Clips);

/// <summary>R6: a right-click row and its clip.</summary>
public sealed record CatalogVerb(string Key, string Caption, CatalogClip Clip);

/// <summary>
/// What the gestures file asks for that the loaded data can play: each context with its weighted clips, the clips by index. A clip whose
/// technique is not loaded (Kenshi Races absent, or a clip it no longer has) is dropped, and a context left without clips with it. Empty when
/// nothing resolves: then the gestures part registers nothing. Pure: the resolver says whether a clip plays.
/// </summary>
public sealed class GestureCatalog
{
    public required GestureFile File { get; init; }
    public required GestureRules Rules { get; init; }
    public required IReadOnlyList<CatalogClip> Clips { get; init; }
    public required IReadOnlyDictionary<Context, CatalogContext> Contexts { get; init; }
    public required int Asked { get; init; }
    public required IReadOnlyList<string> Dropped { get; init; }
    public required IReadOnlyList<string> Problems { get; init; }
    /// <summary>R6 parts; null / empty when the file has none or none of their clips plays.</summary>
    public CatalogDrill? Drill { get; init; }
    public IReadOnlyDictionary<EventKind, CatalogEvent> Events { get; init; } = new Dictionary<EventKind, CatalogEvent>();
    public IReadOnlyList<CatalogFlavour> Flavours { get; init; } = [];
    public IReadOnlyList<CatalogVerb> Verbs { get; init; } = [];

    public bool Empty => Contexts.Count == 0;

    /// <summary>The catalog of <paramref name="file"/>; <paramref name="plays"/> answers whether a clip's technique is loaded (the game: the
    /// COMBAT_TECHNIQUE record is there with the clip's anim name; with test vanilla clips every clip plays).</summary>
    public static GestureCatalog Build(GestureFile file, Func<ClipSpec, bool> plays)
    {
        var problems = new List<string>();
        if (file.Format != GestureFile.ExpectedFormat) problems.Add($"format {file.Format ?? "(none)"}, not {GestureFile.ExpectedFormat}");
        var rules = file.Rules ?? new GestureRules(20, 120, 4, 0.2f, 64, 0.5f, 6, 600, ["sitting chair"]);
        if (file.Rules is null) problems.Add("no rules: the defaults are used");
        var clips = new List<CatalogClip>();
        var byName = new Dictionary<string, CatalogClip>(StringComparer.Ordinal);
        var dropped = new List<string>();
        int asked = 0;
        foreach (var (name, spec) in (file.Clips ?? []).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            asked++;
            if (spec is null || spec.Seconds <= 0 || !float.IsFinite(spec.Seconds) || string.IsNullOrEmpty(spec.Technique))
            {
                problems.Add($"clip {name}: no technique or length");
                continue;
            }
            if (!plays(spec))
            {
                dropped.Add(name);
                continue;
            }
            var c = new CatalogClip(clips.Count, name, spec.Technique, spec.Anim, spec.Seconds, PlaySeconds(spec.Seconds, rules.MinPlaySeconds));
            clips.Add(c);
            byName[name] = c;
        }

        var contexts = new Dictionary<Context, CatalogContext>();
        foreach (var spec in file.Contexts ?? [])
        {
            if (Gestures.Contexts.FromKey(spec.Key) is not { } ctx)
            {
                problems.Add($"context {spec.Key}: this KUO does not know it");
                continue;
            }
            var weighted = (spec.Clips ?? []).Where(e => byName.ContainsKey(e.Name) && e.Weight > 0)
                .Select(e => new WeightedClip(byName[e.Name], e.Weight, e.Hours, e.Setting)).ToList();
            if (weighted.Count == 0) continue;
            var bow = spec.Bow is { } b && byName.TryGetValue(b, out var bc) ? bc : null;
            contexts[ctx] = new CatalogContext(ctx, spec.Label ?? spec.Key, Math.Clamp(spec.Chance, 0, 1), spec.Setting, weighted, bow);
        }

        List<WeightedClip> Weighted(IReadOnlyList<ContextClip>? list) =>
            [.. (list ?? []).Where(e => byName.ContainsKey(e.Name) && e.Weight > 0).Select(e => new WeightedClip(byName[e.Name], e.Weight, e.Hours, e.Setting))];

        CatalogDrill? drill = null;
        if (file.Drill is { } d && Weighted(d.Clips) is { Count: > 0 } dc)
            drill = new CatalogDrill(d.Hours, Math.Clamp(d.Chance, 0, 1), Math.Max(2, d.MinSquad), Math.Max(1, d.PlaySeconds), Math.Max(0, d.CooldownHours), dc);

        var events = new Dictionary<EventKind, CatalogEvent>();
        foreach (var e in file.Events ?? [])
        {
            if (Gestures.Contexts.EventFromKey(e.Key) is not { } kind)
            {
                problems.Add($"event {e.Key}: this KUO does not know it");
                continue;
            }
            if (Weighted(e.Clips) is { Count: > 0 } ec)
                events[kind] = new CatalogEvent(kind, e.Label ?? e.Key, Math.Max(0, e.RadiusMetres), Math.Max(1, e.WindowSeconds), Math.Clamp(e.Share, 0, 1), ec);
        }

        var flavours = new List<CatalogFlavour>();
        foreach (var f in file.Flavours ?? [])
        {
            var ctxs = new HashSet<Context>((f.Contexts ?? []).Select(k => Gestures.Contexts.FromKey(k)).OfType<Context>());
            if (Weighted(f.Clips) is { Count: > 0 } fc && ctxs.Count > 0 && f.FactionNames is { Count: > 0 } names)
                flavours.Add(new CatalogFlavour(flavours.Count, f.Key, f.Label ?? f.Key, names, ctxs, fc));
        }

        var verbs = (file.Verbs ?? []).Where(v => !string.IsNullOrEmpty(v.Caption) && byName.ContainsKey(v.Clip))
            .Select(v => new CatalogVerb(v.Key, v.Caption, byName[v.Clip])).ToList();

        return new GestureCatalog
        {
            File = file, Rules = rules, Clips = clips, Contexts = contexts, Asked = asked, Dropped = dropped, Problems = problems,
            Drill = drill, Events = events, Flavours = flavours, Verbs = verbs,
        };
    }

    /// <summary>A play's length: the clip once, or looped a whole number of times up to at least <paramref name="minimum"/> (as gestures.py).</summary>
    public static float PlaySeconds(float seconds, float minimum) =>
        seconds <= 0 ? 0 : seconds * Math.Max(1, (int)MathF.Ceiling(minimum / seconds - 1e-6f));

    /// <summary>The multiplier of a frequency setting ("Off", "Rare", "Normal", "Lively"); Normal's when unknown.</summary>
    public float FrequencyOf(string? setting)
    {
        var f = File.Frequency ?? [];
        string key = (setting ?? "normal").ToLowerInvariant();
        return f.TryGetValue(key, out float v) ? v : f.GetValueOrDefault("normal", 1f);
    }
}
