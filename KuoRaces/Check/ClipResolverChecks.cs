using KuoRaces.Gestures;
using Meitou.Data.Gameplay.Combat;

/// <summary>KUO 3.1.2: the gestures find each clip by its id, else by its anim name (ClipResolver), so a Kenshi Races that renumbers its
/// clips (0.14.0 moved 200- to 234-KenshiRaces.mod to 400- to 434-) keeps every gesture. Fake techniques, then the overhaul's real
/// kuo-gestures.json against both numberings.</summary>
static class ClipResolverChecks
{
    static CombatTechnique T(string id, string anim) => new() { StringId = id, Name = "Kenshi Races " + anim, AnimName = anim };

    static ClipResolver.Result Run(IEnumerable<ClipSpec?> specs, IReadOnlyList<CombatTechnique> data, string? own, Action? onAll = null)
    {
        var byId = data.GroupBy(t => t.StringId).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        return ClipResolver.Resolve(specs, id => byId.GetValueOrDefault(id), () => { onAll?.Invoke(); return data; }, own);
    }

    public static void Run(Action<bool, string> check, string realFile)
    {
        Console.WriteLine("-- gestures: clips by id, else by anim name");
        const string Kr = "KenshiRaces.mod";
        var victory = new ClipSpec("234-KenshiRaces.mod", "kr_victory", 8.533f);

        int alls = 0;
        var r = Run([victory], [T("234-KenshiRaces.mod", "kr_victory")], Kr, () => alls++);
        check(r.Loaded.Count == 1 && r.ByName == 0 && alls == 0, "the clip at its id: taken by id, the rest of the data never read");

        r = Run([victory], [T("434-KenshiRaces.mod", "kr_victory")], Kr);
        check(r.Loaded.TryGetValue(victory.Technique, out var t) && t.StringId == "434-KenshiRaces.mod" && r.ByName == 1,
            "its id gone, the clip moved (Kenshi Races 0.14.0+): found by name at 434-, keyed by the file's id");

        r = Run([victory], [T("234-KenshiRaces.mod", "kr_wave_one_hand"), T("434-KenshiRaces.mod", "kr_victory")], Kr);
        check(r.Loaded.TryGetValue(victory.Technique, out t) && t.StringId == "434-KenshiRaces.mod" && r.ByName == 1,
            "its id now holds another clip: that one is not taken, the clip is found by name");

        r = Run([victory with { Anim = "KR_Victory" }], [T("434-KenshiRaces.mod", "kr_victory")], Kr);
        check(r.Loaded.Count == 1 && r.ByName == 1, "letter case of the anim name ignored");

        r = Run([victory], [T("900-Other.mod", "kr_victory"), T("434-KenshiRaces.mod", "kr_victory"), T("100-Another.mod", "kr_victory")], Kr);
        check(r.Loaded.TryGetValue(victory.Technique, out t) && t.StringId == "434-KenshiRaces.mod",
            "several techniques with the anim: the one in Kenshi Races' own .mod");

        var two = new[] { T("900-Other.mod", "kr_victory"), T("100-Another.mod", "kr_victory") };
        var a = Run([victory], two, Kr);
        var b = Run([victory], [.. two.Reverse()], Kr);
        check(a.Loaded[victory.Technique].StringId == "100-Another.mod" && b.Loaded[victory.Technique].StringId == "100-Another.mod",
            "none in its own .mod: the lowest id, whatever the load order");

        r = Run([victory], [T("235-KenshiRaces.mod", "kr_wave_one_hand")], Kr);
        check(r.Loaded.Count == 0 && r.ByName == 0, "held neither at its id nor by name: left out");

        r = Run([null, new ClipSpec("", "kr_victory", 1), new ClipSpec("999-KenshiRaces.mod", "", 1)], [T("434-KenshiRaces.mod", "kr_victory"), T("1-x.mod", "")], Kr);
        check(r.Loaded.Count == 0, "no clip, no id, or an id that is gone with no anim name: nothing taken (an empty anim never matches by name)");

        // The overhaul's real file against both numberings: the one it was made for, and the other (clips 200-234 <-> 400-434).
        if (!File.Exists(realFile))
        {
            check(false, $"the overhaul's {GestureFile.FileName} next to the check ({realFile})");
            return;
        }
        var file = GestureFile.Read(File.ReadAllText(realFile));
        var specs = (file.Clips ?? []).Values.ToList();
        static int Number(string id) => int.Parse(id[..id.IndexOf('-')]);
        static string Moved(string id)
        {
            int n = Number(id);
            int m = n is >= 200 and <= 234 ? n + 200 : n is >= 400 and <= 434 ? n - 200 : n;
            return $"{m}{id[id.IndexOf('-')..]}";
        }
        var asMade = specs.Select(s => T(s.Technique, s.Anim)).ToList();
        var other = specs.Select(s => T(Moved(s.Technique), s.Anim)).ToList();
        int moved = specs.Count(s => Moved(s.Technique) != s.Technique);
        var made = Run(specs, asMade, file.KenshiRaces?.File);
        var renumbered = Run(specs, other, file.KenshiRaces?.File);
        check(made.Loaded.Count == specs.Count && made.ByName == 0,
            $"the real file ({specs.Count} clips, made for Kenshi Races {file.KenshiRaces?.Version}) on that numbering: all by id");
        check(moved > 0 && renumbered.Loaded.Count == specs.Count && renumbered.ByName == moved,
            $"the real file on the other numbering (clips 200-234 and 400-434 swapped): all {specs.Count} found, {moved} by name");
        var cat = GestureCatalog.Build(file, s => renumbered.Loaded.ContainsKey(s.Technique));
        check(cat.Dropped.Count == 0 && cat.Clips.Count == specs.Count, "  and the catalog drops none of them");
        check(renumbered.Loaded.All(kv => string.Equals(kv.Value.AnimName, specs.First(s => s.Technique == kv.Key).Anim, StringComparison.OrdinalIgnoreCase)),
            "  every clip resolved to a technique with its own anim name");
    }
}
