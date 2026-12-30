using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data;

namespace KuoLivingWorld;

/// <summary>
/// The game behind <see cref="IPolitics"/>: the world's unique table and message log, the placed towns, and the engine's own town-override choice
/// (<c>PopulationSystem.Replace</c>: of the current record's <c>override town</c> list, the candidates whose every world state holds, the one with
/// the most, the first of equals; never for a town of the player's faction), evaluated with a <see cref="WorldStates"/> of this mod's own over
/// the live unique table. It only reads, except the recovery markers, which are uniques of the overhaul that no squad ever makes.
/// </summary>
sealed class WorldGame(PopulationData data) : IWar
{
    readonly WorldStates states = new(data.Db, data.Relations);
    // New Meitou builds take the world's mod-state registry alongside the unique table.
    // Resolve the engine signature once so the same mod build also supports the earlier games.
    static readonly PropertyInfo? ModStates = typeof(World).GetProperty("ModStatesOrNull");
    static readonly MethodInfo? RefreshWithMods = ModStates is { } mods
        ? typeof(WorldStates).GetMethod("Refresh", [typeof(UniqueCharacters), typeof(int), mods.PropertyType])
        : null;
    static readonly MethodInfo RefreshStates = RefreshWithMods
        ?? typeof(WorldStates).GetMethod("Refresh", [typeof(UniqueCharacters), typeof(int)])
        ?? throw new MissingMethodException(typeof(WorldStates).FullName, "Refresh");
    readonly Dictionary<string, List<RecordLink>> gates = new(StringComparer.Ordinal);
    World? world;
    long refreshed = -1;

    internal void Use(World w)
    {
        world = w;
        refreshed = -1;
    }

    World W => world ?? throw new InvalidOperationException("no world");

    /// <summary>(2.1.0) The world, for the gestures' events (KuoRaces.Gestures.GestureEvents); null before the first tick.</summary>
    internal World? Engine => world;

    public void PostMarch(string message) => W.Post(message);

    public double GameHours => W.GameHours;
    public long UniquesVersion => W.Uniques.Version;

    public (byte State, bool Player) Unique(string id)
    {
        var e = W.Uniques.Find(id);
        return e is null ? ((byte)1, false) : ((byte)e.State, e.Player);
    }

    public bool Known(string id) => W.Uniques.Find(id) is not null;

    public int SiteCount => data.Sites.Count;
    public string SiteRecord(int site) => data.Sites[site].Record.Id;
    public string SiteCurrent(int site) => data.Sites[site].Replacement?.Id ?? data.Sites[site].Record.Id;
    public Vector3 SitePosition(int site) => data.Sites[site].Position;

    internal int PlayerFaction => W.Player.Faction >= 0 ? W.Player.Faction : data.PlayerFaction;

    public string? SiteNext(int site) => Next(site, states);

    public string? SiteFreed(int site, IReadOnlySet<string> alive) => Next(site, new Freed(states, alive));

    /// <summary>(3.22.0) The world's states as they would be with these uniques (conquest markers) alive: a state that asks for one of them dead or
    /// imprisoned does not hold, one that only asks that it is not dead does; every other is the game's own answer.</summary>
    sealed class Freed(WorldStates now, IReadOnlySet<string> alive) : IWorldStates
    {
        public bool IsTrue(string id)
        {
            if (now.Find(id) is not { } s) return false;
            if (s.NpcIs.Any(n => alive.Contains(n.Character))) return s.NpcIs.All(n => n.State == 1 && alive.Contains(n.Character)) && s.NpcIsNot.Count == 0;
            if (s.NpcIsNot.Any(n => alive.Contains(n.Character))) return s.NpcIsNot.All(n => n.State != 1 && alive.Contains(n.Character));
            return now.IsTrue(id);
        }
        public bool IsTrue(string id, int player) => IsTrue(id);
    }

    string? Next(int site, IWorldStates states)
    {
        var s = data.Sites[site];
        if (site < data.SiteFactions.Count && data.SiteFactions[site] is >= 0 and var f && f == PlayerFaction) return null;
        if (W.Uniques.Version != refreshed)
        {
            World w = W;
            RefreshStates.Invoke(this.states, RefreshWithMods is null
                ? [w.Uniques, PlayerFaction]
                : [w.Uniques, PlayerFaction, ModStates!.GetValue(w)]);
            refreshed = W.Uniques.Version;
        }
        string? best = null;
        int weight = 0;
        foreach (var link in s.Town.OverrideTown)
        {
            if (data.Db.Find(link.Id) is not { } record || (int)record.Type != Layout.Town || record.StringId == s.Replacement?.Id) continue;
            var list = Gates(record);
            if (list.Count > weight && list.All(w => IWorldStates.Passes(states, data.Db, w.Id, w.V0))) (best, weight) = (record.StringId, list.Count);
        }
        // (3.15.0) as the engine's own choice is corrected (TownKeep)
        return KuoLivingWorldMod.Facts is { } facts ? TownKeep.Decide(facts, data.Db, s.Record.Id, s.Replacement?.Id, best, states, W.Uniques, Options.Snapshot,
            n => HoldsNow(facts, n, s.Record.Id)) : best;
    }

    /// <summary>(3.25.0) Whether a nation's people live in another town than this one, by the versions in place (not the ones to come: this is asked while
    /// those are worked out).</summary>
    internal bool HoldsNow(Facts facts, string nation, string butTown)
    {
        for (int i = 0; i < data.Sites.Count; i++)
            if (SiteRecord(i) != butTown && facts.TownsByRecord.TryGetValue(SiteRecord(i), out var t) && facts.HoldingOf(t, SiteCurrent(i)) is { Condition: not "ruined" } h
                && facts.NationOf(h.Faction)?.Key == nation) return true;
        return false;
    }

    List<RecordLink> Gates(GameRecord record)
    {
        if (gates.TryGetValue(record.StringId, out var list)) return list;
        var town = TownData.From(record);
        list = [.. town.WorldState.Where(w => data.Db.Find(w.Id) is { } r && (int)r.Type == Layout.WorldEventState).DistinctBy(w => w.Id)];
        gates[record.StringId] = list;
        return list;
    }

