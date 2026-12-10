using System.Collections;
using System.Numerics;
using Meitou.Simulation;

namespace KuoMyFaction;

/// <summary>Taking a town in person. Nothing here asks KUO's armies or its assault odds: the town is yours when your own people have broken its
/// defenders and held it.
/// <list type="number">
/// <item>Your power is founded and at war with the nation that holds the town (a holder that belongs to no KUO nation, such as bandits, is always fair game;
/// a neutral, such as the Tech Hunters, never is).</item>
/// <item>Any one of your people inside the town (conscious, not carried, not in a cage) is a siege: there is no attacker minimum. The siege counts
/// the holder's fighters still able to fight (<see cref="Fighters"/>: alive, conscious, not carried, not caged, and not a trader, civilian,
/// diplomat or slave unless in a fight).</item>
/// <item>(KUO 3.7.0) The defence is broken while no more than <see cref="Allowed"/> fighters stand (a quarter of the most seen, half once their
/// leader is dead, caged or carried off) and at least as many of yours are inside as still stand: the clock runs. When more get up again it stops,
/// and after <see cref="SiegeRules.RallyGraceHours"/> it slips back. Hold <see cref="SiegeRules.HoldHours"/> hours in all.</item>
/// <item>Leave the town (none of yours inside) for more than <see cref="SiegeRules.GraceHours"/> and the siege is over.</item>
/// <item>Taken: KUO's own conquest marker for your power is set and every other power's marker of that town is cleared, exactly as KUO's
/// <c>Warfare.Capture</c> does for a won assault; the town turns into "held by your power" when its area next loads (Meitou never swaps the version
/// of a town that is loaded). KUO's Chronicle gets the news and your career the merit.</item>
/// </list>
/// The state machine (<see cref="Step"/>) is pure and works on <see cref="Seen"/>; <see cref="Tick"/> reads the world and applies the result.</summary>
internal static class Conquest {
    public static bool Available => Injector.Ready && Bridge.Optional.Count == 0;
    public static string Unavailable => !Injector.Ready ? Injector.Status : "KUO build lacks: " + string.Join("; ", Bridge.Optional);

    /// <summary>What a look at a town found.</summary>
    public readonly record struct Seen(bool Eligible, string Why, bool Loaded, int Holders, int Defenders, string Holder, string HolderName, bool Taken,
        bool LeaderFallen = false, int MinHolders = 1);

    /// <summary>(KUO 3.8.0) The holding force a siege needs inside: one of yours for every realm hold_squads of the town's squads (counted in your game),
    /// at least one, at most hold_max. A capital whose guards are away still has to be held by a real force.</summary>
    public static int HoldingForce(int squads, int perSquads, int max) => Math.Clamp((int)Math.Ceiling(Math.Max(0, squads) / (double)Math.Max(1, perSquads)), 1, Math.Max(1, max));

    /// <summary>(KUO 3.7.0) How many fighters may still stand with the defence broken: a share of the most seen (rounded down).</summary>
    public static int Allowed(int peak, bool leaderFallen) =>
        peak <= 0 ? 0 : (int)Math.Floor(peak * (leaderFallen ? SiegeRules.BreakShareLeaderFallen : SiegeRules.BreakShare) + 1e-9);

    public enum Outcome { None, Begun, Broken, Rallied, Note, Abandoned, Lifted, Captured }

