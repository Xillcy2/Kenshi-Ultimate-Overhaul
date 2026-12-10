using Meitou.Simulation;

namespace KuoRaces.Gestures;

/// <summary>A gesture in play: on the character in Slot of this Generation, clip Clip from tick Start for Ticks ticks; the act-out and row it
/// started on (it ends when either changes); a bow or a rolled gesture.</summary>
public readonly record struct Play(int Generation, int Clip, Context Context, long Start, long Ticks, byte Task, int Row, bool Bow, bool Ordered = false)
{
    public long End => Start + Ticks;
}

/// <summary>What the scheduler did, for the status line and the checks.</summary>
public sealed class SchedulerStats
{
    public long Started, Bows, EndedEarly, Finished, Beats, BowChecks;
    /// <summary>The last bow check: shopkeepers looked at, of them in the shop context, player characters, the nearest one (metres).</summary>
    public int BowKeepers, BowShop, BowPlayers;
    public float BowNearest = float.NaN;
    public readonly long[] ByContext = new long[Enum.GetValues<Context>().Length];
    public readonly long[] EligibleLastBeat = new long[Enum.GetValues<Context>().Length];
    /// <summary>R6: drill sessions (squads), events posted, event plays by kind, ordered plays, recruits' bows, flavour picks.</summary>
    public long Drills, Posted, Ordered, Recruits, FlavourPicks;
    /// <summary>R6: at the last drill beat: soldiers who may drill, and squads with enough of them together.</summary>
    public int DrillCandidates, DrillSquads;
    /// <summary>The game hour of the last beat (for the status line).</summary>
    public int Hour;
    public readonly long[] ByEvent = new long[Enum.GetValues<EventKind>().Length];
}

/// <summary>R6: an event's window: its side's people within the radius play its clips until <see cref="Until"/>, each once, at most a share.</summary>
public sealed class EventWindow(EventKind kind, int faction, float x, float z, float radiusUnits, long until, long seq)
{
    public EventKind Kind { get; } = kind;
    public int Faction { get; } = faction;
    public float X { get; } = x;
    public float Z { get; } = z;
    public float RadiusUnits { get; } = radiusUnits;
    public long Until { get; } = until;
    public long Seq { get; } = seq;
    public readonly HashSet<int> Done = [];
    public int Started;
}

/// <summary>
/// The gestures of one world (plan kuo-races-R2-plan.md §2 "Schedule"), stepped once per tick in the system's serial step and pure: the
/// world comes in as <see cref="CharacterView"/>s, randomness as a roll function (the game: <c>Rng.Hash(seed, Rng.Key(id), purpose, n)</c>),
/// so the same views give the same plays on any run and thread count. Every beat each character that may gesture, is not playing and is not
/// cooling down rolls against its context's chance times the frequency; per context and place at most <c>max(1, floor(n * max_share))</c>
/// of its n people play at once (the lowest rolls win). A play lasts its clip's play length; then the character cools down. A play ends early
/// when the character may no longer gesture or changed act-out or row. A shopkeeper bows once to a player character who comes close.
/// </summary>
public sealed class Scheduler(GestureCatalog catalog, float tickSeconds)
{
    /// <summary>World units per metre: one unit is 100 mm (engine docs/character-renderer.md, from the terrain format).</summary>
    public const float UnitsPerMetre = 10;

    /// <summary>Counter offsets of the rolls: a roll per (character, beat, use).</summary>
    const ulong StartRoll = 0, ClipRoll = 1, DrillRoll = 2;
    /// <summary>R6: counters of the per-second rolls (fights, windows) start here, far from the beats' (beat x 4 + use).</summary>
    const ulong SecondRolls = 1UL << 48;

