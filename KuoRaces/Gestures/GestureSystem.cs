using Meitou.Data.Gameplay.Combat;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Combat;

namespace KuoRaces.Gestures;

/// <summary>
/// The gestures' serial step in one world (a system is built per world): takes the settings, ends the plays that may not go on (every tick,
/// only the playing characters are looked at), rolls new ones every beat over the loaded characters, lets shopkeepers bow, and publishes the
/// table for the source by one swap. All decisions are the <see cref="Scheduler"/>'s, from views of the tick just stepped and rolls of
/// <c>Rng.Hash</c> with KUO's purpose, so they repeat on any run and thread count; the plays enter the state hash. A fault is caught and
/// logged once, and gestures stop in that world (a throw would stop the system: engine docs "Tick systems").
/// </summary>
sealed class GestureSystem : ITickSystem, IStateHashed
{
    readonly GestureCatalog _catalog;
    readonly CombatTechnique?[] _techniques;
    readonly string?[] _vanilla;
    readonly HashSet<string> _races;
    readonly CombatSystem? _combat;
    readonly HashSet<int> _seatPoses;
    readonly RngPurpose _purpose;
    readonly ModContext _log;
    readonly float _chanceScale;
    readonly float _logEverySeconds;
    Scheduler? _scheduler;
    bool _failed, _wasOff;
    readonly List<CharacterView> _views = [];
    readonly List<(float X, float Z)> _players = [];
    // R6
    readonly IReadOnlyDictionary<int, int> _flavourOf;
    readonly IReadOnlyDictionary<string, int> _factionIndex;
    readonly List<(float X, float Z, int Faction)> _down = [];
    bool _ordered;

    public GestureSystem(GestureCatalog catalog, CombatTechnique?[] techniques, string?[] vanilla, HashSet<string> races, CombatSystem? combat,
        Meitou.Data.Gameplay.AnimationLibrary? library, RngPurpose purpose, ModContext log,
        IReadOnlyDictionary<int, int>? flavourOf = null, IReadOnlyDictionary<string, int>? factionIndex = null)
    {
        _flavourOf = flavourOf ?? new Dictionary<int, int>();
        _factionIndex = factionIndex ?? new Dictionary<string, int>();
        // the seat poses' indices in the animation library (a layer's Definition), by record name
        var names = new HashSet<string>(catalog.Rules.SeatPoses ?? [], StringComparer.OrdinalIgnoreCase);
        _seatPoses = library is null ? [] : [.. library.Definitions.Select((d, i) => (d, i)).Where(x => !x.d.Technique && names.Contains(x.d.Name)).Select(x => x.i)];
        _catalog = catalog;
        _techniques = techniques;
        _vanilla = vanilla;
        _races = races;
        _combat = combat;
        _purpose = purpose;
        _log = log;
        _chanceScale = catalog.File.Test is { ChanceScale: > 0 } t ? t.ChanceScale : 1f;
        _logEverySeconds = catalog.File.Test is { LogEverySeconds: > 0 } l ? l.LogEverySeconds : 0;
    }