    /// <summary>One look at one town, <paramref name="now"/> in game hours. Returns the new siege state (null = no siege) and what happened.</summary>
    public static (SiegeState siege, Outcome what) Step(SiegeState s, string town, in Seen seen, double now) {
        if (!seen.Eligible || seen.Taken) return (null, s == null ? Outcome.None : Outcome.Lifted);
        if (s != null && s.Holder != seen.Holder && seen.Loaded) return (null, Outcome.Lifted);       // the town changed hands under the siege
        bool inside = seen.Loaded && seen.Holders > 0;                                               // one is enough
        if (!inside) {
            if (s == null) return (null, Outcome.None);
            s.Holders = seen.Loaded ? seen.Holders : 0;
            if (now - s.LastSeen > SiegeRules.GraceHours) return (null, Outcome.Abandoned);
            s.LastEval = now; return (s, Outcome.None);
        }
        var what = Outcome.None;
        if (s == null) { s = new SiegeState { Town = town, Holder = seen.Holder, Started = now, LastEval = now, LastSeen = now, Peak = Math.Max(0, seen.Defenders) }; what = Outcome.Begun; }
        double dt = Math.Clamp(now - s.LastEval, 0, 1.0);          // a long gap (a load, a fast-forward) counts as one hour at most
        s.LastEval = now; s.LastSeen = now; s.Holders = seen.Holders; s.Standing = Math.Max(0, seen.Defenders);
        s.Peak = Math.Max(s.Peak, s.Standing);
        s.LeaderFallen = seen.LeaderFallen;
        s.Allowed = Allowed(s.Peak, s.LeaderFallen);
        s.Need = Math.Max(1, seen.MinHolders);
        if (s.Standing <= s.Allowed && s.Holders >= Math.Max(s.Standing, s.Need)) {                  // the defence is broken (3.8.0: and held by a force)
            if (!s.Broken) { s.Broken = true; s.RalliedAt = -1; if (what == Outcome.None) what = Outcome.Broken; }
            s.Progress += dt;
            if (s.Progress >= SiegeRules.HoldHours) return (s, Outcome.Captured);
            if (what == Outcome.None && s.Progress - s.LastNote >= SiegeRules.NoteEveryHours) { s.LastNote = Math.Floor(s.Progress / SiegeRules.NoteEveryHours) * SiegeRules.NoteEveryHours; what = Outcome.Note; }
        } else {
            if (s.Broken) { s.Broken = false; s.RalliedAt = now; if (what == Outcome.None) what = Outcome.Rallied; }
            // (3.7.0) a rally first stops the clock; only a defence that holds past the grace makes it slip back
            double slipFrom = s.RalliedAt < 0 ? now - dt : Math.Max(now - dt, s.RalliedAt + SiegeRules.RallyGraceHours);
            double slip = Math.Max(0, now - slipFrom);
            s.Progress = Math.Max(0, s.Progress - slip * SiegeRules.SlipPerHour);
            s.LastNote = Math.Min(s.LastNote, Math.Floor(s.Progress / SiegeRules.NoteEveryHours) * SiegeRules.NoteEveryHours);
        }
        return (s, what);
    }

    // ---------------------------------------------------------------- the world side
    static object Politics() => Bridge.Static(Bridge.PoliticsSystem, "Current");
    static readonly Dictionary<string, double> lastLook = new();
    static readonly Dictionary<string, Seen> lastSeen = new();
    public static void ResetSession() { lastLook.Clear(); lastSeen.Clear(); held.Clear(); assaults = Array.Empty<AssaultView>(); tabLines = Array.Empty<string>(); linesAt = -1; Leaders.Reset(); }

    // ---------------------------------------------------------------- (KUO 3.7.0) a besieged town keeps its version
    // A player: "I reloaded mid-siege and the siege was over: the Shinobi Thieves had taken the town, and the 50k bounty I was carrying was gone."
    // The town's own override list (its leader dead or caged: the game's or UWE's takeover version) chose a new version for it at the load or in
    // the off-screen look; the old residents went, the siege saw a new holder and lifted. While a siege runs the town is held (Meitou's
    // PopulationSystem.HoldTown): no override check may switch it, only the siege's own end. Not saved by the game: held again at every load.
    static readonly HashSet<string> held = new();

    /// <summary>Holds the towns of the saved sieges again (from <see cref="MyFactionSystem.Ready"/>: the game does not save a hold).</summary>
    internal static void HoldSieges(World world) {
        foreach (var s in Faction.Conquests.Sieges.ToList()) Hold(world, s.Town, true);
    }