    readonly Dictionary<int, Play> _plays = new();
    readonly Dictionary<int, (int Generation, long Until)> _cooling = new();
    readonly Dictionary<int, (int Generation, long Until)> _bowed = new();
    readonly List<int> _shopSlots = [];
    // R6
    readonly Dictionary<int, long> _drilled = new();
    readonly List<EventWindow> _windows = [];
    readonly Dictionary<int, (int Generation, long Tick)> _fought = new();
    readonly Dictionary<int, (int Generation, bool Player)> _known = new();
    readonly Dictionary<int, (int Generation, long Until)> _recruits = new();
    IReadOnlyDictionary<int, int> _flavourOf = new Dictionary<int, int>();
    long _eventSeq;

    public IReadOnlyList<EventWindow> Windows => _windows;
    public IReadOnlyDictionary<int, long> Drilled => _drilled;

    /// <summary>R6: faction (a position in the world's faction list) to the index of its people's flavour (<see cref="GestureCatalog.Flavours"/>).</summary>
    public void SetFlavourFactions(IReadOnlyDictionary<int, int> map) => _flavourOf = map;

    /// <summary>Ticks in a game hour (World.SecondsPerGameHour game seconds).</summary>
    public double TicksPerGameHour => World.SecondsPerGameHour / tickSeconds;

    public IReadOnlyDictionary<int, Play> Plays => _plays;
    public SchedulerStats Stats { get; } = new();
    public GestureCatalog Catalog => catalog;

    public long BeatTicks => Math.Max(1, (long)MathF.Round(catalog.Rules.BeatSeconds / tickSeconds));
    public long CooldownTicks => (long)MathF.Round(catalog.Rules.CooldownSeconds / tickSeconds);
    public long BowCooldownTicks => (long)MathF.Round(catalog.Rules.BowCooldownSeconds / tickSeconds);
    /// <summary>How often a shopkeeper looks for a player character to bow to: once a second.</summary>
    public long BowCheckTicks => Math.Max(1, (long)MathF.Round(1f / tickSeconds));

    /// <summary>The shopkeepers the last beat found (their slots), for the bow checks between beats.</summary>
    public IReadOnlyList<int> ShopSlots => _shopSlots;

    /// <summary>Ends the plays that are over or may not go on; <paramref name="view"/> gives a playing slot's view (null: gone). True when the
    /// set of plays changed.</summary>
    public bool EndPlays(long tick, Func<int, CharacterView?> view)
    {
        List<int>? ended = null;
        foreach (var (slot, p) in _plays)
        {
            bool over = tick >= p.End;
            bool early = false;
            if (!over)
            {
                var v = view(slot);
                early = v is not { } cv || cv.Generation != p.Generation || !(p.Ordered
                    ? Contexts.StillOkOrdered(cv, p.Task, p.Row, catalog.Rules.MovingSpeed)
                    : Contexts.StillOk(cv, p.Task, p.Row, catalog.Rules.MovingSpeed));
            }
            if (!over && !early) continue;
            (ended ??= []).Add(slot);
            if (early) Stats.EndedEarly++;
            else Stats.Finished++;
            long until = (early ? tick : p.End) + CooldownTicks;
            if (!p.Bow && !p.Ordered) _cooling[slot] = (p.Generation, until);
        }
        if (ended is null) return false;
        foreach (int s in ended) _plays.Remove(s);
        return true;
    }

    /// <summary>Whether the tick is a beat.</summary>
    public bool IsBeat(long tick) => tick > 0 && tick % BeatTicks == 0;