    /// <summary>R6: the player's "Gesture: ..." orders (<see cref="GestureOrder"/>, KuoRaces' own command type).</summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (_failed) return;
        try
        {
            foreach (var c in commands)
            {
                if (c is not GestureOrder o) continue;
                var s = Sched(world);
                GestureSettings.Take();
                _views.Clear();
                foreach (var id in o.Characters)
                    if (View(world, id.Slot) is { } v && v.Generation == id.Generation) _views.Add(v);
                _ordered |= s.Order(world.Tick, o.Verb, _views, GestureSettings.Snapshot);
            }
        }
        catch (Exception e)
        {
            _failed = true;
            GestureSource.Publish(world, Published.None);
            _log.LogError($"gestures stopped in this world ({e.GetType().Name}: {e.Message})");
        }
    }

    bool _testOrdered;

    Scheduler Sched(World world)
    {
        if (_scheduler is { } s) return s;
        s = _scheduler = new Scheduler(_catalog, world.TickSeconds);
        s.SetFlavourFactions(_flavourOf);
        return s;
    }

    public void SlowWorld(World world)
    {
        if (_failed) return;
        try
        {
            Step(world);
        }
        catch (Exception e)
        {
            _failed = true;
            GestureSource.Publish(world, Published.None);
            _log.LogError($"gestures stopped in this world ({e.GetType().Name}: {e.Message})");
        }
    }

    void Step(World world)
    {
        var s = Sched(world);
        GestureSettings.Take();
        var settings = GestureSettings.Snapshot;
        long tick = world.Tick;
        if (_catalog.FrequencyOf(settings.Frequency) <= 0)
        {
            if (!_wasOff && s.Clear()) Publish(world, s);
            _wasOff = true;
            return;
        }
        _wasOff = false;

        bool changed = s.EndPlays(tick, slot => View(world, slot)) | _ordered;
        _ordered = false;
        if (_catalog.File.Test is { OrderVerb: { } verb } test && !_testOrdered && tick * world.TickSeconds >= test.OrderAfterSeconds)
        {
            _testOrdered = true;
            _views.Clear();
            var table = world.Characters;
            for (int slot = 0; slot < table.HighWater; slot++)
                if (table.Cold(slot) is { IsPlayer: true } && View(world, slot) is { } v) _views.Add(v);
            long before = s.Stats.Ordered;
            changed |= s.Order(tick, verb, _views, settings);
            _log.Log($"gestures test: ordered \"{verb}\" to {_views.Count} of your people at tick {tick}: {s.Stats.Ordered - before} started");
        }
        foreach (var e in GestureEvents.Take(world))
            if (Contexts.EventFromKey(e.Kind) is { } kind && _factionIndex.TryGetValue(e.Faction, out int f))
                s.Post(kind, f, e.X, e.Z, e.RadiusMetres, tick);
        if (tick % s.BowCheckTicks == 0)
        {
            _views.Clear();
            _down.Clear();
            var table = world.Characters;
            var next = table.Next;
            for (int slot = 0; slot < table.HighWater; slot++)
            {
                if (View(world, slot) is { } v) _views.Add(v);
                ref readonly var h = ref next[slot];
                if (!h.Dormant && table.Cold(slot) is { } cold && (!h.Alive || cold.Medical?.Unconscious == true))
                    _down.Add((h.Position.X, h.Position.Z, cold.Faction));
            }
            ulong seed = world.Seed;
            changed |= s.Second(tick, _views, _down, settings,
                (slot, generation, n) => Rng.Hash(seed, Rng.Key(new CharacterId(slot, generation)), _purpose, n));
        }
        if (s.IsBeat(tick))
        {
            _views.Clear();
            var table = world.Characters;
            for (int slot = 0; slot < table.HighWater; slot++)
                if (View(world, slot) is { } v) _views.Add(v);
            ulong seed = world.Seed;
            changed |= s.Beat(tick, world.Hour, _views, settings, _chanceScale,
                (slot, generation, n) => Rng.Hash(seed, Rng.Key(new CharacterId(slot, generation)), _purpose, n));
            if (_logEverySeconds > 0)
            {
                var why = _views.Where(v => Contexts.BarRows.Contains(v.Row))
                    .GroupBy(v => $"task {v.Task} {Contexts.WhyNot(v, _catalog.Rules.MovingSpeed) ?? "ok"}").Select(g => $"{g.Key}: {g.Count()}");
                _log.Log($"gestures test: bar rows at tick {tick}: {string.Join(", ", why)}");
            }
        }
        if (tick % s.BowCheckTicks == 0 && s.ShopSlots.Count > 0 && settings.Bow)
        {
            Players(world);
            if (_players.Count > 0)
            {
                _views.Clear();
                foreach (int slot in s.ShopSlots)
                    if (View(world, slot) is { } v) _views.Add(v);
                changed |= s.Bows(tick, _views, _players, settings);
            }
        }
        if (changed) Publish(world, s);
        if (_logEverySeconds > 0 && tick % Math.Max(1, (long)MathF.Round(_logEverySeconds / world.TickSeconds)) == 0) _log.Log(Status(s, tick));
    }

    void Publish(World world, Scheduler s) =>
        GestureSource.Publish(world, new Published(new Dictionary<int, Play>(s.Plays), [.. _catalog.Clips], _techniques, _vanilla,
            _catalog.Rules.MovingSpeed));

    /// <summary>The character in <paramref name="slot"/> as the tick just stepped left it; null when there is none, it is dead or not loaded.</summary>
    CharacterView? View(World world, int slot)
    {
        var table = world.Characters;
        if ((uint)slot >= (uint)table.HighWater) return null;
        var next = table.Next;
        ref readonly var h = ref next[slot];
        if (!h.Alive || h.Dormant || table.Cold(slot) is not { } cold) return null;
        var id = table.IdOf(slot);
        bool blocked = _combat is not null && _combat.ModMoveBlockOf(world, id) != ModMoveBlock.None;
        var a = cold.Animation;
        bool seated = a is { Count: >= 1 } && _seatPoses.Contains(a.Layers[0].Definition) && a.Layers[0].Weight > 0.5f;
        int row = cold.Running is { } r ? (int)r.Row : -1;
        return new CharacterView(slot, id.Generation, cold.IsPlayer, AiSystem.Holds(in h, cold), cold.InCombat, blocked, cold.IsImprisoned,
            !cold.Carrying.IsNone, cold.Race is { } race && _races.Contains(race.StringId), h.Velocity.Length(), h.Task, row, cold.NpcClass, seated,
            h.Position.X, h.Position.Z, cold.Faction, cold.SquadId,
            // indoors is asked only of soldiers (the drill's test), so the lookup stays off the townsfolk
            cold.NpcClass is Meitou.Data.Gameplay.FundamentalType.Military or Meitou.Data.Gameplay.FundamentalType.LawEnforcement && DestinationAccess.BuildingAt(world, h.Position) is not null);
    }

    void Players(World world)
    {
        _players.Clear();
        var table = world.Characters;
        var next = table.Next;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            ref readonly var h = ref next[slot];
            if (h.Alive && !h.Dormant && table.Cold(slot) is { IsPlayer: true }) _players.Add((h.Position.X, h.Position.Z));
        }
    }

    string Status(Scheduler s, long tick)
    {
        var st = s.Stats;
        var by = string.Join(", ", Contexts.Order.Select(c => $"{Contexts.Key(c)} {st.ByContext[(int)c]}/{st.EligibleLastBeat[(int)c]}"));
        long calls = Interlocked.Read(ref GestureSource.Calls);
        double ns = calls == 0 ? 0 : Interlocked.Read(ref GestureSource.Elapsed) * 1e9 / System.Diagnostics.Stopwatch.Frequency / calls;
        return $"gestures status at tick {tick}: playing {s.Plays.Count}, started {st.Started}, bows {st.Bows}, ended early {st.EndedEarly}, " +
               $"finished {st.Finished}, beats {st.Beats}; bow checks {st.BowChecks} (last: {st.BowKeepers} keepers, {st.BowShop} at the counter, " +
               $"{st.BowPlayers} of your people, nearest {st.BowNearest:0.0} m); started/eligible by context: {by}; source {calls} calls, " +
               $"{Interlocked.Read(ref GestureSource.Answers)} answered, {ns:0.0} ns per call; R6: hour {st.Hour}, drills {st.Drills} (last drill beat: {st.DrillCandidates} soldiers, {st.DrillSquads} squads), events posted {st.Posted} " +
               $"(open {s.Windows.Count}), event plays {string.Join(", ", Enum.GetValues<EventKind>().Select(k => $"{Contexts.EventKey(k)} {st.ByEvent[(int)k]}"))}, " +
               $"ordered {st.Ordered}, flavour picks {st.FlavourPicks}";
    }

    public void Hash(ref StateHasher hasher)
    {
        if (_scheduler is not { } s) return;
        hasher.Add(s.Plays.Count);
        foreach (var (slot, p) in s.Plays.OrderBy(kv => kv.Key))
        {
            hasher.Add(slot);
            hasher.Add(p.Generation);
            hasher.Add(p.Clip);
            hasher.Add(p.Start);
            hasher.Add(p.Ticks);
        }
        hasher.Add(s.Windows.Count);
        foreach (var w in s.Windows)
        {
            hasher.Add((int)w.Kind);
            hasher.Add(w.Faction);
            hasher.Add(w.Until);
            hasher.Add(w.Started);
        }
        hasher.Add(s.Drilled.Count);
    }
}