    public void SetMarker(string id, bool dead)
    {
        if (dead) W.Uniques.Died(id, byPlayer: false);
        else W.Uniques.Freed(id);
        refreshed = -1;
    }

    // ---------------------------------------------------------------- (Phase 10) the war layer's engine calls

    PopulationSystem? Pop => W.Systems.OfType<PopulationSystem>().FirstOrDefault();

    int FactionIndex(string id) => data.Relations.IndexOf(id);

    public float SquadSize => Pop?.Settings.SquadSizeMultiplier ?? 1;

    public float RaidSize => Pop?.Settings.RaidSizeMult ?? 1;

    public bool WarsReady => Pop is { Wars.Count: > 0 };

    public (int Id, string Result) StartAssault(string faction, string campaign, int site, int forces = 0, double scale = 1)
    {
        if (Pop is not { } pop) return (-1, "no population system");
        int f = FactionIndex(faction);
        if (f < 0 || f >= pop.Wars.Count) return (-1, "the war managers are not ready");
        if (pop.CampaignOf(campaign) is not { } c) return (-1, $"no campaign {campaign}");
        // (war by strength) the army the nation can raise: the record with its num forces set for this start (the engine reads it only when it
        // starts: Required = num forces x raidSizeMult); the instance keeps the record's id, so everything after reads the record as it is.
        // (3.8.0) times the army's scale in the player's game (Warfare.SpawnScale: Army size, Squad size, and not the Raid size the engine adds)
        int want = Math.Max(1, (int)Math.Round((forces > 0 ? forces : c.NumForces) * (double.IsFinite(scale) && scale > 0 ? scale : 1)));
        if (want != c.NumForces) c = c with { NumForces = want };
        if (WarHooks.Start is null) return (-1, "the engine's campaign start was not found");
        var m = pop.Wars[f];
        object? r = WarHooks.Start.Invoke(pop, [W, m, c, CampaignTown.OfSite(site), CampaignTown.None, W.GameHours]);
        string result = r?.ToString() ?? "?";
        if (result != "Started") return (-1, result);
        var inst = m.Actives.LastOrDefault(i => i.CampaignId == c.Id && i.Target.Site == site);
        return inst is null ? (-1, "started but not found") : (inst.Id, result);
    }

    CampaignInstance? Instance(string faction, int id)
    {
        if (Pop is not { } pop) return null;
        int f = FactionIndex(faction);
        return f >= 0 && f < pop.Wars.Count ? pop.Wars[f].Actives.FirstOrDefault(i => i.Id == id) : null;
    }

    public AssaultLook? Assault(string faction, int id)
    {
        if (Instance(faction, id) is not { } inst) return null;
        var table = W.Characters;
        bool loaded = false;
        int standing = 0;
        foreach (int pid in inst.Platoons)
        {
            if (W.Platoons.Find(pid) is not { } p) continue;
            if (p.State == PlatoonState.Loaded && W.Squads.Find(p.SquadId) is { } squad)
            {
                loaded = true;
                foreach (var m in squad.Members)
                {
                    if (!table.TryResolveNext(m, out int s) || !table.Next[s].Alive || table.Cold(s) is not { } mc) continue;
                    if (!mc.CarriedBy.IsNone || mc.IsImprisoned || mc.Medical is { Incapacitated: true }) continue;
                    standing++;
                }
            }
            else standing += OffscreenMen(p);
        }
        return new AssaultLook(inst.Phase, inst.PhaseStart, inst.Men, standing, loaded, inst.FoughtPlayer);
    }

    /// <summary>
    /// (1.3.0) The men of a squad that is not in the world, as the engine counts its campaign's men (<c>PopulationSystem.LivingOf</c>): none when it
    /// marked the squad dead (every member died while loaded: <c>DeclareDead</c>); its stored members that are not dead (the engine keeps the stored
    /// squad, dead and living, when it unloads, and never lowers <see cref="Platoon.Size"/>); a save's never-made squad at its size; a save's squad
    /// by its living members; else its size (a squad never in the world has lost no one). Knocked-out members count: they recover off screen.
    /// 1.2.0 counted every such squad at its starting size, dead or not.
    /// </summary>
    internal static int OffscreenMen(Platoon p)
    {
        if (p.Dead) return 0;
        if (p.Stored is { Members.Count: > 0 } stored) return stored.Members.Count(m => m.Cold.Medical is not { Dead: true });
        if (p.Unmade) return Math.Max(0, p.Size);
        if (p.Saved is { } saved) return saved.Members.Count(m => !m.Dead && !m.Gone);
        return Math.Max(0, p.Size);
    }

    public void EndAssault(string faction, int id, bool victory, bool quiet = false)
    {
        if (Pop is not { } pop || Instance(faction, id) is not { } inst || inst.Phase == 2) return;
        if (quiet)
        {
            // The engine's own quiet end (as its cannibal retreat): phase 2, no message, no follow-up; the platoons go home and it is removed after 3 h.
            inst.Phase = 2;
            inst.PhaseStart = W.GameHours;
            inst.FightStart = -1;
            return;
        }
        var method = victory ? WarHooks.Victory : WarHooks.Defeat;
        if (method is null || pop.CampaignOf(inst.CampaignId) is not { } c) return;
        // (3.7.0) Meitou 0.26.3-nightly.20261205 gave Victory the raid's outcome (for player-town raid observers); a war's decided win is Won.
        if (victory) method.Invoke(pop, [W, pop.Wars[inst.Faction], c, inst, W.GameHours, RaidOutcome.Won]);
        else method.Invoke(pop, [W, pop.Wars[inst.Faction], c, inst, W.GameHours]);
    }

    public void DropRetries(string faction, string campaign)
    {
        if (Pop is not { } pop) return;
        int f = FactionIndex(faction);
        if (f >= 0 && f < pop.Wars.Count) pop.Wars[f].Requests.RemoveAll(r => r.CampaignId == campaign);
    }