    /// <summary>A beat: rolls new gestures among <paramref name="views"/> (every loaded character, in slot order). True when plays started.</summary>
    public bool Beat(long tick, int hour, IReadOnlyList<CharacterView> views, GestureSettings settings, float chanceScale,
        Func<int, int, ulong, ulong> roll)
    {
        Stats.Beats++;
        Stats.Hour = hour;
        long beat = tick / BeatTicks;
        Array.Clear(Stats.EligibleLastBeat);
        _shopSlots.Clear();
        float freq = catalog.FrequencyOf(settings.Frequency) * chanceScale;
        float place = Math.Max(1, catalog.Rules.PlaceMetres) * UnitsPerMetre;
        // per (context, place): everyone who may gesture there, playing or not, and the candidates (not playing, not cooling)
        bool any = false;
        HashSet<int>? drilling = Drill(tick, hour, beat, views, settings, freq, roll, ref any);
        var groups = new SortedDictionary<(int Context, int X, int Z), (int All, int Playing, List<(float Roll, CharacterView View)> Candidates)>();
        foreach (var v in views)
        {
            if (drilling is not null && drilling.Contains(v.Slot)) continue;
            if (Contexts.Classify(v, catalog.Rules.MovingSpeed) is not { } ctx) continue;
            if (ctx == Context.Shop) _shopSlots.Add(v.Slot);
            if (!catalog.Contexts.TryGetValue(ctx, out var cc) || !settings.Allows(cc.Setting)) continue;
            Stats.EligibleLastBeat[(int)ctx]++;
            var key = ((int)ctx, (int)MathF.Floor(v.X / place), (int)MathF.Floor(v.Z / place));
            if (!groups.TryGetValue(key, out var g)) g = (0, 0, []);
            g.All++;
            if (_plays.TryGetValue(v.Slot, out var p) && p.Generation == v.Generation) g.Playing++;
            else if (!Cooling(v, tick))
            {
                float r = Roll01(roll(v.Slot, v.Generation, (ulong)beat * 4 + StartRoll));
                if (r < cc.Chance * freq) g.Candidates.Add((r, v));
            }
            groups[key] = g;
        }

        foreach (var ((ctxIndex, _, _), g) in groups)
        {
            int cap = g.All < 5 ? 1 : (int)MathF.Floor(g.All * catalog.Rules.MaxShare);
            int free = Math.Max(0, cap - g.Playing);
            if (free == 0 || g.Candidates.Count == 0) continue;
            var cc = catalog.Contexts[(Context)ctxIndex];
            foreach (var (_, v) in g.Candidates.OrderBy(c => c.Roll).ThenBy(c => c.View.Slot).Take(free))
            {
                var extra = settings.Flavour && _flavourOf.TryGetValue(v.Faction, out int fi) && fi < catalog.Flavours.Count
                    && catalog.Flavours[fi].Contexts.Contains(cc.Context) ? catalog.Flavours[fi].Clips : null;
                var clip = Pick(cc.Clips, extra, hour, settings, Roll01(roll(v.Slot, v.Generation, (ulong)beat * 4 + ClipRoll)));
                if (extra is not null && clip is not null && extra.Any(w => w.Clip == clip)) Stats.FlavourPicks++;
                if (clip is null) continue;
                Start(v, cc.Context, clip, tick, bow: false);
                any = true;
            }
        }
        return any;
    }

    /// <summary>R6: the drill of a beat: in the hours, each squad with at least the design's members standing idle together in one place (not
    /// playing) rolls once; if it passes they all start one clip on this tick. The slots started, or null.</summary>
    HashSet<int>? Drill(long tick, int hour, long beat, IReadOnlyList<CharacterView> views, GestureSettings settings, float freq,
        Func<int, int, ulong, ulong> roll, ref bool any)
    {
        if (catalog.Drill is not { } dr || !settings.Drill || freq <= 0 || !Contexts.InHours(hour, dr.Hours)) return null;
        float place = Math.Max(1, catalog.Rules.PlaceMetres) * UnitsPerMetre;
        var squads = new SortedDictionary<(int Squad, int X, int Z), List<CharacterView>>();
        foreach (var v in views)
        {
            if (!Contexts.MayDrill(v, Contexts.Classify(v, catalog.Rules.MovingSpeed))) continue;
            if (_plays.TryGetValue(v.Slot, out var p) && p.Generation == v.Generation) continue;
            var key = (v.Squad, (int)MathF.Floor(v.X / place), (int)MathF.Floor(v.Z / place));
            if (!squads.TryGetValue(key, out var list)) squads[key] = list = [];
            list.Add(v);
        }
        HashSet<int>? started = null;
        Stats.DrillCandidates = squads.Values.Sum(l => l.Count);
        Stats.DrillSquads = squads.Values.Count(l => l.Count >= dr.MinSquad);
        foreach (var ((squad, _, _), members) in squads)
        {
            if (members.Count < dr.MinSquad) continue;
            if (_drilled.TryGetValue(squad, out long until) && tick < until) continue;
            var lead = members[0];
            if (Roll01(roll(lead.Slot, lead.Generation, (ulong)beat * 4 + DrillRoll)) >= dr.Chance * freq) continue;
            var clip = Pick(dr.Clips, null, hour, settings, Roll01(roll(lead.Slot, lead.Generation, (ulong)beat * 4 + ClipRoll)));
            if (clip is null) continue;
            long ticks = Math.Max(1, (long)MathF.Round(GestureCatalog.PlaySeconds(clip.Seconds, dr.PlaySeconds) / tickSeconds));
            foreach (var m in members)
            {
                Start(m, Context.Drill, clip, tick, bow: false, ticks);
                (started ??= []).Add(m.Slot);
            }
            _drilled[squad] = tick + (long)Math.Round(dr.CooldownHours * TicksPerGameHour);
            Stats.Drills++;
            any = true;
        }
        return started;
    }