    /// <summary>Takes a town out of the override checks (<paramref name="on"/>) or gives it back; nothing when it is already so.</summary>
    static void Hold(World world, string town, bool on) {
        if (held.Contains(town) == on) return;
        int site = SiteIndex(Injector.Ctx?.Population, town); if (site < 0) return;
        var system = world.SystemOf<Meitou.Simulation.Population.PopulationSystem>(); if (system == null) return;
        if (!system.HoldTown(site, on)) return;
        if (on) held.Add(town); else held.Remove(town);
        Injector.Log($"KuoMyFaction: {Targets.Of(town)?.Name ?? town} {(on ? "held while besieged" : "released")}.");
    }

    /// <summary>The towns held now (tests).</summary>
    internal static IReadOnlyCollection<string> Held => held;

    /// <summary>What the assault panel shows for one siege in progress: the siege state's own numbers, copied once per simulation tick so the
    /// interface thread never reads <see cref="Faction.Conquests"/> while the simulation changes it.</summary>
    /// <param name="Standing">defenders still able to fight at the last look (KUO's <c>DefendersStanding</c>); the clock runs only at 0</param>
    /// <param name="Left">hours of holding still needed (<see cref="SiegeRules.HoldHours"/> minus progress)</param>
    /// <param name="GraceLeft">hours before the siege is abandoned while none of yours is inside</param>
    /// <param name="Leader">the defending faction's leader (<see cref="Leaders.Of"/>), "" when none is known</param>
    /// <param name="LeaderStatus">their state right now (<see cref="Leaders.StatusOf"/>)</param>
    /// <param name="Allowed">(3.7.0) fighters that may still stand with the defence broken (<see cref="Conquest.Allowed"/>)</param>
    /// <param name="PausedLeft">(3.7.0) after a rally: hours before the clock starts slipping back (0 when it is not paused)</param>
    public sealed record AssaultView(string Town, string Holder, int Standing, int Inside, bool Broken, double Held, double Left, double GraceLeft, string Leader = "", string LeaderStatus = "",
        int Allowed = 0, double PausedLeft = 0);
    static volatile AssaultView[] assaults = Array.Empty<AssaultView>();
    /// <summary>The sieges in progress, newest state of each (empty when there is none).</summary>
    public static IReadOnlyList<AssaultView> Assaults => assaults;

    static volatile string[] tabLines = Array.Empty<string>();
    static int looks, linesAt = -1;
    /// <summary>Two lines for the My Faction tab (there is room for two, and 244 towns): the town that matters now (a siege, else a town your
    /// people are in), then the towns you hold. Built on the simulation side after each round of looks.</summary>
    public static IReadOnlyList<string> TabLines => tabLines;
    static void PublishTab() {
        if (linesAt == looks) return; linesAt = looks;
        var towns = Injector.Towns; var siege = Faction.Conquests.Sieges.FirstOrDefault();
        string first;
        if (block != null) first = "No sieges now: " + block + ".";
        else if (siege != null) { var t = Targets.Of(siege.Town); first = t != null ? StatusLine(t) : siege.Town; if (Faction.Conquests.Sieges.Count > 1) first += $" (+{Faction.Conquests.Sieges.Count - 1} more)"; }
        else {
            var here = towns.FirstOrDefault(t => lastSeen.TryGetValue(t.Town, out var s) && s.Holder.Length > 0 && !s.Taken);   // a full look ran: its area is loaded
            first = here != null ? StatusLine(here) : "No town in reach: take your people to a town held by a power you are at war with.";
        }
        var held = towns.Where(t => lastSeen.TryGetValue(t.Town, out var s) && s.Taken).Select(t => t.Name).ToList();
        string second = held.Count == 0 ? $"You hold none of the {towns.Count} towns yet." : $"You hold {held.Count} of {towns.Count} towns: " + string.Join(", ", held.Take(4)) + (held.Count > 4 ? ", ..." : "");
        tabLines = new[] { first, second };
    }