    public int EndStrays(IReadOnlySet<string> campaigns, IReadOnlyCollection<(string Faction, int Id)> ours)
    {
        if (Pop is not { } pop || campaigns.Count == 0) return 0;
        var mine = new HashSet<(int, int)>(ours.Select(o => (FactionIndex(o.Faction), o.Id)));
        int n = 0;
        foreach (var m in pop.Wars)
        {
            m.Requests.RemoveAll(r => campaigns.Contains(r.CampaignId));
            foreach (var inst in m.Actives.ToList())
            {
                if (inst.Phase == 2 || !campaigns.Contains(inst.CampaignId) || mine.Contains((m.Faction, inst.Id))) continue;
                inst.Phase = 2;
                inst.PhaseStart = W.GameHours;
                inst.FightStart = -1;
                n++;
            }
        }
        return n;
    }

    public bool Hostile(string a, string b)
    {
        int ia = FactionIndex(a), ib = FactionIndex(b);
        if (ia < 0 || ib < 0 || ia == ib) return false;
        return data.Relations.IsHostile(ia, ib) || data.Relations.IsHostile(ib, ia);
    }

    public bool SiteLoaded(int site) => W.LoadedZones is { } z && z.Contains(data.Sites[site].Zone);

    public int DefendersStanding(int site, string? faction)
    {
        if (!SiteLoaded(site)) return -1;
        int f = faction is null ? -1 : FactionIndex(faction);
        var s = data.Sites[site];
        var centre = new Vector2(s.Position.X, s.Position.Z);
        float r = s.Town.Radius, r2 = r * r;
        var table = W.Characters;
        int n = 0;
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!table.Next[i].Alive || table.Previous[i].Dormant || table.Cold(i) is not { } c || c.IsPlayer || c.Faction != f) continue;
            var at = table.Next[i].Position;
            if (Vector2.DistanceSquared(new Vector2(at.X, at.Z), centre) > r2) continue;
            if (!c.CarriedBy.IsNone || c.IsImprisoned || c.Medical is { Incapacitated: true }) continue;
            n++;
        }
        return n;
    }

    public bool PlayerAt(int site)
    {
        var s = data.Sites[site];
        var centre = new Vector2(s.Position.X, s.Position.Z);
        float r = s.Town.Radius, r2 = r * r;
        var table = W.Characters;
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true }) continue;
            var at = table.Next[i].Position;
            if (Vector2.DistanceSquared(new Vector2(at.X, at.Z), centre) <= r2) return true;
        }
        return false;
    }

    /// <summary>Escort distance, game units (10 a metre): 300 m.</summary>
    const float EscortUnits = 3000f;

    public bool PlayerWith(string faction, int id)
    {
        if (Instance(faction, id) is not { } inst) return false;
        var table = W.Characters;
        var at = new List<Vector2>();
        foreach (int pid in inst.Platoons)
        {
            if (W.Platoons.Find(pid) is not { } p) continue;
            if (p.State == PlatoonState.Loaded && W.Squads.Find(p.SquadId) is { } squad)
            {
                foreach (var m in squad.Members)
                    if (table.TryResolveNext(m, out int s) && table.Next[s].Alive) at.Add(new Vector2(table.Next[s].Position.X, table.Next[s].Position.Z));
            }
            else at.Add(p.Position);
        }
        if (at.Count == 0) return false;
        const float r2 = EscortUnits * EscortUnits;
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true }) continue;
            var me = new Vector2(table.Next[i].Position.X, table.Next[i].Position.Z);
            foreach (var q in at) if (Vector2.DistanceSquared(me, q) <= r2) return true;
        }
        return false;
    }

    public bool Walled(int site) => (int)data.Sites[site].Town.Type is 2 or 6;

    public double Roll(ulong key)
    {
        var purpose = KuoLivingWorldMod.Context?.RngPurpose ?? (RngPurpose)0x80000001u;
        return Rng.Float(Rng.Hash(W.Seed, key, purpose, 0x4B554F57u));
    }

    public void SetWar(string a, string b, bool war)
    {
        int ia = FactionIndex(a), ib = FactionIndex(b);
        if (ia < 0 || ib < 0 || ia == ib) return;
        if (war) { data.Relations.DeclareWar(ia, ib); data.Relations.DeclareWar(ib, ia); }
        else { data.Relations.EndWar(ia, ib); data.Relations.EndWar(ib, ia); }
    }

    public void Pay(long cats) => W.Player.Money += cats;

    public float PlayerRelation(string faction) => FactionIndex(faction) is >= 0 and var f && PlayerFaction >= 0 ? data.Relations.Get(PlayerFaction, f) : 0;

    /// <summary>(3.11.0) The relation to the player of the people of the shop in a deal, when the customer is one of the player's own people and the
    /// shop is another faction's; null otherwise (the price stays the game's).</summary>
    internal float? ShopRelation(World w, in Meitou.Simulation.Trading.TradeDeal deal)
    {
        int player = w.Player.Faction >= 0 ? w.Player.Faction : data.PlayerFaction;
        if (player < 0 || !w.Characters.TryResolveNext(deal.Customer, out int slot) || w.Characters.Cold(slot) is not { } customer) return null;
        if (customer.Faction != player || w.Squads.Find(deal.ShopSquad) is not { } shop || shop.Faction < 0 || shop.Faction == player) return null;
        return data.Relations.Get(player, shop.Faction);
    }

    public void AddPlayerRelation(string faction, float delta)
    {
        if (FactionIndex(faction) is >= 0 and var f && PlayerFaction >= 0) data.Relations.Add(PlayerFaction, f, delta);
    }

    public void RaiseRank(string faction)
    {
        if (FactionIndex(faction) is >= 0 and var f) data.Relations.RaiseRank(f, 0);
    }

    public int PlayerRank(string faction) => FactionIndex(faction) is >= 0 and var f ? data.Relations.Rank(f) : 0;

    // ---------------------------------------------------------------- (1.2.0) the player's hand in the war

    public long PlayerMoney => W.Player.Money;

    public float RelationOf(string a, string b)
    {
        int ia = FactionIndex(a), ib = FactionIndex(b);
        return ia >= 0 && ib >= 0 ? data.Relations.Get(ia, ib) : 0;
    }

    public void SetRelation(string a, string b, float value)
    {
        int ia = FactionIndex(a), ib = FactionIndex(b);
        if (ia >= 0 && ib >= 0 && ia != ib) data.Relations.Set(ia, ib, Math.Clamp(value, -100, 100));
    }

    public float SiteRadius(int site) => data.Sites[site].Town.Radius;

    internal string? FactionId(int f) => f >= 0 && f < data.Relations.Count ? data.Relations.Factions[f].Id : null;

    /// <summary>A character's key that stays the same across saves: its record, its name and its portrait serial (rolled once at spawn and saved).</summary>
    internal static ulong KeyOf(CharacterCold c) => Rng.Mix(Rng.StableHash(c.RecordId + "|" + c.Name) ^ ((ulong)(c.PortraitSerial ?? 0) << 1));

    public IReadOnlyList<PartyMember> PlayerParty()
    {
        var table = W.Characters;
        var list = new List<PartyMember>();
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { } c) continue;
            bool carried = false;
            if (!c.IsPlayer)
            {
                if (c.CarriedBy.IsNone || !table.TryResolveNext(c.CarriedBy, out int by) || table.Cold(by) is not { IsPlayer: true }) continue;
                carried = true;
            }
            var at = table.Next[i].Position;
            // (3.10.0) down: knocked out (or playing dead), imprisoned: not one to answer a muster or lie in wait
            bool down = c.Medical is { Incapacitated: true } or { PlayingDead: true } or { Dead: true } || c.IsImprisoned;
            list.Add(new PartyMember(KeyOf(c), at.X, at.Z, c.SlaveState, FactionId(c.Faction), carried, down));
        }
        return list;
    }

    public IReadOnlyList<ulong> CaptivesAt(int site)
    {
        if (!SiteLoaded(site)) return [];
        var s = data.Sites[site];
        var centre = new Vector2(s.Position.X, s.Position.Z);
        float r = s.Town.Radius, r2 = r * r;
        var table = W.Characters;
        var list = new List<ulong>();
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { } c || c.IsPlayer || !(c.IsImprisoned || c.SlaveState == 1)) continue;
            var at = table.Next[i].Position;
            if (Vector2.DistanceSquared(new Vector2(at.X, at.Z), centre) <= r2) list.Add(KeyOf(c));
        }
        return list;
    }

    // ---------------------------------------------------------------- (1.3.0) the player's fight in the war

    /// <summary>
    /// (3.10.0) A muster: the campaign's squads that are not in the world are put at walkable spots around the muster town (within the engine's own
    /// campaign spawn radius), and their road planned afresh, so the army forms up there and marches from there. A stored squad's members follow
    /// its place (they are kept relative to it). Squads in the world, or being made, keep their place: moving them would teleport people in view.
    /// </summary>
    public int FormUp(string faction, int id, int site)
    {
        if (Instance(faction, id) is not { } inst || site < 0 || site >= data.Sites.Count) return 0;
        var c = data.Sites[site].Position;
        var centre = new Vector2(c.X, c.Z);
        var purpose = KuoLivingWorldMod.Context?.RngPurpose ?? (RngPurpose)0x80000001u;
        int moved = 0;
        foreach (int pid in inst.Platoons)
        {
            if (W.Platoons.Find(pid) is not { State: PlatoonState.Unloaded, Dead: false } p) continue;
            var at = centre;
            for (int k = 0; k < 12; k++)
            {
                var spot = Rng.PointInDisc(Rng.Hash(W.Seed, (ulong)(uint)pid ^ 0x4D555354u, purpose, (ulong)k), centre, 700f);
                if (W.Walkability.IsWalkable(spot.X, spot.Y)) { at = spot; break; }
            }
            p.Position = at;
            p.Route = null;
            p.RouteGoal = null;
            p.RouteStep = 0;
            moved++;
        }
        return moved;
    }

    public IReadOnlyList<PlayerBlow> TakePlayerBlows()
    {
        var raw = BlowHook.Take(W);
        if (raw.Count == 0) return [];
        var list = new List<PlayerBlow>(raw.Count);
        foreach (var b in raw)
            if (FactionId(b.Faction) is { } f) list.Add(new PlayerBlow(b.Key, f, b.Dead, FactionId(b.MarchFaction) ?? "", b.March, b.X, b.Z, b.Roam));
        return list;
    }
}

