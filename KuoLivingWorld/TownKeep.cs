using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;

namespace KuoLivingWorld;

/// <summary>
/// (3.15.0, player reports of 2026-12-23) Which version a town of the overhaul takes when its <c>override town</c> list is read.
/// <list type="number">
/// <item><b>A town taken stays taken</b> ("i killed the meat lord on the spot and captured it, yet it turned into cannibals remnant's town"). Another
/// mod may add versions of its own to our towns (Reactive World adds "Remnant" versions to 72 of them). They know nothing of the overhaul's
/// conquests, and the engine takes the version with the most conditions, the first of equals, so they win over a town the player or a nation has
/// taken. While a conquest of the town holds, only the overhaul's own versions count; a save whose taken town already turned gets it back.</item>
/// <item><b>Cannibal tribes and each other's towns</b> ("you have to behead each faction"). In the tables a tribe that lost its lord loses its towns to
/// the next tribe whose lord lives. By the player's choice the other tribes' lords count as gone for such a town, so it goes straight to
/// whoever the tables name once no tribe is left.</item>
/// <item><b>Friends wait</b> (3.25.0, "Stumble Inn switched hands from the HNO to Flotsam Ninja's while I was sieging Stack with the HNO"). In the tables
/// a town whose leaders are gone passes to a friend of its people. While its nation still holds another town, a friend of its cause does not
/// move in: the town stays as it is until someone storms it, or its nation has no other town left.</item>
/// </list>
/// Asked at the engine's one choice (<c>TownOverrides.Choose</c>) and by the chronicle's own copy of it (<see cref="WorldGame.SiteNext"/>), so both agree.
/// </summary>
static class TownKeep
{
    /// <summary>The cannibal tribes of the north and the lord each stands with (the leaders the tables read).</summary>
    internal static readonly Dictionary<string, string> Lords = new(StringComparer.Ordinal)
    {
        ["5000114-Bandit Variety.mod"] = "50519-rebirth.mod",             // Charred Skull Tribe: The Grand Wizard
        ["518-gamedata.base"] = "62184-rebirth.mod",                      // Painted Tribe: Mighty Canhead
        ["5000113-Bandit Variety.mod"] = "64911-rebirth.mod",             // Blood Butcher Tribe: Meat Lord
        ["5000115-Bandit Variety.mod"] = "5000419-Bandit Variety.mod",    // Gnawed Bone Tribe: Marrow Lord
    };

    internal static GameDatabase? Db;
    static readonly Dictionary<string, string?> foreign = new(StringComparer.Ordinal);
    static readonly Lock gate = new();

    internal static string Install(Harmony harmony, GameDatabase db)
    {
        Db = db;
        lock (gate) foreign.Clear();
        var choose = AccessTools.Method(typeof(World).Assembly.GetType("Meitou.Simulation.Population.TownOverrides"), "Choose", [typeof(TownSite), typeof(IWorldStates)]);
        if (choose is null || choose.ReturnType != typeof(TownData)) return "off (not in this Meitou: TownOverrides.Choose)";
        harmony.Patch(choose, postfix: new HarmonyMethod(typeof(TownKeep), nameof(Choose)));
        return "on";
    }

    static void Choose(TownSite site, IWorldStates states, ref TownData? __result)
    {
        try
        {
            if (KuoLivingWorldMod.Facts is not { } facts || Db is not { } db) return;
            string? engine = __result?.Id;
            string? want = Decide(facts, db, site.Record.Id, site.Replacement?.Id, engine, states, PoliticsSystem.Current?.Game.Engine?.Uniques, Options.Snapshot,
                PoliticsSystem.Current is { } ps ? n => ps.Game.HoldsNow(facts, n, site.Record.Id) : null);
            if (want == engine) return;
            __result = want is null ? null : db.Find(want) is { Type: FcsRecordType.Town } r ? TownData.From(r) : __result;
        }
        catch (Exception e)
        {
            KuoLivingWorldMod.Context?.LogError($"town versions: {site.Town.Name}: {e.GetType().Name} {e.Message} (the game's own choice used)");
        }
    }

