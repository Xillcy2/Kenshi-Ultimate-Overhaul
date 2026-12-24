using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Modding;
using Meitou.Simulation.Population;

namespace KuoMyFaction;

/// <summary>(KUO 3.13.5) The race and gear of the people your power makes from now on: its garrisons, bar squads and town people, and the
/// armies, patrols and caravans it sends out. A player asked to choose both for conquered towns and for armies.
/// <para><b>Race</b> goes through Meitou's own spawn hook (<see cref="ISpawnCustomizer"/>, <see cref="SpawnOptions.RaceOverrides"/>): every
/// person of the faction who is not unique, not an animal and not a slave is made of one of the chosen races.</para>
/// <para><b>Gear</b>: a person's worn clothing, armour and weapons all come from the look the game rolls from a CHARACTER record. For a fighter
/// (NPC class military or law enforcement) the look is rolled from a gear template instead of the person's own record: a copy of a base-game
/// soldier (samurai, paladin, Shek warrior and so on) whose colour record is the faction's, so the armour wears the faction's colours. The person
/// keeps their own record, so their name, stats, skills, role, AI, inventory and money stay as before; only what they wear and wield changes.
/// The race of a regeared person is the race their own record would have rolled (or the chosen race), never the template's.</para>
/// <para>A fighter made as one of a town's own people (a squad its town or faction houses or keeps in its bar: <c>residents</c>, <c>bar squads</c>
/// and their housemates) takes the town gear; one made for anything else (an army, a raid, a patrol or caravan on the road) takes the army gear.
/// (The engine gives a roaming platoon its home town's index too, so the town index alone cannot tell them apart.)</para>
/// <para>Only people made after a choice change. People already in the world keep what they have (a town's saved people stay until they are
/// replaced).</para></summary>
internal static class Loadouts {
    /// <summary>The race choices (index saved as <see cref="FactionChoices.Race"/>; append only). Base-game races, so both editions have them.</summary>
    public static readonly (string label, string[] races)[] Races = {
        ("As they come", Array.Empty<string>()),
        ("Greenlanders", new[] { "17-gamedata.quack" }),
        ("Scorchlanders", new[] { "18019-gamedata.base" }),
        ("Humans", new[] { "17-gamedata.quack", "18019-gamedata.base" }),
        ("Shek", new[] { "5276-chareditor.mod" }),
        ("Hivers", new[] { "5346-stick_people.mod", "18961-gamedata.base" }),
        ("Skeletons", new[] { "17946-stick_people.mod" }),
        ("Humans and Shek", new[] { "17-gamedata.quack", "18019-gamedata.base", "5276-chareditor.mod" }),
        ("Every people", new[] { "17-gamedata.quack", "18019-gamedata.base", "5276-chareditor.mod", "5346-stick_people.mod", "18961-gamedata.base", "17946-stick_people.mod" }),
    };

    /// <summary>The gear choices (index saved as <see cref="FactionChoices.TownGear"/> and <see cref="FactionChoices.ArmyGear"/>; append only):
    /// the base-game soldier each template copies its clothing and weapon lists from. Null: the person's own gear.</summary>
    public static readonly (string label, string source)[] Gear = {
        ("Their own", null),
        ("Mercenary", "1227-gamedata.base"),
        ("Heavy mercenary", "1292-gamedata.base"),
        ("Samurai", "54290-rebirth.mod"),
        ("Heavy samurai", "2160-gamedata.base"),
        ("Paladin", "1408-gamedata.base"),
        ("Shek warrior", "14862-Dialogue.mod"),
        ("Ninja", "44861-rebirth.mod"),
        ("Crab raider", "62826-rebirth.mod"),
    };

    /// <summary>The id of gear template <paramref name="i"/> (made by <see cref="EditData"/>; ids 9090001 and up, far above the generated ones).</summary>
    public static string TemplateId(int i) => $"{9090000 + i}-{Ids.DataFile}";