    /// <summary>R6: an event happened (KUO's war, through <see cref="GestureEvents"/>): opens its window for the faction's people around the
    /// point. <paramref name="radiusMetres"/> is used when the design's radius is 0. False when the design has no such event.</summary>
    public bool Post(EventKind kind, int faction, float x, float z, float radiusMetres, long tick)
    {
        if (!catalog.Events.TryGetValue(kind, out var ev) || faction < 0) return false;
        float r = (ev.RadiusMetres > 0 ? ev.RadiusMetres : radiusMetres) * UnitsPerMetre;
        if (!(r > 0) || !float.IsFinite(x) || !float.IsFinite(z)) return false;
        _windows.Add(new EventWindow(kind, faction, x, z, r, tick + (long)MathF.Round(ev.WindowSeconds / tickSeconds), ++_eventSeq));
        Stats.Posted++;
        return true;
    }

    /// <summary>R6, once a second over every loaded character (<paramref name="views"/>, slot order; <paramref name="down"/> the characters down
    /// or dead): watches who fights and who becomes the player's, then lets the winners of a fight cheer, a recruit bow, and the people of open
    /// event windows play. True when plays started.</summary>
    public bool Second(long tick, IReadOnlyList<CharacterView> views, IReadOnlyList<(float X, float Z, int Faction)> down, GestureSettings settings,
        Func<int, int, ulong, ulong> roll)
    {
        bool any = false;
        float moving = catalog.Rules.MovingSpeed;
        catalog.Events.TryGetValue(EventKind.Recruit, out var recruit);
        foreach (var v in views)
        {
            if (_known.TryGetValue(v.Slot, out var k) && k.Generation == v.Generation && !k.Player && v.Player && recruit is not null)
                _recruits[v.Slot] = (v.Generation, tick + (long)MathF.Round(recruit.WindowSeconds / tickSeconds));
            _known[v.Slot] = (v.Generation, v.Player);
            if (v.InCombat && !v.Player) _fought[v.Slot] = (v.Generation, tick);
        }
        _windows.RemoveAll(w => tick > w.Until);
        if (!settings.Events || catalog.FrequencyOf(settings.Frequency) <= 0) return false;
        ulong second = SecondRolls + (ulong)tick * 4;

        if (catalog.Events.TryGetValue(EventKind.FightWon, out var fw))
        {
            long window = (long)MathF.Round(fw.WindowSeconds / tickSeconds);
            float r2 = fw.RadiusMetres * UnitsPerMetre * fw.RadiusMetres * UnitsPerMetre;
            foreach (var v in views)
            {
                if (!_fought.TryGetValue(v.Slot, out var f) || f.Generation != v.Generation || v.InCombat) continue;
                if (tick - f.Tick > window) { _fought.Remove(v.Slot); continue; }
                if (!Contexts.MayGesture(v, moving) || _plays.ContainsKey(v.Slot)) continue;      // still busy: wait within the window
                _fought.Remove(v.Slot);
                bool beat = false;
                foreach (var d in down)
                    if (d.Faction != v.Faction && (d.X - v.X) * (d.X - v.X) + (d.Z - v.Z) * (d.Z - v.Z) <= r2) { beat = true; break; }
                if (!beat || Roll01(roll(v.Slot, v.Generation, second)) >= fw.Share) continue;
                if (Pick(fw.Clips, null, -1, settings, Roll01(roll(v.Slot, v.Generation, second + 1))) is not { } clip) continue;
                Start(v, Context.Event, clip, tick, bow: false);
                Stats.ByEvent[(int)EventKind.FightWon]++;
                any = true;
            }
        }

        if (recruit is not null && _recruits.Count > 0)
            foreach (var v in views)
            {
                if (!_recruits.TryGetValue(v.Slot, out var rc) || rc.Generation != v.Generation) continue;
                if (tick > rc.Until) { _recruits.Remove(v.Slot); continue; }
                if (!Contexts.MayOrder(v, moving) || _plays.ContainsKey(v.Slot)) continue;
                _recruits.Remove(v.Slot);
                if (Pick(recruit.Clips, null, -1, settings, Roll01(roll(v.Slot, v.Generation, second + 2))) is not { } clip) continue;
                Start(v, Context.Event, clip, tick, bow: false, ordered: true);
                Stats.Recruits++;
                Stats.ByEvent[(int)EventKind.Recruit]++;
                any = true;
            }

        foreach (var w in _windows)
        {
            if (!catalog.Events.TryGetValue(w.Kind, out var ev)) continue;
            float r2 = w.RadiusUnits * w.RadiusUnits;
            var cands = new List<(float Roll, CharacterView View)>();
            int eligible = 0;
            foreach (var v in views)
            {
                if (v.Faction != w.Faction || w.Done.Contains(v.Slot) || !Contexts.MayGesture(v, moving)) continue;
                if ((v.X - w.X) * (v.X - w.X) + (v.Z - w.Z) * (v.Z - w.Z) > r2) continue;
                eligible++;
                if (_plays.ContainsKey(v.Slot)) continue;
                cands.Add((Roll01(roll(v.Slot, v.Generation, SecondRolls + ((ulong)w.Seq << 8))), v));
            }
            int cap = Math.Max(1, (int)MathF.Ceiling(ev.Share * (eligible + w.Started)));
            foreach (var (_, v) in cands.OrderBy(c => c.Roll).ThenBy(c => c.View.Slot).Take(Math.Max(0, cap - w.Started)))
            {
                if (Pick(ev.Clips, null, -1, settings, Roll01(roll(v.Slot, v.Generation, SecondRolls + ((ulong)w.Seq << 8) + 1))) is not { } clip) continue;
                Start(v, Context.Event, clip, tick, bow: false);
                w.Done.Add(v.Slot);
                w.Started++;
                Stats.ByEvent[(int)w.Kind]++;
                any = true;
            }
        }
        return any;
    }