    /// <summary>The version the town takes, null for none other than the one in place. <paramref name="engine"/>: the engine's own answer, given back
    /// unless one of the two rules speaks.</summary>
    internal static string? Decide(Facts facts, GameDatabase db, string placed, string? inPlace, string? engine, IWorldStates states, UniqueCharacters? uniques, Options o,
        Func<string, bool>? holdsAnother = null)
    {
        if (!facts.TownsByRecord.TryGetValue(placed, out var town) || !facts.Holdings.TryGetValue(placed, out var ours)) return engine;
        bool foreignNow = inPlace is not null && !ours.ContainsKey(inPlace), foreignNext = engine is not null && !ours.ContainsKey(engine);
        bool Holds(string id) => Weight(db, id, w => IWorldStates.Passes(states, db, w.Id, w.V0)) > 0;
        bool Taken() => facts.ConquestsOfTown.TryGetValue(placed, out var all) && all.Any(c => Holds(c.Record));

        // (3.16.0) our own "restored" version of a town can ask for more than the conqueror's one: a ruin settled (or a town taken) went back to its first
        // people as soon as a leader of theirs was free again, though its conquest held
        bool goesBack = town.Restored is { Length: > 0 } home && (engine == home || inPlace == home);

        if (o.TakenStays && (foreignNow || foreignNext || goesBack) && Taken())
            return Best(db, placed, ours, w => IWorldStates.Passes(states, db, w.Id, w.V0)) is { } keep && keep != inPlace ? keep : null;

        if (!o.TribesInherit && !foreignNow && !foreignNext && uniques is not null && town.Faction is { } tribe && Lords.TryGetValue(tribe, out var own)
            && !Lives(uniques, own) && !Taken())
        {
            var gone = Lords.Values.Where(l => l != own).ToHashSet(StringComparer.Ordinal);
            if (Best(db, placed, ours, w => Passes(db, states, uniques, gone, w)) is { } next) return next != inPlace ? next : null;
            // two villages have a second lord of their own (Flesh Wizard, Sinew Lord): while he lives his people stay, and no other tribe moves in
            if (engine is not null && ours[engine].Faction is { } taker && taker != tribe && Lords.ContainsKey(taker)) return null;
        }

        if (o.FriendsWait && engine is not null && !foreignNow && !foreignNext && holdsAnother is not null
            && facts.NationOf(facts.HoldingOf(town, inPlace ?? placed).Faction)?.Key is { } now && facts.NationOf(ours[engine].Faction)?.Key is { } next2 && now != next2
            && ours[engine].Condition != "ruined" && facts.HoldingOf(town, inPlace ?? placed).Condition != "ruined"
            && facts.File.CommonCauses.Any(c => c.Nations.Contains(now) && c.Nations.Contains(next2)) && !Taken() && holdsAnother(now)) return null;
        return engine;
    }

    static bool Lives(UniqueCharacters uniques, string id) => uniques.Find(id) is not { State: not UniqueState.Alive };

    /// <summary>The engine's rule over the overhaul's own versions of the town, in the order the placed town lists them: every condition holds, the
    /// most conditions, the first of equals.</summary>
    static string? Best(GameDatabase db, string placed, IReadOnlyDictionary<string, Holding> ours, Func<RecordLink, bool> passes)
    {
        string? best = null;
        int weight = 0;
        foreach (var link in db.Find(placed)?.GetReferences("override town") ?? [])
        {
            if (!ours.ContainsKey(link.TargetStringId) || Weight(db, link.TargetStringId, passes) is var w && w <= weight) continue;
            (best, weight) = (link.TargetStringId, w);
        }
        return best;
    }

    /// <summary>How many world states a version has when all of them pass, else 0.</summary>
    static int Weight(GameDatabase db, string version, Func<RecordLink, bool> passes)
    {
        if (db.Find(version) is not { Type: FcsRecordType.Town } r) return 0;
        var gates = TownData.From(r).WorldState.Where(w => db.Find(w.Id) is { Type: FcsRecordType.WorldEventState }).DistinctBy(w => w.Id).ToList();
        return gates.All(passes) ? gates.Count : 0;
    }

    /// <summary>One condition with the lords in <paramref name="gone"/> counted dead; a condition that names none of them is the game's own answer.</summary>
    static bool Passes(GameDatabase db, IWorldStates states, UniqueCharacters uniques, HashSet<string> gone, RecordLink w)
    {
        if (db.Find(w.Id) is not { Type: FcsRecordType.WorldEventState } r) return true;
        var s = WorldEventStateData.From(db, r);
        bool names = s.NpcIs.Any(n => gone.Contains(n.Character)) || s.NpcIsNot.Any(n => gone.Contains(n.Character));
        if (!names) return IWorldStates.Passes(states, db, w.Id, w.V0);
        // the engine's own reading (WorldStates.IsTrue), a lord counted gone being the player's doing
        (int State, bool Player) Of(string id) => gone.Contains(id) ? (0, true) : uniques.Find(id) is { } e ? ((int)e.State, e.Player) : (1, false);
        bool holds = s.NpcIs.All(n => Of(n.Character) is var c && c.State == n.State && (!s.PlayerInvolvement || n.State == 1 || c.Player))
                     && s.NpcIsNot.All(n => Of(n.Character) is var c && c.State != n.State && (!s.PlayerInvolvement || n.State != 1 || c.Player));
        if (holds && (s.PlayerAlly.Count + s.PlayerEnemy.Count + s.Variables.Count > 0 || s.VariablesNeverHold)) return IWorldStates.Passes(states, db, w.Id, w.V0);
        return holds == (w.V0 == 1);
    }

    /// <summary>Who really holds a version another mod gave one of our towns: its record's own faction (null: it names none, or no such town).</summary>
    internal static string? HolderOf(string version)
    {
        if (Db is not { } db) return null;
        lock (gate)
        {
            if (foreign.TryGetValue(version, out var known)) return known;
            return foreign[version] = db.Find(version) is { Type: FcsRecordType.Town } r && r.GetReferences("faction") is [var first, ..] ? first.TargetStringId : null;
        }
    }

    /// <summary>A faction's name in the game's data, for one the overhaul's own list lacks.</summary>
    internal static string? NameOf(string faction) => Db?.Find(faction) is { Type: FcsRecordType.Faction } r ? r.Name : null;
}