/// <summary>The engine's private campaign members the war layer calls and patches, found by name (MeitouClient 5782c31); a missing one turns the
/// wars off with a log line.</summary>
static class WarHooks
{
    static readonly Type[] EndArgs = [typeof(World), typeof(WarManager), typeof(CampaignData), typeof(CampaignInstance), typeof(double)];
    internal static readonly MethodInfo? Start = AccessTools.Method(typeof(PopulationSystem), "Start",
        [typeof(World), typeof(WarManager), typeof(CampaignData), typeof(CampaignTown), typeof(CampaignTown), typeof(double)]);
    internal static readonly MethodInfo? Victory = AccessTools.Method(typeof(PopulationSystem), "Victory", [.. EndArgs, typeof(RaidOutcome)]);
    internal static readonly MethodInfo? Defeat = AccessTools.Method(typeof(PopulationSystem), "Defeat", EndArgs);
    internal static readonly MethodInfo? UpdateAssault = AccessTools.Method(typeof(PopulationSystem), "UpdateAssault");
    /// <summary>(3.2.0) Whom a loaded campaign squad fights besides its faction's enemies (a call of its own in 0.24.3: not inlined).</summary>
    internal static readonly MethodInfo? Targets = AccessTools.Method(typeof(PopulationSystem), "AssaultTargets",
        [typeof(World), typeof(CampaignInstance), typeof(bool)]);

