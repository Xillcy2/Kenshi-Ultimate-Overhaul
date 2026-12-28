using System.Collections;
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;

namespace KuoMyFaction;

/// <summary>The leader of the faction defending a besieged town, and their state.
/// <para><b>Who.</b> The town's holder is the faction of its current town version (what <see cref="Conquest"/> already reads). The leader comes from
/// KUO's own leader table (<c>FactsFile.Leaders</c>: one <c>LeaderFact</c> per unique leader, with its faction, rank "head" or "leader" and its seat
/// town), the same table KUO's Chronicle tracks leaders with. In order:</para>
/// <list type="number">
/// <item>a leader of the holding faction seated in this town (Bantam Knoll under the Holy Nation Outlaws: Marissa the Rebel);</item>
/// <item>the holding faction's head (KUO rank "head");</item>
/// <item>the holding faction's most important leader by the game's own <c>faction importance</c> of their character record (the Holy Nation has no
/// "head" in KUO's table: Holy Lord Phoenix, importance 100, over its farm leaders at 8);</item>
/// <item>otherwise a leader of another faction of the same KUO nation (its head, else its most important), for a garrison faction with no leader of its own;</item>
/// <item>otherwise none ("none known"), e.g. bandits KUO does not track.</item>
/// </list>
/// Nothing here assumes the owner is the leader's faction: step 3 crosses factions through KUO's nation table.
/// <para><b>State.</b> From the game itself, not from defender counts: Meitou's unique-character registry (<c>World.Uniques</c>: Alive, Dead,
/// Imprisoned, and whether the player holds them) and, when the leader is in the world, their live character (dead, caged, carried, unconscious,
/// down, and whether they are in the town).</para></summary>
internal static class Leaders {
    public readonly record struct Leader(string Id, string Name, string Faction, string Rank, string Seat, string Starts);

    static readonly Dictionary<(string, string), Leader?> cache = new();
    static object cachedFor;
    public static void Reset() { cache.Clear(); cachedFor = null; }

    static List<Leader> All() {
        var list = new List<Leader>();
        var file = Injector.LiveFacts == null ? null : Bridge.Get(Injector.LiveFacts, "File");
        if (file == null || Bridge.Get(file, "Leaders") is not IEnumerable facts) return list;
        foreach (var f in facts) list.Add(new Leader(S(f, "Id"), S(f, "Name"), S(f, "Faction"), S(f, "Rank"), S(f, "Seat"), S(f, "Starts")));
        return list;
    }
    static string S(object o, string p) { try { return Bridge.Get(o, p) as string ?? ""; } catch { return ""; } }

    /// <summary>The leader of <paramref name="holder"/> (a faction record id) for the town named <paramref name="townName"/>, or null.</summary>
    public static Leader? Of(string holder, string townName) {
        if (string.IsNullOrEmpty(holder)) return null;
        if (!ReferenceEquals(cachedFor, Injector.LiveFacts)) { cache.Clear(); cachedFor = Injector.LiveFacts; }
        if (cache.TryGetValue((holder, townName), out var hit)) return hit;
        var all = All();
        Leader? found = Pick(all, holder, townName, NationFactions(holder), ImportanceOf);
        cache[(holder, townName)] = found;
        return found;
    }

    /// <summary>The choice itself (pure). <paramref name="nationFactions"/> = the factions of the holder's KUO nation in KUO's order (empty when it
    /// has none); <paramref name="importance"/> = the game's own "faction importance" of a leader's character record (Phoenix 100, a farm leader 8).</summary>
    public static Leader? Pick(IReadOnlyList<Leader> all, string holder, string townName, IReadOnlyList<string> nationFactions, Func<string, float> importance = null) {
        importance ??= _ => 0f;
        Leader? Top(IEnumerable<Leader> ls) { Leader? best = null; float bi = float.MinValue; foreach (var l in ls) { var i = importance(l.Id); if (best == null || i > bi) { best = l; bi = i; } } return best; }
        var own = all.Where(l => l.Faction == holder).ToList();
        return Top(own.Where(l => string.Equals(l.Seat, townName, StringComparison.OrdinalIgnoreCase)))   // 1. seated in this town
            ?? Top(own.Where(l => l.Rank == "head"))                                                     // 2. the holder's head
            ?? Top(own)                                                                                    // 3. the holder's most important leader
            ?? nationFactions.Where(f => f != holder).Select(f => Top(all.Where(l => l.Faction == f && l.Rank == "head")) ?? Top(all.Where(l => l.Faction == f)))
                             .FirstOrDefault(x => x != null);                                              // 4. the nation's (main faction first)
    }
    static float Importance(string id) { try { return Injector.Ctx?.Data?.Find(id)?.GetFloat("faction importance", 0f) ?? 0f; } catch { return 0f; } }