    static void Publish(double now, World world) {
        PublishTab();
        var sieges = Faction.Conquests.Sieges;
        if (sieges.Count == 0) { if (assaults.Length > 0) assaults = Array.Empty<AssaultView>(); return; }
        var list = new List<AssaultView>(sieges.Count);
        foreach (var s in sieges) {
            var t = Injector.Towns.FirstOrDefault(x => x.Town == s.Town);
            bool inside = s.Holders > 0;
            double grace = inside ? SiegeRules.GraceHours : Math.Clamp(SiegeRules.GraceHours - (now - s.LastSeen), 0, SiegeRules.GraceHours);
            var leader = Leaders.Of(s.Holder, t?.Name ?? "");
            string status = leader == null ? "" : Leaders.StatusOf(world, leader.Value.Id, leader.Value.Starts, s.Town);
            double paused = !s.Broken && s.RalliedAt >= 0 ? Math.Clamp(s.RalliedAt + SiegeRules.RallyGraceHours - now, 0, SiegeRules.RallyGraceHours) : 0;
            list.Add(new AssaultView(t?.Name ?? s.Town, FactionName(s.Holder), s.Standing, s.Holders, s.Broken, s.Progress, Math.Max(0, SiegeRules.HoldHours - s.Progress), grace,
                leader?.Name ?? "", status, s.Allowed, paused));
        }
        assaults = list.ToArray();
    }

    /// <summary>Called from <see cref="MyFactionSystem.Inputs"/> every tick, after KUO's own system has handed its WorldGame the world.</summary>
    public static void Tick(World world) {
        if (!Available || !Faction.Committed.Founded) { if (assaults.Length > 0) assaults = Array.Empty<AssaultView>(); return; }
        try { TickTowns(world); } finally { Publish(world.GameHours, world); }
    }

    static void TickTowns(World world) {
        var ps = Politics(); if (ps == null) return;
        var game = Bridge.Get(ps, "game"); double now = world.GameHours;
        block = Blocked();
        foreach (var target in Injector.Towns) {
            if (!target.PlayerSiege) continue;
            if (lastLook.TryGetValue(target.Town, out var last) && now - last < SiegeRules.StepHours && now >= last) continue;
            lastLook[target.Town] = now; looks++;
            var log = Faction.Conquests; var old = log.Sieges.FirstOrDefault(x => x.Town == target.Town);
            var seen = Look(world, ps, game, target, old != null); lastSeen[target.Town] = seen;
            var (s, what) = Step(old, target.Town, seen, now);
            log.Sieges.RemoveAll(x => x.Town == target.Town);
            if (s != null && what != Outcome.Captured) log.Sieges.Add(s);
            Hold(world, target.Town, s != null && what != Outcome.Captured);   // (3.7.0) a taken town is released, to become yours at its next load
            Report(world, ps, game, target, seen, s ?? old, what);
            if (what == Outcome.Captured) Capture(world, ps, game, target, seen);
        }
    }

    static string block;
    /// <summary>(KUO 3.8.0) Why your power takes no towns now, or null: the wars are off (setting), or you serve another nation (or stepped down), so
    /// your power stands still until you rule it again.</summary>
    static string Blocked() {
        if (!(bool)Bridge.Realm("WarsOn")) return "the wars are off (setting)";
        if (!(bool)Bridge.Realm("CareerOn")) return null;
        string served = (string)Bridge.Realm("Served");
        if (served == Ids.NationKey) return null;
        return served.Length > 0 ? $"you serve {(string)Bridge.Realm("NationName", served)}: your power takes no towns while you do" : "you stepped down: rule your power again first (My Faction)";
    }

