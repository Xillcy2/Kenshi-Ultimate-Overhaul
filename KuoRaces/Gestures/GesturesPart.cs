using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Combat;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Combat;

namespace KuoRaces.Gestures;

/// <summary>
/// The gestures part of KUO's code (plan kuo-races-R2-plan.md), started by the KUO Kenshi Races add-on (KUO 3.1.0; KUO alone never starts it,
/// and its context is the add-on's: its folder, its systems, its menu rows): reads kuo-gestures.json, resolves each clip to the
/// Kenshi Races technique the loaded data holds, by its id or else by its anim name (<see cref="ClipResolver"/>; dropping a clip it does
/// not hold), finds the races on the human skeletons (their
/// <c>animation files</c> list Kenshi Races' file), and registers one system per world and one combat-move source. Without Kenshi Races
/// nothing resolves and nothing is registered: one log line says so. A broken file is an error line; the rest of KUO runs.
/// </summary>
public sealed class GesturesPart : IMod
{
    public void Initialize(ModContext c)
    {
        string path = Path.Combine(c.Folder, GestureFile.FileName);
        if (!File.Exists(path))
        {
            c.LogError($"gestures: off ({GestureFile.FileName} is not in the mod folder)");
            return;
        }
        GestureFile file;
        try { file = GestureFile.Read(File.ReadAllText(path)); }
        catch (Exception e)
        {
            c.LogError($"gestures: off ({GestureFile.FileName} unreadable: {e.Message})");
            return;
        }

        // By id first, then by anim name (Kenshi Races renumbers its clips: ClipResolver).
        var resolved = ClipResolver.Resolve((file.Clips ?? []).Values,
            id => c.Data.Find(id) is { Type: FcsRecordType.CombatTechnique } rec ? CombatTechnique.From(rec) : null,
            () => c.Data.OfType(FcsRecordType.CombatTechnique).Select(CombatTechnique.From),
            file.KenshiRaces?.File);
        var loaded = resolved.Loaded;
        var vanillaNames = (file.Test?.VanillaClips ?? []).Where(n => !string.IsNullOrEmpty(n)).ToArray();
        bool vanilla = loaded.Count == 0 && vanillaNames.Length > 0;

        var catalog = GestureCatalog.Build(file, spec => vanilla || loaded.ContainsKey(spec.Technique));
        foreach (var p in catalog.Problems) c.LogError($"gestures: {p}");
        if (catalog.Empty)
        {
            c.Log(loaded.Count == 0 ? "gestures: off, Kenshi Races is not loaded" : "gestures: off, no context has a clip that plays");
            return;
        }

        var techniques = catalog.Clips.Select(cl => vanilla ? null : loaded.GetValueOrDefault(cl.Technique)).ToArray();
        var names = catalog.Clips.Select((cl, i) => vanilla ? vanillaNames[i % vanillaNames.Length] : null).ToArray();
        string animationFile = file.AnimationFile ?? "40-KenshiRaces.mod";
        var races = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in c.Data.OfType(FcsRecordType.Race))
            if (vanilla || r.GetReferences("animation files").Any(x => x.TargetStringId == animationFile))
                races.Add(r.StringId);

        // R6: the peoples' factions by their FACTION record's name (positions in the world's faction list), and every faction by string id
        var factionIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var flavourOf = new Dictionary<int, int>();
        var factions = c.Population.Factions;
        for (int i = 0; i < factions.Count; i++) factionIndex.TryAdd(factions[i].Id, i);
        var flavourNotes = new List<string>();
        foreach (var fl in catalog.Flavours)
        {
            var hits = Enumerable.Range(0, factions.Count).Where(i => fl.Names.Contains(factions[i].Name)).ToList();
            foreach (int i in hits) flavourOf.TryAdd(i, fl.Index);
            flavourNotes.Add($"{fl.Key} {hits.Count}");
        }

        GestureSource.Measure = file.Test is { LogEverySeconds: > 0 };
        var purpose = c.RngPurpose;
        c.AddSystem("kuo gestures", b => new GestureSystem(catalog, techniques, names, races, b.Find<CombatSystem>(),
            b.Find<Meitou.Simulation.Movement.AnimationSystem>()?.Library, purpose, c, flavourOf, factionIndex), SystemAnchor.End);
        c.AddCombatMove(GestureSource.Answer);
        GestureEvents.Listening = true;
        if (catalog.Verbs.Count > 0) c.AddUi(new GestureMenu(catalog.Verbs));
        string what = vanilla ? $"TEST: {vanillaNames.Length} vanilla clips stand in for Kenshi Races'" : $"Kenshi Races {file.KenshiRaces?.Version ?? "?"}";
        if (!vanilla && resolved.ByName > 0) what += $"; {resolved.ByName} found by name, not at the number the file gives";
        c.Log($"gestures: on, {catalog.Clips.Count} of {catalog.Asked} clips ({what}), {catalog.Contexts.Count} contexts, {races.Count} races on " +
              $"the human skeletons{(catalog.Dropped.Count > 0 ? $"; not loaded: {string.Join(", ", catalog.Dropped)}" : "")}" +
              $"{(file.Test is not null ? "; TEST settings in the file" : "")}; R6: drill {(catalog.Drill is { } d ? d.Clips.Count + " clips" : "off")}, " +
              $"events {string.Join("/", catalog.Events.Keys.Select(Contexts.EventKey))}, flavour factions {string.Join(", ", flavourNotes)}, " +
              $"{catalog.Verbs.Count} verbs");
    }
}
