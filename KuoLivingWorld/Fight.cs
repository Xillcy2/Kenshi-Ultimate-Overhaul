using System.Runtime.CompilerServices;
using HarmonyLib;

namespace KuoLivingWorld;

/// <summary>
/// The player's fight in the war (1.3.0, development/player-interception-handoff.md in the overhaul's notes). Soldiers of a nation at war that a player
/// character knocks down or kills count as that nation's losses (a kill 1 man, a knock-out 0.5: he comes back, as the losses heal), once a man a
/// political day, at most player_loss_cap men a nation a day, through the same losses every other event books (so the attrition cap and the healing
/// hold). Not counted: uniques (the succession and the leader merit have them), slaves, prisoners, the player's own people and the nation the player
/// serves. The blows are seen in the engine's combat step (<see cref="BlowHook"/>) and booked here in the political tick, sorted, so the order of the
/// combat step changes nothing. A march the player breaks on the road is the career's (merit_intercept); its men the player's blows booked are not
/// booked again when it ends. All state hashed and saved (wars block version 4).
/// (3.2.0, the owner's call) The same men are merit with the nation the player serves, when it is at war with theirs: 1 for every men_per_merit of
/// them, at most merit_soldiers_day a day from each nation (<see cref="CareerRules.SoldierMerit"/>). It is worked out from the day's booked men,
/// which are saved already, so it needs no state of its own: a man counts once a day, and a load in the middle of the day pays nothing twice.
/// </summary>
sealed partial class Warfare
{
    readonly SortedDictionary<string, double> handLoss = new(StringComparer.Ordinal);       // nation -> the part of its losses the player's blows made
    int blowDay = -1;                                                                       // the political day the sets below are for
    readonly SortedSet<ulong> downToday = [];                                               // men counted knocked down today
    readonly SortedSet<ulong> deadToday = [];                                               // men counted killed today
    readonly SortedDictionary<string, double> bookedToday = new(StringComparer.Ordinal);    // nation -> men booked today from the player's blows
    int blowsKilled, blowsDowned, breaks;
    double blowMen;

    internal int BlowsKilled => blowsKilled;
    internal int BlowsDowned => blowsDowned;
    internal double BlowMen => blowMen;
    internal int Breaks => breaks;
    internal double BookedToday(string nation) => bookedToday.GetValueOrDefault(nation);

    /// <summary>The part of a nation's losses the player's blows made (healing as the rest).</summary>
    internal double HandLossOf(string nation) => Math.Min(handLoss.GetValueOrDefault(nation), LossOf(nation));

    /// <summary>The political day's healing of the player's part of the losses (the same share as the rest; gone with them).</summary>
    void HealHand()
    {
        foreach (var n in handLoss.Keys.ToList())
        {
            double v = Math.Min(handLoss[n] * (1 - Math.Clamp(S.AttritionRecovery, 0, 1)), LossOf(n));
            if (v < 0.5) handLoss.Remove(n);
            else handLoss[n] = v;
        }
    }

    /// <summary>A march's own loss at its end, less what the player's blows already booked of it.</summary>
    static double OwnLoss(Assault a, double men) => Math.Max(0, men - a.HandMen);

    /// <summary>Whether a nation is at war now (a war with no truce, not waiting, and a chance above 0).</summary>
    bool AtWarAny(string nation)
    {
        foreach (var (i, w) in WarsOf(nation))
            if (!Resting(i) && w.Chance > 0) return true;
        return false;
    }

    /// <summary>Whether two nations are at war now (no truce, not waiting, and a chance above 0).</summary>
    bool AtWarWith(string nation, string other)
    {
        foreach (var (i, w) in WarsOf(nation))
            if (Other(w, nation) == other && !Resting(i) && w.Chance > 0) return true;
        return false;
    }