    static System.Reflection.MethodInfo townOf, siteCurrent, holdingOf;
    /// <summary>Who holds the town, may it be besieged, and who stands in it. With every KUO town a target (0.5.0), a town that is not loaded and has
    /// no siege is answered after the two cheap reads (the marker, whether the area is loaded): no siege can start or run there.</summary>
    static Seen Look(World world, object ps, object game, TownTarget t, bool besieged = true) {
        var pop = Injector.Ctx?.Population; int site = SiteIndex(pop, t.Town);
        if (site < 0) return new Seen(false, "not on this map", false, 0, 0, "", "", false);
        var facts = Injector.LiveFacts;
        bool taken = Bridge.UniqueState(game, t.Marker) == 0;
        if (block != null && !taken) return new Seen(false, block, false, 0, 0, "", "", false);
        bool loaded = (bool)Bridge.GameSiteLoaded.Invoke(game, new object[] { site });
        if (!besieged && !loaded) return new Seen(false, "", false, 0, 0, "", "", taken);
        var chron = Bridge.Get(ps, "Chronicle");
        // who holds it NOW: KUO's HoldingNow answers with the version the town will become (Chronicle.Next), e.g. the Holy Nation once Marissa is dead
        object holding = null;
        try {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            townOf ??= chron.GetType().GetMethod("TownOf", F); holdingOf ??= chron.GetType().GetMethod("HoldingOf", F); siteCurrent ??= game.GetType().GetMethod("SiteCurrent", F);
            var townFact = townOf.Invoke(chron, new object[] { site });
            var current = (string)siteCurrent.Invoke(game, new object[] { site });
            if (townFact != null) holding = holdingOf.Invoke(chron, new[] { townFact, current });
        } catch { holding = Bridge.ChronicleHoldingNow.Invoke(chron, new[] { game, (object)site }); }
        string holder = holding == null ? "" : (string)Bridge.Get(holding, "Faction") ?? "";
        string holderName = FactionName(holder);
        if (holder == Ids.Faction) return new Seen(false, "yours", false, 0, 0, holder, holderName, true);
        if (holder.Length == 0) return new Seen(false, "KUO's Chronicle does not know who holds it yet", false, 0, 0, holder, holderName, false);
        if (taken) return new Seen(false, "taken: it changes hands when its area next loads", false, 0, 0, holder, holderName, true);
        if (Bridge.Lookup(Bridge.Get(facts, "NeutralOfFaction"), holder) != null) return new Seen(false, holderName + " are neutral ground", false, 0, 0, holder, holderName, false);
        var nation = Bridge.Lookup(Bridge.Get(facts, "NationOfFaction"), holder);
        if (nation != null) {
            var key = (string)Bridge.Get(nation, "Key");
            if (key == Ids.NationKey) return new Seen(false, "yours", false, 0, 0, holder, holderName, true);
            if (!Faction.Committed.Enemies.Contains(key)) return new Seen(false, "at peace with " + (string)Bridge.Get(nation, "Name") + " (tick them under 'At war with')", false, 0, 0, holder, holderName, false);
        }
        if (!loaded) return new Seen(true, "", false, 0, 0, holder, holderName, false);
        int defenders = Fighters(world, pop, site, holder);
        var leader = Leaders.Of(holder, t.Name);
        bool fallen = leader != null && Leaders.Fallen(Leaders.StatusOf(world, leader.Value.Id, leader.Value.Starts, t.Town));
        int force = HoldingForce((int)Bridge.Realm("Defence", t.Town), Bridge.Rule<int>("HoldSquads"), Bridge.Rule<int>("HoldMax"));
        return new Seen(true, "", defenders >= 0, PlayersInside(world, pop, site), Math.Max(0, defenders), holder, holderName, false, fallen, force);
    }

    /// <summary>(KUO 3.7.0) The holder's fighters inside the town's radius who can still fight: the tests of KUO's <c>DefendersStanding</c> (alive,
    /// awake, not carried, not caged) for the people who defend it. A trader, civilian, diplomat or slave counts only while in a fight: before, every
    /// shopkeeper and farmhand had to be knocked out (and kept down) for the clock to run.</summary>
    static int Fighters(World world, Meitou.Simulation.Population.PopulationData pop, int site, string holder) {
        int f = pop.Relations.IndexOf(holder); if (f < 0) return 0;
        var s = pop.Sites[site]; var centre = new Vector2(s.Position.X, s.Position.Z); float r = s.Town.Radius, r2 = r * r;
        var t = world.Characters; int n = 0;
        for (int i = 0; i < t.HighWater; i++) {
            if (!t.Next[i].Alive || t.Previous[i].Dormant) continue;
            var cold = t.Cold(i); if (cold == null || cold.IsPlayer || cold.Faction != f) continue;
            var p = t.Next[i].Position; if (Vector2.DistanceSquared(new Vector2(p.X, p.Z), centre) > r2) continue;
            if (!cold.CarriedBy.IsNone || cold.IsImprisoned || cold.Medical is { Incapacitated: true }) continue;
            if (!Defends(cold.NpcClass, cold.InCombat)) continue;
            n++;
        }
        return n;
    }