    /// <summary>What the spawn threads read: replaced whole, never changed (they may run on background population build threads).</summary>
    sealed record Snapshot(IReadOnlyList<RaceWeight> Races, string TownGear, string ArmyGear) {
        public bool Active => Races.Count > 0 || TownGear != null || ArmyGear != null;
    }
    static volatile Snapshot current;
    static GameDatabase db;
    static HashSet<string> townTemplates = new();   // squad templates a town makes as its own people (residents, bar squads, their housemates)
    static readonly HashSet<int> made = new();      // gear templates that exist this session (EditData made them)

    public static int Clamp(int i, int n) => Math.Clamp(i, 0, n - 1);
    public static string RaceLabel(int i) => Races[Clamp(i, Races.Length)].label;
    public static string GearLabel(int i) => Gear[Clamp(i, Gear.Length)].label;
    /// <summary>Whether gear choice <paramref name="i"/> can be worn this session (its template was made; 0 always).</summary>
    public static bool GearOffered(int i) => i == 0 || made.Contains(i);

    /// <summary>The committed choices for the spawn hooks (every place the choices are applied calls it; an unfounded power changes no one).</summary>
    public static void Set(FactionChoices c) {
        if (c == null || !c.Founded) { current = null; return; }
        var races = Races[Clamp(c.Race, Races.Length)].races.Where(r => db?.Find(r) is { Type: FcsRecordType.Race }).Select(r => new RaceWeight(r, 100)).ToArray();
        current = new Snapshot(races, GearOf(c.TownGear), GearOf(c.ArmyGear));
    }
    static string GearOf(int i) { i = Clamp(i, Gear.Length); return i > 0 && made.Contains(i) ? TemplateId(i) : null; }

    /// <summary>A sentence for the game's message log when a founded power changes these choices; null when they did not change.</summary>
    public static string Note(FactionChoices before, FactionChoices after) {
        if (before == null || after == null) return null;
        if (before.Race == after.Race && before.TownGear == after.TownGear && before.ArmyGear == after.ArmyGear) return null;
        return $"New recruits: {RaceLabel(after.Race).ToLowerInvariant()}; town fighters in {GearLabel(after.TownGear).ToLowerInvariant()} gear, armies in "
            + $"{GearLabel(after.ArmyGear).ToLowerInvariant()} gear. People already serving keep what they have.";
    }

    /// <summary>The data phase (both editions' entry mods call it after the faction's own records are loaded): one gear template per gear choice,
    /// copied from its base-game soldier, its colour record the faction's, no prosthetics of its own.</summary>
    public static void EditData(ModDataContext c) {
        made.Clear();
        if (c.Data.Find(Ids.ColourScheme) == null) { c.LogError("My Faction gear: the faction's colour record is missing; gear choices are off."); return; }
        for (int i = 1; i < Gear.Length; i++) {
            var src = c.Data.Find(Gear[i].source);
            if (src is not { Type: FcsRecordType.Character }) { c.Log($"My Faction gear: {Gear[i].label} is not offered ({Gear[i].source} is not in the game data)."); continue; }
            var id = TemplateId(i);
            if (c.Data.Find(id) != null) { made.Add(i); continue; }
            var f = src.ToFcsRecord();
            f.StringId = id; f.Name = "My Faction gear: " + Gear[i].label; f.Flags = 0;
            f.References["color"] = new List<FcsReference> { new(Ids.ColourScheme, 0, 0, 0) };
            f.References.Remove("robot limbs");
            f.Bools["unique"] = false;
            c.Apply(f);
            made.Add(i);
        }
        c.Log($"My Faction gear: {made.Count} gear templates.");
    }

    // ---- spawn hooks -------------------------------------------------------------------------------------------------------------------------

    /// <summary>What <see cref="Customize"/> told the look roll that follows it on the same thread (the engine asks the customizers and then rolls the
    /// look, in that order, in one call: <c>PopulationSystem.CreateLook</c>).</summary>
    sealed record Pending(string RecordId, int Seed, string Gear);
    [ThreadStatic] static Pending pending;
    [ThreadStatic] static bool rolling;

    static readonly HashSet<FundamentalType> Fighters = new() { FundamentalType.Military, FundamentalType.LawEnforcement };