    internal static string? Missing()
    {
        var gone = new List<string>();
        if (Start is null) gone.Add("PopulationSystem.Start");
        if (Victory is null) gone.Add("PopulationSystem.Victory");
        if (Defeat is null) gone.Add("PopulationSystem.Defeat");
        if (UpdateAssault is null) gone.Add("PopulationSystem.UpdateAssault");
        return gone.Count == 0 ? null : string.Join(", ", gone);
    }

    /// <summary>Installs the hold (<see cref="WarHold"/>): a prefix on the engine's phase 1 decision that skips it for the war assaults.</summary>
    internal static string Install(Harmony harmony)
    {
        if (Missing() is { } gone) return $"off (missing {gone})";
        harmony.Patch(UpdateAssault, prefix: new HarmonyMethod(typeof(WarHooks), nameof(HoldPrefix)));
        return "on";
    }

    /// <summary>(3.2.0) Installs the war hosts' targets (<see cref="TargetsPostfix"/>). Apart from <see cref="Install"/>: without it the wars go on.</summary>
    internal static string InstallTargets(Harmony harmony)
    {
        if (Targets is null) return "off (PopulationSystem.AssaultTargets not found)";
        harmony.Patch(Targets, postfix: new HarmonyMethod(typeof(WarHooks), nameof(TargetsPostfix)));
        return "on";
    }

    /// <summary>
    /// (3.2.0, a player report: "entered into shek kingdom as recruit and got attacked by them at the battle field") A war host storms the people of
    /// the town it marches on, not everyone. Its assault package is the game's <c>Package_WarAssault</c> (signal 20), made for raids on the player's
    /// own base: while it storms, its squads take every man in the town and everyone in no town for an enemy, whatever their relations, so a host
    /// cut down the player who serves it, its allies on a joint march, and the neutral traders and travellers there. The engine's other answer
    /// (a hostile campaign whose package is no WarAssault) is kept instead: the target's faction. Its faction's enemies by relation stay enemies
    /// (the war's two sides are at war with each other), and whoever fights it is fought back. Every other campaign is the game's as before.
    /// </summary>
    static void TargetsPostfix(CampaignInstance inst, ref WarTargets __result)
    {
        if (!__result.Everyone || !WarHold.Campaigns.Contains(inst.CampaignId)) return;
        __result = inst.Enemy >= 0 ? new WarTargets(inst.Enemy, false, CampaignTown.None) : WarTargets.None;
    }

    static bool HoldPrefix(CampaignInstance inst, ref bool __result)
    {
        if (!WarHold.Holds(inst.CampaignId)) return true;
        __result = false;
        return false;
    }
}

/// <summary>
/// The tick system: one per world (made again for every new game and load). Placed before the population, so a recovery marker set at the start
/// of a game day is read by the same tick's town loads. Hashed (determinism check) and saved in the mod's sidecar.
/// </summary>
sealed class PoliticsSystem : ITickSystem, IStateHashed, IModSaveData, IWorldReady, Meitou.Simulation.Trading.ITradePriceFilter
{
    /// <summary>The name the system is registered under (<c>AddSystem</c>), which keys its entry in the save's sidecar.</summary>
    internal const string SystemName = "kuo politics";
    internal static volatile PoliticsSystem? Current;
    internal readonly Chronicle Chronicle;
    internal readonly Warfare War;
    internal readonly Career Career;
    readonly WorldGame game;
    readonly Facts facts;
    readonly string[] siteRecords;
    /// <summary>(3.5.0) The news of a career an import brought, told once the chronicle has started (its first hour). Not saved: a save made
    /// before the first tick after the import keeps the career, not these lines.</summary>
    List<string>? importNews;
    readonly PopulationData population;
    readonly Recruiters? recruiters;
    internal bool RecruiterTemplate(string id) => recruiters?.OwnsTemplate(id) == true;
    /// <summary>(3.8.0) For <see cref="RealmApi"/>: the facts and the world this system plays (used on the simulation's thread only).</summary>
    internal Facts FactsNow => facts;
    internal WorldGame Game => game;
    internal string? RecruiterStatus => recruiters?.Status;
    bool read;
    /// <summary>(3.1.1) The data-file warnings (<see cref="DataCheck"/>) posted in this world.</summary>
    bool warned;
    /// <summary>The container of the sidecar: 1 = the chronicle alone (Phase 9), 2 = chronicle, wars, career (Phase 10).</summary>
    internal const int SaveVersion = 2;

    internal PoliticsSystem(Facts facts, PopulationData data, RecruiterRoster? roster = null)
    {
        population = data;
        this.facts = facts;
        siteRecords = [.. data.Sites.Select(s => s.Record.Id)];
        TownRepair.Reset();                 // (2.1.2) a new world: nothing to repair until a save's sidecar says so
        WarBanners.Reset();                 // (3.21.0)
        if (roster is not null) recruiters = new Recruiters(data, roster);
        game = new WorldGame(data);
        Chronicle = new Chronicle(facts, siteRecords, () => Options.Snapshot);
        (War, Career) = Wire(facts, Chronicle, () => Options.Snapshot);
    }

    /// <summary>The war layer and the career hooked onto a chronicle (shared with the offline checks).</summary>
    internal static (Warfare, Career) Wire(Facts facts, Chronicle chronicle, Func<Options> options)
    {
        var war = new Warfare(facts, chronicle, options);
        var career = new Career(facts, chronicle, options);
        war.Career = career;
        career.War = war;
        chronicle.LeaderChanged = (g, l, was, now, player) =>
        {
            career.LeaderHarmed(g, l, was, now, player);
            war.LeaderHarmed(g, l, was, now, player);
        };
        chronicle.AfterHour = (g, newDay) =>
        {
            if (g is not IWar w) return;
            war.Hourly(w, newDay);
            career.Hourly(w);       // (3.8.0) the towns of the player's own power
            if (newDay) career.Daily(w);
        };
        return (war, career);
    }

