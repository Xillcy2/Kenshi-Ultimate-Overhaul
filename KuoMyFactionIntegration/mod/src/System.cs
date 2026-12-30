using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoMyFaction;

/// <summary>"Found / change my faction". Carries every choice, so replays and saves stay deterministic. <see cref="IPausedCommand"/>: Meitou applies it
/// while the game is paused too (the Chronicle is usually opened paused; without it the click waited for the next running tick).</summary>
public sealed record FoundCommand : SimCommand, IPausedCommand {
    public int NameIndex { get; init; }
    public string CustomName { get; init; } = "";
    public int Colour { get; init; }
    public int Colour2 { get; init; } = Presets.DefaultSecondary;
    public int Doctrine { get; init; }
    public int Patrol { get; init; }
    public int Caravan { get; init; }
    public string Enemies { get; init; } = "";
    public int Race { get; init; }
    public int TownGear { get; init; }
    public int ArmyGear { get; init; }
    /// <summary>(KUO 3.8.0) How a new power is founded: "rise" (an outpost of your own and the charter) or "break" (breaking away from the nation you
    /// serve with your fiefs). Ignored for a power already founded.</summary>
    public string Path { get; init; } = "rise";

    internal static FoundCommand From(FactionChoices d, long tick, string path = "rise") => new() { Tick = tick, NameIndex = d.NameIndex, CustomName = d.CustomName, Colour = d.Colour, Colour2 = d.Colour2, Doctrine = d.Doctrine, Patrol = d.Patrol, Caravan = d.Caravan, Enemies = string.Join(",", d.Enemies), Path = path, Race = d.Race, TownGear = d.TownGear, ArmyGear = d.ArmyGear };
}