    /// <summary>R6: the player told <paramref name="views"/> (his characters, freshly seen) to play a verb: each who may starts it now (a play
    /// they had ends). True when one started.</summary>
    public bool Order(long tick, string verb, IReadOnlyList<CharacterView> views, GestureSettings settings)
    {
        if (!settings.YourPeople || catalog.Verbs.FirstOrDefault(v => v.Key == verb) is not { } vb) return false;
        bool any = false;
        foreach (var v in views)
        {
            if (!Contexts.MayOrder(v, catalog.Rules.MovingSpeed)) continue;
            Start(v, Context.Ordered, vb.Clip, tick, bow: false, ordered: true);
            Stats.Ordered++;
            any = true;
        }
        return any;
    }

    /// <summary>Bows: each shopkeeper (<paramref name="views"/>: the last beat's shop slots, freshly seen) not playing and not bowed lately
    /// bows to a player character within the design's distance. True when a bow started.</summary>
    public bool Bows(long tick, IReadOnlyList<CharacterView> views, IReadOnlyList<(float X, float Z)> players, GestureSettings settings)
    {
        if (!settings.Bow || players.Count == 0 || catalog.FrequencyOf(settings.Frequency) <= 0) return false;
        if (!catalog.Contexts.TryGetValue(Context.Shop, out var shop) || shop.Bow is not { } bow) return false;
        float r = catalog.Rules.BowMetres * UnitsPerMetre, r2 = r * r;
        bool any = false;
        Stats.BowChecks++;
        Stats.BowKeepers = views.Count;
        Stats.BowPlayers = players.Count;
        Stats.BowShop = 0;
        Stats.BowNearest = float.NaN;
        foreach (var v in views)
        {
            if (Contexts.Classify(v, catalog.Rules.MovingSpeed) == Context.Shop) Stats.BowShop++;
            foreach (var pl in players)
            {
                float d = MathF.Sqrt((pl.X - v.X) * (pl.X - v.X) + (pl.Z - v.Z) * (pl.Z - v.Z)) / UnitsPerMetre;
                if (float.IsNaN(Stats.BowNearest) || d < Stats.BowNearest) Stats.BowNearest = d;
            }
            if (_plays.ContainsKey(v.Slot)) continue;
            if (_bowed.TryGetValue(v.Slot, out var b) && b.Generation == v.Generation && tick < b.Until) continue;
            if (Contexts.Classify(v, catalog.Rules.MovingSpeed) != Context.Shop) continue;
            if (!players.Any(p => (p.X - v.X) * (p.X - v.X) + (p.Z - v.Z) * (p.Z - v.Z) <= r2)) continue;
            Start(v, Context.Shop, bow, tick, bow: true);
            _bowed[v.Slot] = (v.Generation, tick + BowCooldownTicks);
            any = true;
        }
        return any;
    }