    // the game data the importance is read from; tests set it
    internal static Func<string, float> ImportanceOf = Importance;
    static IReadOnlyList<string> NationFactions(string holder) {
        try {
            var nation = Bridge.Lookup(Bridge.Get(Injector.LiveFacts, "NationOfFaction"), holder);
            if (nation != null && Bridge.Get(nation, "Factions") is IEnumerable fs) return fs.Cast<object>().Select(x => x as string).Where(x => x != null).ToList();
        } catch { }
        return Array.Empty<string>();
    }

    /// <summary>The leader's state now. <paramref name="starts"/> is KUO's starting state for a leader the game has not met yet.</summary>
    public static string StatusOf(World world, string id, string starts, string town) {
        if (world == null) return "unknown";
        UniqueEntry e = null; try { e = world.Uniques?.Find(id); } catch { }
        if (e == null) return string.Equals(starts, "dead", StringComparison.OrdinalIgnoreCase) ? "Dead" : "Alive (not met yet)";
        if (e.State == UniqueState.Dead) return "Dead";
        if (e.State == UniqueState.Imprisoned) return e.Player ? "Imprisoned (your prisoner)" : "Imprisoned";
        // alive by the registry: look at the character itself if they are in the world
        var h = e.Handle; var t = world.Characters;
        if (h.IsNone || h.Slot < 0 || h.Slot >= t.HighWater) return "Alive (not nearby)";
        var cold = t.Cold(h.Slot); if (cold == null) return "Alive (not nearby)";
        try { if (world.Uniques.RecordOf(h) != id) return "Alive (not nearby)"; } catch { }   // the slot was reused by someone else
        var hot = t.Next[h.Slot]; var med = cold.Medical;
        bool inTown = InTown(hot.Position, town);
        return Describe(hot.Alive, med?.Dead ?? false, cold.IsImprisoned, !cold.CarriedBy.IsNone, med?.Unconscious ?? false, med?.Coma ?? false,
            med?.PlayingDead ?? false, med?.Incapacitated ?? false, inTown);
    }

    /// <summary>(KUO 3.7.0) Whether a status from <see cref="StatusOf"/> means the leader can no longer lead the defence: dead, imprisoned, caged
    /// or carried off (unconscious or down is not enough: they get up).</summary>
    public static bool Fallen(string status) => status == "Dead" || status.StartsWith("Imprisoned", StringComparison.Ordinal)
        || status == "Caged" || status.StartsWith("Carried off", StringComparison.Ordinal);

    /// <summary>The status words for a leader present in the world (pure).</summary>
    public static string Describe(bool alive, bool dead, bool caged, bool carried, bool unconscious, bool coma, bool playingDead, bool down, bool inTown) {
        if (!alive || dead) return "Dead";
        if (caged) return "Caged";
        string where = inTown ? "in the town" : "away from the town";
        if (carried) return "Carried off" + (unconscious || coma ? ", unconscious" : "");
        if (coma) return "Unconscious (coma), " + where;
        if (unconscious) return "Unconscious, " + where;
        if (playingDead) return "Playing dead, " + where;
        if (down) return "Down (cannot fight), " + where;
        return "Alive, " + where;
    }

    static bool InTown(Vector3 p, string town) {
        var pop = Injector.Ctx?.Population;
        foreach (int site in Conquest.SitesOf(pop, town)) {                // (1.6.0) any place of the town
            var s = pop.Sites[site]; float r = s.Town.Radius;
            if (Vector2.DistanceSquared(new Vector2(p.X, p.Z), new Vector2(s.Position.X, s.Position.Z)) <= r * r) return true;
        }
        return false;
    }
}