internal sealed class MyFactionSystem : ITickSystem, IPausedCommandHandler, IWorldReady, IModSaveData, ISpawnCustomizer {
    readonly ModContext ctx;
    bool restore;            // set by Ready: KUO's WorldGame only gets the world in KUO's first Inputs, so the restore waits for ours (we run after KUO's)
    public MyFactionSystem(ModContext ctx) { this.ctx = ctx; }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands) {
        if (restore) { restore = false; try { Injector.ApplyChoices(Faction.Committed); if (Faction.Committed.Founded) Relations(); DeclareWars(); } catch (Exception e) { Injector.LogErr("KuoMyFaction: restoring your faction failed: " + e); } }
        foreach (var c in commands) {
            if (c is FoundCommand f) { try { Found(f, world); } catch (Exception e) { Injector.LogErr("KuoMyFaction: founding failed: " + e); } }
            else if (c is RealmCommand r) {
                try { bool settle = r.Verb is "settle" or "unsettle"; var msg = settle ? Conquest.Settle(world, r.Nation, r.Verb == "settle") : Realm.Command(r); if (msg != null) { if (!settle) Apply(); world.Post(msg); View.Notice = msg; Injector.Log("KuoMyFaction: " + msg); } }
                catch (Exception e) { Injector.LogErr("KuoMyFaction: the request failed: " + e); }
            }
        }
        // (KUO 3.8.0) once a day: the nations that notice a rising power; every tick: what the tab shows
        try { if (Injector.Ready && (bool)Bridge.Realm("Ready") && Realm.Daily(world)) Apply(); } catch (Exception e) { if (!dailyWarned) { dailyWarned = true; Injector.LogErr("KuoMyFaction: the daily look failed (logged once): " + e); } }
        // the tab's view: every 20 ticks, and at once after a command (the tab shows what a click changed)
        if (commands.Count > 0 || ++publishIn >= 20) {
            publishIn = 0;
            try { if (Injector.Ready && (bool)Bridge.Realm("Ready")) Realm.Publish(world); } catch (Exception e) { if (!viewWarned) { viewWarned = true; Injector.LogErr("KuoMyFaction: the tab's view failed (logged once): " + e); } }
        }
        try { Conquest.Tick(world); } catch (Exception e) { if (!conquestWarned) { conquestWarned = true; Injector.LogErr("KuoMyFaction: the town siege check failed (it keeps trying, this is logged once): " + e); } }
    }
    bool dailyWarned, viewWarned;
    int publishIn = 20;

    /// <summary>The committed choices into KUO's facts, and the wars' relations set to match.</summary>
    void Apply() { Faction.Draft = Faction.Committed.Copy(); Injector.ApplyChoices(Faction.Committed); DeclareWars(); }
    bool conquestWarned;
    public void Ready(World world, bool fromSave) {
        restore = true; Conquest.ResetSession();
        if (world.Start.Kind == WorldStartKind.Import) try { Imported(world); } catch (Exception e) { Injector.LogErr("KuoMyFaction: your power could not be read from the imported save: " + e.Message); }
        try { Conquest.HoldSieges(world); } catch (Exception e) { Injector.LogErr("KuoMyFaction: could not hold the besieged towns again: " + e.Message); }   // (KUO 3.7.0)
    }
    /// <summary>(KUO 3.25.0) The game's import hands no mod its data: a power founded in the imported save was gone in the new world, though the towns it
    /// had taken stayed taken. It is read from that save's own file, as KUO reads the career (its setting "Keep your career when you import" counts for
    /// both). A siege under way is not brought: its army is not there.</summary>
    void Imported(World world) {
        if (!(bool)Bridge.Get(Bridge.Static(Bridge.Klw.GetType("KuoLivingWorld.Options"), "Snapshot"), "CareerImport") || string.IsNullOrEmpty(world.Start.SaveFolder)) return;
        var path = Path.Combine(world.Start.SaveFolder, "meitou-mods", ctx.Id + ".dat");
        if (!File.Exists(path)) return;
        var read = Bridge.PoliticsSystem.GetMethod("ReadSidecar", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var entries = (Dictionary<string, byte[]>)read.Invoke(null, new object[] { File.ReadAllBytes(path) });
        if (!entries.TryGetValue("KuoMyFaction", out var entry)) return;
        using var ms = new MemoryStream(entry); Read(ms);
        Faction.Conquests.Sieges.Clear();
        if (Faction.Committed.Founded) Injector.Log($"KuoMyFaction: '{Faction.Committed.DisplayName}' came with the imported save.");
    }
    public void Write(Stream s) { var b = Faction.WriteSave(Faction.Committed, Faction.Conquests, Realm.State); s.Write(b, 0, b.Length); }
    public void Read(Stream s) {
        using var ms = new MemoryStream(); s.CopyTo(ms);
        var (c, log, realm) = Faction.ReadSave(ms.ToArray());
        Faction.Committed = c; Faction.Conquests = log; Realm.State = realm; Faction.Draft = Faction.Committed.Copy(); Injector.ApplyChoices(Faction.Committed);
    }

    void Found(FoundCommand f, World world = null) {
        if (!Injector.Ready) { Injector.LogErr("KuoMyFaction: the power is not in KUO's facts (see the start-up messages above), so nothing was founded."); return; }
        // the tab refuses an unusable custom name; this is the same rule again inside the simulation, so a command from anywhere is held to it
        // the typed name is the only name: without a usable one a new power is not founded, and a founded one keeps the name it has
        var custom = Names.Clean(f.CustomName ?? "");
        var problem = custom.Length == 0 ? $"no name typed (at least {Names.Min} characters)" : Names.Problem(custom);
        if (problem != null) {
            Injector.Log($"KuoMyFaction: faction name '{custom}' not used ({problem}).");
            if (!Faction.Committed.Founded) { world?.Post($"Not founded: the name \"{custom}\" cannot be used ({problem})."); return; }
            world?.Post($"Name \"{custom}\" not used ({problem}); your power stays {Faction.Committed.DisplayName}.");
            custom = Faction.Committed.CustomName;
        }
        var c = new FactionChoices { Founded = true, NameIndex = f.NameIndex, CustomName = custom, Colour = f.Colour, Colour2 = f.Colour2, Doctrine = f.Doctrine, Patrol = f.Patrol, Caravan = f.Caravan, Race = f.Race, TownGear = f.TownGear, ArmyGear = f.ArmyGear,
            Enemies = (f.Enemies ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList() };
        c = Faction.Deserialise(Faction.Serialise(c));   // clamps every index
        var first = !Faction.Committed.Founded;
        string how = "";
        var notes = new List<string>();
        if (first) {
            // (KUO 3.8.0) a seat and a charter, or breaking away: no founding from nothing on day 1
            string path = f.Path == "break" ? "break" : "rise";
            var (ok, why) = path == "break" ? (Realm.CanBreakAway().Ok, Realm.CanBreakAway().Why) : Realm.CanRise(world);
            if (!ok) { var msg = "Not founded: " + why + "."; world?.Post(msg); View.Notice = msg; Injector.Log("KuoMyFaction: " + msg); return; }
            how = Realm.Found(path, c.Enemies, world);
        } else { notes = Realm.Update(Faction.Committed, c); if (Loadouts.Note(Faction.Committed, c) is { } ln) notes.Add(ln); }
        Faction.Committed = c; Faction.Draft = Faction.Committed.Copy();
        Injector.ApplyChoices(Faction.Committed);
        Relations();
        DeclareWars();
        if (first) Enlist();
        Injector.Log($"KuoMyFaction: {(first ? "founded" : "updated")} '{Faction.Committed.DisplayName}' ({(first ? how : string.Join(" ", notes))}), at war with [{string.Join(", ", Faction.Committed.Enemies)}].");
        var post = first ? $"You founded {Faction.Committed.DisplayName}: {how}." : notes.Count > 0 ? string.Join(" ", notes) : $"{Faction.Committed.DisplayName}: changes applied.";
        world?.Post(post);
        View.Notice = post;
    }

    static object Politics() => Bridge.Static(Bridge.PoliticsSystem, "Current");

    /// <summary>The faction stands at 100 with the player's own faction, both ways.</summary>
    void Relations() {
        var ps = Politics(); if (ps == null) { Injector.LogErr("KuoMyFaction: KUO's politics system is not running yet; relations not set."); return; }
        var pop = (PopulationData)Bridge.Get(ps, "population"); var game = Bridge.Get(ps, "game");
        var player = (int)Bridge.Get(game, "PlayerFaction"); var rel = pop.Relations; var me = rel.IndexOf(Ids.Faction);
        if (me < 0 || player < 0) { Injector.LogErr($"KuoMyFaction: relation not set (faction index {me}, player faction index {player})."); return; }
        rel.Set(me, player, 100f); rel.Set(player, me, 100f);
        Injector.Log($"KuoMyFaction: relation with your faction is now {rel.Get(me, player)} / {rel.Get(player, me)}.");
    }

    /// <summary>Ticking a power only set KUO's war chance; the game's faction relations stayed as they were. KUO's own Warfare.SetWar turns the
    /// factions of both sides hostile (or ends it), as KUO does for its own wars.</summary>
    void DeclareWars() {
        try {
            var ps = Politics(); if (ps == null) return;
            var war = Bridge.Get(ps, "War"); var game = Bridge.Get(ps, "game");
            var reconcile = war.GetType().GetMethod("ReconcilePlayerWar", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (reconcile == null) throw new MissingMethodException("Warfare.ReconcilePlayerWar");
            foreach (var w in (System.Collections.IEnumerable)Bridge.Get(Bridge.Get(Injector.LiveFacts, "File"), "Wars"))
                if ((string)Bridge.Get(w, "A") == Ids.NationKey) reconcile.Invoke(war, new[] { game, w });
        } catch (Exception e) { Injector.LogErr("KuoMyFaction: could not set the wars' relations: " + e.Message); }
    }

    /// <summary>Puts the player at the head of the new power through KUO's own career code, so its assault, recruit, arm and alliance rules apply. (KUO
    /// 3.8.0) No merit and no purse: the power's rank is the towns it holds (KUO's Career), so a new power starts as a Founder.</summary>
    void Enlist() {
        var ps = Politics(); if (ps == null) return;
        var career = Bridge.Get(ps, "Career"); var game = Bridge.Get(ps, "game");
        Bridge.CareerServe.Invoke(career, new[] { game, Ids.NationKey });
        var rank = Bridge.Career.GetMethod("RankIn", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new[] { typeof(string) }, null)?.Invoke(career, new object[] { Ids.NationKey });
        Injector.Log($"KuoMyFaction: you now rule '{Ids.NationKey}' at rank index {rank} (its towns decide it; KUO's career must be on).");
    }

    /// <summary>(KUO 3.13.5) The race and gear of the power's new people (<see cref="Loadouts"/>).</summary>
    public SpawnOptions Customize(in SpawnContext context, SpawnOptions current) => Loadouts.Customize(in context, current);

    public void Schedule(World world) { }
    public void Think(World world, Partition partition) { }
    public void Move(World world, Partition partition) { }
    public void BeforeAct(World world, Partition partition) { }
    public void Act(World world, Partition partition, EffectBuffer effects) { }
    public void Apply(World world, ref Effect effect) { }
    public void SlowWorld(World world) { }
}