    internal bool RecruiterEligible(World world, CharacterId speaker, int index)
    {
        if (recruiters is null) return false;
        var dialogueGame = new WorldGame(population);
        dialogueGame.Use(world);
        return recruiters.EligibleNation(Career, dialogueGame, world, speaker, index);
    }

    internal void RecruiterQuote(DialogueAct act, bool confirm)
    {
        if (recruiters is null) return;
        var dialogueGame = new WorldGame(population);
        dialogueGame.Use(act.World);
        recruiters.Dialogue(Career, dialogueGame, act, confirm);
        if (confirm) PublishWar();
    }

    /// <summary>(3.11.0) The engine's trade price filter: a shop whose people are the player's ally (relation at least the design's [allies] relation)
    /// sells to the player's people for less and buys from them for more (<see cref="Warfare.PriceFactor"/>). Setting "Allies trade at better prices".
    /// Reads the relations and the settings copy only; changes no state.</summary>
    public long Price(World world, in Meitou.Simulation.Trading.TradeDeal deal, long price)
    {
        var o = Options.Snapshot;
        if (!o.AlliesTrade || price <= 0 || game.ShopRelation(world, deal) is not float relation) return price;
        double f = Warfare.PriceFactor(facts.File.Allies, relation, deal.Sell);
        return f == 1 ? price : Math.Max(deal.Sell ? price : 1, (long)Math.Round(price * f));
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        Options.Take();
        WarHold.On = Options.Snapshot.Wars;
        // (3.10.0) an ambush the player lays watches their blows too, with "Your fighting wears nations down" off
        BlowHook.On = Options.Snapshot.Wars && (Options.Snapshot.PlayerBlows || War.SortieActive);
        WarBounties.On = Options.Snapshot.WarNoBounties;
        (Household.Own, Household.LockedIn) = (Options.Snapshot.OwnGoods, Options.Snapshot.LockedInVisitors);     // (3.20.0)
        game.Use(world);
        Banners.Step(population, facts, Options.Snapshot.HolderBanners);      // (3.18.0) what is drawn only: no state
        if (!warned)
        {
            warned = true;
            foreach (var w in DataCheck.Warnings) world.Post(w);
        }
        try
        {
            if (read) { read = false; Chronicle.PublishNow(game); }
            // (1.3.0) the player's blows the last combat step saw, booked before the hour (taken even when they do not count: the queue empties)
            var blows = game.TakePlayerBlows();
            if (Chronicle.Started && blows.Count > 0) { War.PlayerBlows(game, blows); War.SortieBlows(game, blows); acted++; }
            recruiters?.Step(world);
            OldSaves(world, population);
            foreach (var c in commands)
            {
                if (c is CallRecruiterCommand recruiter) recruiters?.Command(world, recruiter.Cancel);
                else if (c is ServeCommand serve) Career.Serve(game, serve.Nation);
                else if (!Chronicle.Started) continue;
                else if (c is CallAssaultCommand call) War.Call(game, call.Town);
                else if (c is RecruitCommand rc) War.Recruit(game, rc.Men);
                else if (c is ArmCommand) War.Arm(game);
                else if (c is AidPowerCommand ap) War.AidPower(game, ap.Nation, ap.Men);     // (3.23.0) Career > Other powers
                else if (c is AllianceCommand ac) War.Broker(game, ac.Partner);
                else if (c is SortieCommand sc) War.LieInWait(game, sc.Town);       // (3.10.0) Career > Field orders
                else continue;
                acted++;
            }
            ServiceStates.Step(world, Career.Served);
            Custody.Step(world, facts);         // (3.22.0) a captured leader reaches his cell though the player leaves
            if (world.SystemOf<PopulationSystem>() is { } people) TownFolk.Step(world, people, population, facts, War);      // (3.24.0) neighbours of the swamp war side with their town
            Chronicle.Step(game);
            if (importNews is { } told && Chronicle.Started)
            {
                importNews = null;
                foreach (var line in told) Chronicle.Tell(NewsKind.Career, line);
            }
            if (Chronicle.Started && Options.Snapshot.Wars) War.Watch(game);
            WarBanners.Step(world, population, War.Assaults, Chronicle.SiteOf);      // (3.21.0) a besieged town raises its banners
            // (3.10.0) the musters whose hour has come leave, and the ambush's clocks (Watch returns early without an operation under way)
            if (Chronicle.Started && Options.Snapshot.Wars) War.FieldOrders(game);
            PublishWar();
        }
        catch (Exception e)
        {
            // Crash isolation (Dynamic Wasteland's lesson): one bad day is logged and the game goes on; the chronicle tries again next hour.
            KuoLivingWorldMod.Context?.LogError($"political day failed: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>(KUO Standalone) Fixes only saves of the normal KUO need (Envoys: 3.2.0 and older), by the one rule that also decides the town repair.</summary>
    internal static void OldSaves(World world, PopulationData data)
    {
        if (TownRepair.Needed) Envoys.Step(world, data);
    }

    /// <summary>What the CHRONICLE's Wars and Career pages show (an immutable copy, swapped in by the tick).</summary>
    internal volatile WarViewData WarView = WarViewData.Empty;
    (int Changes, int Day, long Money, int Acted, int Field) published = (-1, -1, -1, -1, -2);
    int acted;

    void PublishWar()
    {
        // (1.2.0) the Career page's acts also read the purse and the day, and change with every act
        // (3.10.0) and every game hour while a muster or an ambush is under way (their clocks, and the people at the muster town)
        var key = (Chronicle.Changes, Chronicle.Day, game.PlayerMoney, acted, War.FieldKey(game));
        if (published == key) return;
        published = key;
        WarView = new WarViewData([.. War.Lines(game)], [.. Career.Lines()], Career.Served, War.Won, War.Lost,
            [.. Career.Merit.Select(m => (m.Key, m.Value, Career.RankName(m.Key)))], War.AtWar, War.Truces, War.UnderWay, War.Skirmishes)
        { Hand = War.Hand(game), Unrisen = War.Unrisen(), Field = War.Field(game) };
    }

    public void Hash(ref StateHasher hasher)
    {
        Chronicle.Hash(ref hasher);
        War.Hash(ref hasher);
        Career.Hash(ref hasher);
        recruiters?.Hash(ref hasher);
    }

    public void Write(Stream stream)
    {
        WriteAll(stream, Chronicle, War, Career);
        recruiters?.Write(stream);
        TownRepair.Write(stream);           // (2.1.2) last: a save without it was made before 2.1.2
        WarBanners.Write(stream);           // (3.21.0) after it: a save without it answers its sieges afresh
    }

    public void Read(Stream stream)
    {
        TownRepair.Pending = TownRepair.Needed;     // (2.1.2) a sidecar without the block below: a save made before 2.1.2 (never in an edition without the repair)
        try
        {
            foreach (var note in ReadAll(stream, Chronicle, War, Career)) KuoLivingWorldMod.Context?.Log(note);
            recruiters?.Read(stream);
            read = true;
            KuoLivingWorldMod.Context?.Log(TownRepair.Read(stream));
            WarBanners.Read(stream);        // (3.21.0)
        }
        catch (Exception e)
        {
            KuoLivingWorldMod.Context?.LogError($"saved chronicle unreadable ({e.Message}): starting afresh");
        }
    }

    // ---------------------------------------------------------------- (3.5.0) a save imported into a new world

    /// <summary>
    /// (3.5.0, a player report: "Importing resets career progress for me") The world is ready (docs/modding.md "World ready"): after an import, the
    /// career of the save it came from. The game starts an imported world with every mod's system as made (it hands no mod its sidecar), but tells
    /// the save's folder (<c>world.Start</c>), so the career is read from that save's own sidecar (<c>meitou-mods/&lt;mod id&gt;.dat</c>, this
    /// system's entry) and taken over (<see cref="Career.TakeImported"/>); the chronicle and the wars start afresh, as the game's own world does. A new
    /// game and a load do nothing here. Any failure is logged and the career starts afresh.
    /// </summary>
    public void Ready(World world, bool fromSave)
    {
        game.Use(world);
        Options.Take();
        DrifterPeace.Mend(population.Relations, population.Factions);      // (3.15.0) before the import's early way out: every load
        if (world.Start.Kind != WorldStartKind.Import) return;
        JailAgain(world);
        if (!Options.Snapshot.CareerOn || !Options.Snapshot.CareerImport)
        {
            KuoLivingWorldMod.Context?.Log("import: the career starts afresh (setting)");
            return;
        }
        string note;
        string? warning = null;
        try
        {
            byte[]? entry = SidecarEntry(world.Start.SaveFolder, KuoLivingWorldMod.Context?.Id, out string where);
            if (entry is null)
            {
                note = $"import: {where}: the career starts afresh";
                warning = $"Career could not be restored: {where}.";
            }
            else
            {
                note = ImportCareer(game, entry);
                if (importNews is null) warning = "Career could not be restored: the source save has no readable KUO career.";
            }
        }
        catch (Exception e)
        {
            note = $"import: the imported save's career could not be read ({e.GetType().Name}: {e.Message})";
            warning = "Career could not be restored: KUO could not read the source save's career.";
        }
        KuoLivingWorldMod.Context?.Log(note);
        if (importNews is null && warning is not null) importNews = [warning];
        if (importNews is [var first, ..]) world.Post(first);
    }

    /// <summary>(3.25.0, "the Dust Bandits, Hill Marauders and Black Dragon Ninja's retake their towers when I import the game") The engine's import keeps
    /// the unique people who are dead and forgets the ones in a jail: they come back free, and the tables give them their towers again. The chronicle of
    /// the imported save knows who was jailed, so they are prisoners here too. The setting "Jailed leaders stay jailed when you import".</summary>
    void JailAgain(World world)
    {
        if (!Options.Snapshot.JailedImport) return;
        try
        {
            if (SidecarEntry(world.Start.SaveFolder, KuoLivingWorldMod.Context?.Id, out _) is not { } entry) return;
            var c = new Chronicle(facts, siteRecords, () => Options.Snapshot);
            var (w, k) = Wire(facts, c, () => Options.Snapshot);
            ReadAll(new MemoryStream(entry, writable: false), c, w, k);
            var again = Jailed(c.Leaders, id => world.Uniques.Find(id) is { } e ? (byte)e.State : null, world.Uniques.All.Any(u => u.Value.State == UniqueState.Dead));
            foreach (var (id, player) in again) world.Uniques.Captured(id, player);
            if (again.Count > 0) KuoLivingWorldMod.Context?.Log($"import: {again.Count} leaders jailed in the imported save are prisoners here too: "
                + string.Join(", ", again.Select(l => facts.File.Leaders.FirstOrDefault(f => f.Id == l.Id)?.Name ?? l.Id)));
        }
        catch (Exception e) { KuoLivingWorldMod.Context?.LogError($"import: the jailed leaders could not be read ({e.GetType().Name}: {e.Message}): they are free again"); }
    }

    /// <summary>The leaders to jail again. <paramref name="now"/>: a leader's state in the new world, null when the import brought nothing of them (whoever
    /// came with the player's own people is left alone). <paramref name="deadKept"/>: the new world knows a dead unique; when the imported save had a dead
    /// leader and it does not, the player imported without the dead, to start with everyone alive, and nobody is jailed.</summary>
    internal static List<(string Id, bool Player)> Jailed(IReadOnlyDictionary<string, (byte State, bool Player)> saved, Func<string, byte?> now, bool deadKept)
    {
        if (!deadKept && saved.Values.Any(l => l.State == 0)) return [];
        return [.. saved.Where(l => l.Value.State == 2 && now(l.Key) is null).Select(l => (l.Key, l.Value.Player))];
    }

    /// <summary>
    /// (3.5.0) Takes over the career in a sidecar entry of this system (<paramref name="entry"/>, as <see cref="Write"/> wrote it): read into a
    /// chronicle, wars and career of its own, of which only the career is kept. Sets the news for the first hour; returns the log line.
    /// </summary>
    string ImportCareer(IWar g, byte[] entry)
    {
        string note = TakeCareer(facts, siteRecords, Career, g, entry, Options.Snapshot, out var lines);
        if (lines.Count > 0)
        {
            importNews = [.. lines];
            PublishWar();
        }
        return note;
    }

    /// <summary>(3.5.0) <see cref="ImportCareer"/>'s rule, shared with the offline checks: the sidecar entry read into a chronicle, wars and
    /// career of its own, and the career taken over by <paramref name="into"/> (<see cref="Career.TakeImported"/>). <paramref name="lines"/>: the
    /// news (none when nothing was taken over). Returns the log line.</summary>
    internal static string TakeCareer(Facts facts, IReadOnlyList<string> siteRecords, Career into, IWar g, byte[] entry, Options o,
        out IReadOnlyList<string> lines)
    {
        lines = [];
        if (!o.CareerOn || !o.CareerImport) return "import: the career starts afresh (setting)";
        var c = new Chronicle(facts, siteRecords, () => o);
        var (w, k) = Wire(facts, c, () => o);
        var notes = ReadAll(new MemoryStream(entry, writable: false), c, w, k, out bool careerRead);
        if (!careerRead) return $"import: the imported save holds no career this version reads ({string.Join("; ", notes)}): the career starts afresh";
        lines = into.TakeImported(g, k);
        return "import: " + string.Join(" ", lines);
    }

    /// <summary>
    /// (3.5.0) This system's entry in the sidecar of the save in <paramref name="folder"/> (<c>meitou-mods/&lt;modId&gt;.dat</c>, docs/formats/save.md
    /// "Mod data": the magic MTMD, format version 1, the entry count, then each entry's system name, length and bytes), or null with the reason.
    /// </summary>
    internal static byte[]? SidecarEntry(string? folder, string? modId, out string why)
    {
        why = "";
        if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(modId)) { why = "the game did not say which save was imported"; return null; }
        string path = Path.Combine(folder, "meitou-mods", modId + ".dat");
        if (!File.Exists(path)) { why = "the imported save was made without the overhaul's code layer"; return null; }
        var entries = ReadSidecar(File.ReadAllBytes(path));
        if (entries.TryGetValue(SystemName, out var entry)) return entry;
        why = "the imported save holds no politics of the overhaul";
        return null;
    }

    /// <summary>The entries of a sidecar file by system name (its format above); throws <see cref="InvalidDataException"/> for one that is not.</summary>
    internal static Dictionary<string, byte[]> ReadSidecar(byte[] file)
    {
        const uint Magic = 0x444D544D;      // "MTMD"
        using var r = new BinaryReader(new MemoryStream(file, writable: false), System.Text.Encoding.UTF8);
        try
        {
            if (r.ReadUInt32() != Magic) throw new InvalidDataException("not a mod data file");
            int version = r.ReadInt32();
            if (version != 1) throw new InvalidDataException($"mod data format {version}, this version reads 1");
            var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                string name = r.ReadString();
                int length = r.ReadInt32();
                if (length < 0 || length > r.BaseStream.Length - r.BaseStream.Position) throw new InvalidDataException($"entry '{name}' has a bad length");
                entries[name] = r.ReadBytes(length);
            }
            return entries;
        }
        catch (EndOfStreamException e)
        {
            throw new InvalidDataException("mod data file cut short", e);
        }
    }

    /// <summary>The sidecar: container version, the chronicle (its own versioned block), the wars, the career.</summary>
    internal static void WriteAll(Stream stream, Chronicle c, Warfare war, Career career)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(-SaveVersion);          // negative: a Phase 9 sidecar starts with the chronicle's own version (1)
        w.Flush();
        c.Write(stream);
        war.Write(w);
        career.Write(w);
    }