    /// <summary>Forgets everything (the settings turned gestures off).</summary>
    public bool Clear()
    {
        bool had = _plays.Count > 0;
        _plays.Clear();
        _windows.Clear();
        _fought.Clear();
        _recruits.Clear();
        return had;
    }

    bool Cooling(in CharacterView v, long tick) =>
        _cooling.TryGetValue(v.Slot, out var c) && c.Generation == v.Generation && tick < c.Until;

    void Start(in CharacterView v, Context ctx, CatalogClip clip, long tick, bool bow, long ticks = 0, bool ordered = false)
    {
        if (ticks <= 0) ticks = Math.Max(1, (long)MathF.Round(clip.PlaySeconds / tickSeconds));
        _plays[v.Slot] = new Play(v.Generation, clip.Index, ctx, tick, ticks, v.Task, v.Row, bow, ordered);
        if (bow) Stats.Bows++;
        else Stats.Started++;
        Stats.ByContext[(int)ctx]++;
    }

    /// <summary>A weighted pick among the clips (and a people's <paramref name="extra"/> ones) allowed at this hour (-1: any) and by the
    /// settings; null when none is.</summary>
    static CatalogClip? Pick(IReadOnlyList<WeightedClip> clips, IReadOnlyList<WeightedClip>? extra, int hour, GestureSettings settings, float r)
    {
        bool Ok(WeightedClip w) => (hour < 0 || Contexts.InHours(hour, w.Hours)) && settings.Allows(w.Setting);
        float total = 0;
        foreach (var w in clips) if (Ok(w)) total += w.Weight;
        foreach (var w in extra ?? []) if (Ok(w)) total += w.Weight;
        if (total <= 0) return null;
        float at = r * total;
        CatalogClip? last = null;
        foreach (var w in clips.Concat(extra ?? []))
        {
            if (!Ok(w)) continue;
            last = w.Clip;
            at -= w.Weight;
            if (at < 0) return w.Clip;
        }
        return last;
    }

    /// <summary>A float in [0, 1) from a roll (24 bits), as Rng.Float.</summary>
    static float Roll01(ulong roll) => (roll >> 40) * (1f / (1 << 24));
}