    /// <summary>Books the player's blows the combat step saw (the political tick, before the chronicle's hour). Sorted by the man's key, the
    /// knock-out before the kill, so any order of the same blows books the same.</summary>
    internal void PlayerBlows(IWar g, IReadOnlyList<PlayerBlow> blows)
    {
        if (blows.Count == 0) return;
        var o = options();
        if (!o.Wars || !o.PlayerBlows || !ByStrength(o) || facts.File.Wars.Count == 0) return;
        int day = chronicle.Day;
        if (day != blowDay)
        {
            blowDay = day;
            downToday.Clear();
            deadToday.Clear();
            bookedToday.Clear();
        }
        string served = Career?.Served ?? "";
        // (3.8.0) a squad of the game's Squad size holds that many times the men: one man cut down is that much less of the town's strength
        double unit = Positive(g.SquadSize);
        double kill = Math.Max(0, I.PlayerKillMen) / unit, down = Math.Min(Math.Max(0, I.PlayerKnockoutMen) / unit, kill), cap = Math.Max(0, I.PlayerLossCap);
        foreach (var b in blows.OrderBy(b => b.Key).ThenBy(b => b.Dead ? 1 : 0).ThenBy(b => b.Faction, StringComparer.Ordinal)
                     .ThenBy(b => b.MarchFaction, StringComparer.Ordinal).ThenBy(b => b.March))
        {
            if (facts.NationOf(b.Faction) is not { } n || n.Key == served || !AtWarAny(n.Key)) continue;
            double already = deadToday.Contains(b.Key) ? kill : downToday.Contains(b.Key) ? down : 0;
            double want = b.Dead ? kill : down;
            if (want <= already) continue;
            double before = bookedToday.GetValueOrDefault(n.Key);
            double add = Math.Min(want - already, cap - before);
            if (add <= 0) continue;
            bookedToday[n.Key] = before + add;
            if (b.Dead) { deadToday.Add(b.Key); blowsKilled++; }
            else { downToday.Add(b.Key); blowsDowned++; }
            blowMen += add;
            double grew = AddLoss(g, n.Key, add);
            if (grew > 0) handLoss[n.Key] = handLoss.GetValueOrDefault(n.Key) + grew;
            if (b.March >= 0 && assaults.FirstOrDefault(a => a.Id == b.March && a.Faction == b.MarchFaction) is { } march) march.HandMen += add;
            if (served.Length > 0 && AtWarWith(served, n.Key)) Career?.SoldiersBeaten(g, n, before, before + add);
            if (before < cap && before + add >= cap)
                chronicle.Tell(NewsKind.Skirmish, $"Your fighting has cost {Lower(n.Name)} {cap:0.#} {(cap == 1 ? "man" : "men")} of their strength today, as many as one day can.");
        }
    }

    /// <summary>The Wars page's line of the player's fight.</summary>
    void FightLines(List<string> list)
    {
        if (blowsKilled == 0 && blowsDowned == 0 && breaks == 0) return;
        list.Add($"Your fight: {breaks} {(breaks == 1 ? "march" : "marches")} broken on the road, {blowsKilled} soldiers of nations at war killed and " +
                 $"{blowsDowned} knocked down ({blowMen:0.#} men of their strength)");
    }

    // ---------------------------------------------------------------- hash, save (wars block version 4)

    void FightHash(ref StateHasher h)
    {
        foreach (var a in assaults) { h.Add(a.PlayerFought); h.Add(a.HandMen); }
        foreach (var (k, l) in looks) { h.Add(Rng.StableHash(k)); h.Add(l.Hand); h.Add(l.EnemyHand); }
        foreach (var (n, v) in handLoss) { h.Add(Rng.StableHash(n)); h.Add(v); }
        h.Add(blowDay);
        h.Add(downToday.Count);
        foreach (var k in downToday) h.Add(k);
        h.Add(deadToday.Count);
        foreach (var k in deadToday) h.Add(k);
        foreach (var (n, v) in bookedToday) { h.Add(Rng.StableHash(n)); h.Add(v); }
        h.Add(blowsKilled); h.Add(blowsDowned); h.Add(breaks); h.Add(blowMen);
    }

    void FightWrite(BinaryWriter w)
    {
        w.Write(assaults.Count);
        foreach (var a in assaults) { w.Write(a.PlayerFought); w.Write(a.HandMen); }
        w.Write(looks.Count);
        foreach (var (k, l) in looks) { w.Write(k); w.Write(l.Hand); w.Write(l.EnemyHand); }
        w.Write(handLoss.Count);
        foreach (var (n, v) in handLoss) { w.Write(n); w.Write(v); }
        w.Write(blowDay);
        w.Write(downToday.Count);
        foreach (var k in downToday) w.Write(k);
        w.Write(deadToday.Count);
        foreach (var k in deadToday) w.Write(k);
        w.Write(bookedToday.Count);
        foreach (var (n, v) in bookedToday) { w.Write(n); w.Write(v); }
        w.Write(blowsKilled); w.Write(blowsDowned); w.Write(breaks); w.Write(blowMen);
    }

    /// <summary>The version 4 block (the player's fight); older blocks start it empty.</summary>
    void FightRead(BinaryReader r, int v)
    {
        handLoss.Clear(); downToday.Clear(); deadToday.Clear(); bookedToday.Clear();
        blowDay = -1;
        blowsKilled = blowsDowned = breaks = 0;
        blowMen = 0;
        if (v < 4) return;
        int na = r.ReadInt32();
        for (int i = 0; i < na; i++)
        {
            bool fought = r.ReadBoolean();
            double hand = r.ReadDouble();
            if (i < assaults.Count) { assaults[i].PlayerFought = fought; assaults[i].HandMen = hand; }
        }
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            string k = r.ReadString();
            double hand = r.ReadDouble(), enemyHand = r.ReadDouble();
            if (looks.TryGetValue(k, out var l)) looks[k] = l with { Hand = hand, EnemyHand = enemyHand };
        }
        for (int n = r.ReadInt32(); n > 0; n--) handLoss[r.ReadString()] = r.ReadDouble();
        blowDay = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--) downToday.Add(r.ReadUInt64());
        for (int n = r.ReadInt32(); n > 0; n--) deadToday.Add(r.ReadUInt64());
        for (int n = r.ReadInt32(); n > 0; n--) bookedToday[r.ReadString()] = r.ReadDouble();
        blowsKilled = r.ReadInt32(); blowsDowned = r.ReadInt32(); breaks = r.ReadInt32(); blowMen = r.ReadDouble();
    }
}