    /// <summary>Reads a sidecar of either version (Phase 9's holds the chronicle alone: the wars and the career start afresh). Notes to log.</summary>
    internal static List<string> ReadAll(Stream stream, Chronicle c, Warfare war, Career career) => ReadAll(stream, c, war, career, out _);

    /// <summary><see cref="ReadAll(Stream, Chronicle, Warfare, Career)"/>; <paramref name="careerRead"/>: the career was read (3.5.0, an import).</summary>
    internal static List<string> ReadAll(Stream stream, Chronicle c, Warfare war, Career career, out bool careerRead)
    {
        careerRead = false;
        var notes = new List<string>();
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        long start = stream.Position;
        int v = r.ReadInt32();
        if (v >= 0)
        {
            stream.Position = start;
            if (c.Read(stream) is { } n1) notes.Add(n1);
            notes.Add("a Phase 9 chronicle: the wars and the career start afresh");
            return notes;
        }
        if (-v != SaveVersion) { notes.Add($"saved politics version {-v} is not {SaveVersion}: starting afresh"); return notes; }
        if (c.Read(stream) is { } n) { notes.Add(n); return notes; }
        if (war.Read(r) is { } n2) { notes.Add(n2); return notes; }
        if (career.Read(r) is { } n3) notes.Add(n3);
        else careerRead = true;
        return notes;
    }
}

/// <summary>The war and career pages' view (Phase 10).</summary>
sealed record WarViewData(IReadOnlyList<string> Wars, IReadOnlyList<string> Career, string Served, int Won, int Lost,
    IReadOnlyList<(string Nation, int Merit, string Rank)> Merit, int AtWar = 0, int Truces = 0, int UnderWay = 0, int Skirmishes = 0)
{
    /// <summary>(1.2.0) The Career page's acts.</summary>
    public HandView Hand { get; init; } = HandView.Empty;
    /// <summary>(KUO Standalone, Task 5.3) The nations that have not risen (their wars all wait): the Career page lists them not.</summary>
    public IReadOnlyList<string> Unrisen { get; init; } = [];
    /// <summary>(3.10.0) The Career page's Field orders: musters and the ambushes the player lays.</summary>
    public FieldView Field { get; init; } = FieldView.Empty;
    internal static readonly WarViewData Empty = new([], [], "", 0, 0, []);
}