    /// <summary>(KUO 3.7.0) Whether a character of the holder defends the town: everyone but traders, civilians, diplomats and slaves, and those too
    /// while they fight (pure).</summary>
    public static bool Defends(Meitou.Data.Gameplay.FundamentalType npcClass, bool inCombat) => inCombat || npcClass is not
        (Meitou.Data.Gameplay.FundamentalType.Trader or Meitou.Data.Gameplay.FundamentalType.Civilian or Meitou.Data.Gameplay.FundamentalType.Diplomat
         or Meitou.Data.Gameplay.FundamentalType.Slave);

    static readonly Dictionary<string, int> siteIndex = new();
    static object siteIndexFor;
    /// <summary><see cref="SiteOf"/>, remembered per population (the site list is fixed for a world).</summary>
    static int SiteIndex(Meitou.Simulation.Population.PopulationData pop, string town) {
        if (pop == null) return -1;
        if (!ReferenceEquals(siteIndexFor, pop)) { siteIndex.Clear(); siteIndexFor = pop; }
        if (!siteIndex.TryGetValue(town, out var i)) siteIndex[town] = i = SiteOf(pop, town);
        return i;
    }

    internal static int SiteOf(Meitou.Simulation.Population.PopulationData pop, string town) {
        if (pop == null) return -1;
        var sites = pop.Sites; for (int i = 0; i < sites.Count; i++) if (sites[i].Record?.Id == town) return i;
        return -1;
    }

    /// <summary>The player's own people inside the town's radius who can fight: alive, awake, not carried, not imprisoned. The same tests KUO's
    /// <c>DefendersStanding</c> applies to the defenders, for the player's side.</summary>
    static int PlayersInside(World world, Meitou.Simulation.Population.PopulationData pop, int site) {
        var s = pop.Sites[site]; var centre = new Vector2(s.Position.X, s.Position.Z); float r = s.Town.Radius, r2 = r * r;
        var t = world.Characters; int n = 0;
        for (int i = 0; i < t.HighWater; i++) {
            if (!t.Next[i].Alive || t.Previous[i].Dormant) continue;
            var cold = t.Cold(i); if (cold == null || !cold.IsPlayer) continue;
            var p = t.Next[i].Position; if (Vector2.DistanceSquared(new Vector2(p.X, p.Z), centre) > r2) continue;
            if (!cold.CarriedBy.IsNone || cold.IsImprisoned) continue;
            if (cold.Medical != null && cold.Medical.Incapacitated) continue;
            n++;
        }
        return n;
    }

    internal static string FactionName(string id) {
        if (string.IsNullOrEmpty(id)) return "nobody";
        var facs = Injector.LiveFacts == null ? null : Bridge.Get(Bridge.Get(Injector.LiveFacts, "File"), "Factions") as IDictionary<string, string>;
        if (facs != null && facs.TryGetValue(id, out var n) && !string.IsNullOrEmpty(n)) return n;
        var pop = Injector.Ctx?.Population; int i = pop?.Relations.IndexOf(id) ?? -1;
        return i >= 0 && i < pop.Factions.Count ? pop.Factions[i].Name : id;
    }