/// <summary>
/// (1.3.0) The engine's report of every landed blow (<c>FactionDeeds.Blow</c>, called by the melee and the bolt hit in the combat step's serial phase):
/// a postfix keeps, per world, the blows of a player character that knocked down or killed someone who is no player character, no unique, no slave and
/// no prisoner. Nothing of the war is touched here: the political tick takes the queue (<see cref="Take"/>). A missing member turns the part off with a
/// log line; any error inside is swallowed (the combat step must never fail for it).
/// </summary>
static class BlowHook
{
    /// <summary>A blow as the combat step saw it: the victim's slot already turned into its key, its faction's and its campaign's indices. (3.10.0) Where
    /// the victim stood, and whether their squad roams the roads: 1 a patrol, 2 a caravan (see <see cref="Roaming"/>), 0 not.</summary>
    internal readonly record struct Raw(ulong Key, int Faction, bool Dead, int MarchFaction, int March, float X = 0, float Z = 0, byte Roam = 0);

    sealed class Queue
    {
        internal readonly Lock Gate = new();
        internal readonly List<Raw> Blows = [];
    }

    static readonly ConditionalWeakTable<World, Queue> Queues = new();

    /// <summary>The setting (and the wars) as the tick read them; the postfix returns at once when off.</summary>
    internal static volatile bool On;
    internal static bool Installed { get; private set; }

    internal static readonly System.Reflection.MethodInfo? Blow = AccessTools.Method(typeof(FactionDeeds), "Blow",
        [typeof(World), typeof(int), typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool)]);

    internal static string Install(Harmony harmony)
    {
        if (Blow is null) return "off (FactionDeeds.Blow not found)";
        harmony.Patch(Blow, postfix: new HarmonyMethod(typeof(BlowHook), nameof(BlowPostfix)));
        Installed = true;
        return "on";
    }

    static void BlowPostfix(World world, int striker, int victim, bool down, bool dead)
    {
        if (!On || (!down && !dead)) return;
        try
        {
            if (See(world, striker, victim, dead) is not { } raw) return;
            var q = Queues.GetValue(world, _ => new Queue());
            lock (q.Gate)
            {
                if (q.Blows.Count < 4096) q.Blows.Add(raw);
            }
        }
        catch
        {
            // never into the combat step
        }
    }

    /// <summary>The blow as the war counts it, or null when it does not count (not a player's blow, a player's own, a unique, a slave, a prisoner).</summary>
    internal static Raw? See(World world, int striker, int victim, bool dead)
    {
        var table = world.Characters;
        if (striker == victim || table.Cold(striker) is not { IsPlayer: true } || table.Cold(victim) is not { } v || v.IsPlayer) return null;
        if (v.IsImprisoned || v.SlaveState is 1 or 2 || v.Faction < 0) return null;
        if (world.Uniques.RecordOf(table.IdOf(victim)) is not null) return null;
        int marchFaction = -1, march = -1;
        byte roam = 0;
        if (v.SquadId >= 0 && world.Squads.Find(v.SquadId) is { PlatoonId: >= 0 } squad && world.Platoons.Find(squad.PlatoonId) is { } platoon)
        {
            if (platoon.Campaign is { } inst) (marchFaction, march) = (inst.Faction, inst.Id);
            else roam = Roaming(world, squad, platoon);
        }
        var at = table.Next[victim].Position;
        return new Raw(WorldGame.KeyOf(v), v.Faction, dead, marchFaction, march, at.X, at.Z, roam);
    }

    /// <summary>(3.10.0) Whether a squad roams the roads: a platoon of a town's people out on the map (not a town's own, not wild, not on a march):
    /// 2 a caravan (it trades, or leads pack beasts), else 1 a patrol; 0 otherwise.</summary>
    static byte Roaming(World world, Squad squad, Platoon platoon)
    {
        if (squad.TownOwn || platoon.Origin < 0 || platoon.Pinned || platoon.Wild) return 0;
        if (squad.Shop is not null) return 2;
        var table = world.Characters;
        foreach (var id in squad.Members)
            if (table.TryResolveNext(id, out int slot) && table.Cold(slot) is { } m && SquadRegistry.IsAnimal(m)) return 2;
        return 1;
    }

    /// <summary>The world's blows since the last take (the queue is emptied).</summary>
    internal static List<Raw> Take(World world)
    {
        if (!Queues.TryGetValue(world, out var q)) return [];
        lock (q.Gate)
        {
            if (q.Blows.Count == 0) return [];
            var list = new List<Raw>(q.Blows);
            q.Blows.Clear();
            return list;
        }
    }
}