    /// <summary>The faction's people: the chosen races, and a note for the look roll when a fighter is to be regeared. Called on population build
    /// threads: reads only the snapshot and the game data.</summary>
    public static SpawnOptions Customize(in SpawnContext ctx, SpawnOptions now) {
        pending = null;
        var snap = current;
        if (snap is not { Active: true } || ctx.IsPlayer || ctx.IsAnimal || ctx.FactionId != Ids.Faction) return null;
        var record = db?.Find(ctx.RecordId);
        if (record is not { Type: FcsRecordType.Character } || record.GetBool("unique")) return null;
        var cls = (FundamentalType)record.GetInt("NPC class", (int)FundamentalType.Military);
        if (cls == FundamentalType.Slave) return null;
        var gear = !Fighters.Contains(cls) ? null : ctx.Site >= 0 && ctx.TemplateId != null && townTemplates.Contains(ctx.TemplateId) ? snap.TownGear : snap.ArmyGear;
        if (gear != null) pending = new Pending(ctx.RecordId, ctx.Seed, gear);
        return snap.Races.Count == 0 ? null : now with { RaceOverrides = snap.Races };
    }

    /// <summary>The squad templates a town makes as its own people: every TOWN's and FACTION's <c>residents</c> and <c>bar squads</c>, and those
    /// templates' <c>housemates</c> (as the engine reads them: ResidentHomes, BarEntries, HouseResidents).</summary>
    internal static HashSet<string> TownTemplates(GameDatabase data) {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in data.Records.Values)
            if (r.Type is FcsRecordType.Town or FcsRecordType.Faction)
                foreach (var list in new[] { "residents", "bar squads" })
                    foreach (var l in r.GetReferences(list)) set.Add(l.TargetStringId);
        foreach (var t in set.ToList())
            if (data.Find(t) is { } tr) foreach (var h in tr.GetReferences("housemates")) set.Add(h.TargetStringId);
        return set;
    }

    static MethodInfo roll;
    /// <summary>Hooks the look roll (<c>GeneratedAppearances.Create</c>, the one every look of a CHARACTER goes through). Returns why not, or null.</summary>
    public static string Install(ModContext ctx) {
        db = ctx.Data;
        townTemplates = TownTemplates(db);
        roll = typeof(GeneratedAppearances).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "Create" && m.GetParameters().Select(p => p.Name).SequenceEqual(new[] { "recordId", "factionId", "seed", "templateId", "explicitRaceOverride", "female", "allowedRaces" }));
        if (roll == null) return "this Meitou has no GeneratedAppearances.Create(recordId, factionId, seed, templateId, explicitRaceOverride, female, allowedRaces)";
        ctx.Harmony.Patch(roll, prefix: new HarmonyMethod(typeof(Loadouts).GetMethod(nameof(RollPrefix), BindingFlags.Public | BindingFlags.Static)));
        return null;
    }

    /// <summary>Rolls a regeared fighter's look from the gear template: first the person's own look (same seed) for their race and sex, then the
    /// template's look with that race and sex. Anything unexpected leaves the roll as the engine meant it.</summary>
    public static void RollPrefix(object __instance, ref string recordId, string factionId, int seed, string templateId,
        ref IReadOnlyList<GameReference> explicitRaceOverride, ref bool? female, IReadOnlySet<string> allowedRaces) {
        if (rolling) return;
        var p = pending; pending = null;
        if (p == null || p.RecordId != recordId || p.Seed != seed || factionId != Ids.Faction || db?.Find(p.Gear) == null) return;
        try {
            if (explicitRaceOverride == null) {
                rolling = true;
                var own = roll.Invoke(__instance, new object[] { recordId, factionId, seed, templateId, null, female, allowedRaces }) as CharacterAppearance;
                if (own?.Race == null) return;
                explicitRaceOverride = new[] { new GameReference(own.Race.StringId, new ReferenceValues(100, 0, 0)) };
                female ??= own.Female;
            }
            recordId = p.Gear;
        } catch { /* leave the roll as it was */ }
        finally { rolling = false; }
    }
}