    /// <summary>The same marker moves KUO's <c>Warfare.Capture</c> makes for a won assault, for the player's power.</summary>
    static void Capture(World world, object ps, object game, TownTarget t, in Seen seen) {
        var war = Bridge.Get(ps, "War");
        var transfer = war.GetType().GetMethod("SetTownConqueror",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?? throw new MissingMethodException("Warfare.SetTownConqueror");
        transfer.Invoke(war, new[] { game, t.Town, Ids.NationKey });
        var chron = Bridge.Get(ps, "Chronicle"); int day = 0; try { day = (int)Bridge.Get(chron, "Day"); } catch { }
        Faction.Conquests.Taken.Add(new TakenTown { Town = t.Town, From = seen.Holder, Day = day, Hours = world.GameHours });
        var name = Faction.Committed.DisplayName;
        var text = $"{name} takes {t.Name} from {seen.HolderName}: its defence broken, the town held for {SiegeRules.HoldHours:0} hours.";
        try { Bridge.ChronicleTell.Invoke(chron, new object[] { Enum.Parse(Bridge.NewsKind, "Capture"), text, SiteOf(Injector.Ctx.Population, t.Town) }); }
        catch (Exception e) { Injector.LogErr("KuoMyFaction: the Chronicle did not take the news: " + e.Message); }
        world.Post($"{t.Name} is yours. It becomes {name}'s when you next leave its area and come back.");
        Injector.Log($"KuoMyFaction: took {t.Name} from {seen.Holder} by siege (day {day}); marker {t.Marker} set, other conquest markers cleared.");
    }

    static void Report(World world, object ps, object game, TownTarget t, in Seen seen, SiegeState s, Outcome what) {
        string msg = what switch {
            Outcome.Begun when s.Standing <= s.Allowed => $"Siege of {t.Name}: {(s.Standing == 0 ? "no" : s.Standing.ToString())} fighters of {seen.HolderName} stand. Hold the town for {SiegeRules.HoldHours:0} hours.",
            Outcome.Begun => $"Siege of {t.Name}: {s.Standing} of {seen.HolderName}'s fighters can still fight. Bring them down to {s.Allowed} or fewer (townsfolk do not count), keep at least as many of yours inside (and at least {s.Need} to hold a town this size), and hold the town for {SiegeRules.HoldHours:0} hours.",
            Outcome.Broken => $"{t.Name}: the defence is broken. Hold the town for {Math.Max(0, SiegeRules.HoldHours - s.Progress):0.#} more hours{(s.Allowed > 0 ? $"; up to {s.Allowed} of theirs may stand meanwhile" : "")}.",
            Outcome.Rallied => $"{t.Name}: {s.Standing} of their fighters stand again (more than {s.Allowed}), or fewer than {Math.Max(s.Standing, s.Need)} of yours are inside. The clock stops, and slips back if it stays so for {SiegeRules.RallyGraceHours:0} hour.",
            Outcome.Note => $"{t.Name}: held {s.Progress:0.#} of {SiegeRules.HoldHours:0} hours.",
            Outcome.Abandoned => $"Siege of {t.Name} abandoned: none of your people held it for {SiegeRules.GraceHours:0} hour.",
            Outcome.Lifted => $"Siege of {t.Name} lifted: {(seen.Why.Length > 0 ? seen.Why : "the town changed hands")}.",
            _ => null };
        if (msg == null) return;
        world.Post(msg); Injector.Log("KuoMyFaction: " + msg);
    }

    /// <summary>One short line per town for the My Faction tab.</summary>
    public static string StatusLine(TownTarget t) {
        if (!Available) return t.Name + ": not available";
        if (!Faction.Committed.Founded) return t.Name + ": found your power first";
        var s = Faction.Conquests.Sieges.FirstOrDefault(x => x.Town == t.Town);
        if (s != null) return s.Broken ? $"{t.Name}: holding, {s.Progress:0.0} of {SiegeRules.HoldHours:0} h" : $"{t.Name}: siege, {s.Standing} fighters stand (break at {s.Allowed})";
        var taken = Faction.Conquests.Taken.LastOrDefault(x => x.Town == t.Town);
        var ps = Politics(); if (ps == null) return t.Name + ": waiting for the world";
        try {
            var game = Bridge.Get(ps, "game");
            if (Bridge.UniqueState(game, t.Marker) == 0) return t.Name + ": yours" + (taken != null ? $" (taken day {taken.Day})" : "");
        } catch { return t.Name + ": waiting for the world"; }
        if (lastSeen.TryGetValue(t.Town, out var seen)) {
            if (!seen.Eligible && seen.Why.Length > 0) return $"{t.Name}: {seen.Why}";
            if (seen.Loaded) return $"{t.Name}: {seen.HolderName}, {seen.Defenders} fighters; you have {seen.Holders} inside";
            return $"{t.Name}: held by {seen.HolderName}; go there with your people";
        }
        return $"{t.Name}: go there with your people";
    }
}
