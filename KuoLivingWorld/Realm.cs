namespace KuoLivingWorld;

/// <summary>
/// (3.8.0, the balance pass) What the My Faction part of KuoCode asks of the overhaul for the player's own power (nation <see cref="Career.PlayerPower"/>):
/// its prices in the player's economy, the career's view of it, peace by the war's own rules, the nations that notice a rising power, and breaking
/// away with a nation's fiefs. My Faction reaches these by reflection (its Bridge), on the simulation's thread only, after this mod's system has
/// handed its world the tick's world. Every member answers safely (a default) while no world is being played.
/// </summary>
static class RealmApi
{
    static PoliticsSystem? Ps => PoliticsSystem.Current;
    static Options O => Options.Snapshot;

    internal static bool Ready => Ps is not null;

    internal static RealmRules Rules => Ps?.FactsNow.File.Realm ?? KuoLivingWorldMod.Facts?.File.Realm ?? new RealmRules();

    // ---------------------------------------------------------------- settings and prices

    internal static bool WarsOn => O.Wars;
    internal static bool CareerOn => O.CareerOn;
    internal static bool ByStrength => O.ByStrength && (Ps?.FactsNow.File.Skirmish.ByStrength ?? true);
    internal static bool RisingPowerOn => O.RisingPower;
    internal static double WarIntensity => O.WarIntensity;

    internal static double EconomyFactor => Ps is { } p ? Economy.FactorOf(p.FactsNow, O) : 1;

    internal static long Charter() => Ps is { } p ? Economy.Price(p.FactsNow, O, Rules.Charter) : Rules.Charter;

    internal static long Reparations(int towns) => Ps is { } p ? Economy.Price(p.FactsNow, O, Rules.ReparationPerTown * (double)Math.Max(0, towns)) : Rules.ReparationPerTown * Math.Max(0, towns);

    // ---------------------------------------------------------------- the career

    internal static string Served => Ps?.Career.Served ?? "";
    internal static int Rank(string nation) => Ps?.Career.RankIn(nation) ?? 0;
    internal static string RankName(string nation) => Ps?.Career.RankName(nation) ?? "";
    internal static string RankNameAt(int rank) => Ps?.FactsNow.File.Career.RankList() is { Count: > 0 } r ? r[Math.Clamp(rank, 0, r.Count - 1)].Name : "";
    internal static int RealmTowns => Ps?.Career.RealmTowns ?? 0;
    internal static IReadOnlyList<string> RealmHeld => Ps?.Career.RealmHeld ?? [];
    internal static int FiefCount(string nation) => Ps?.Career.Fiefs.Count(f => f.Nation == nation) ?? 0;
    internal static int Day => Ps?.Chronicle.Day ?? 0;

    internal static long Money => Ps?.Game.PlayerMoney ?? 0;
    internal static void Pay(long cats) => Ps?.Game.Pay(cats);

    internal static string NationName(string nation) => Ps?.FactsNow.NationsByKey.TryGetValue(nation, out var n) == true ? n.Name : nation;
    internal static string LeadFaction(string nation) => Ps?.FactsNow.NationsByKey.TryGetValue(nation, out var n) == true ? n.LeadFaction : "";
    internal static string NationOfFaction(string faction) => Ps?.FactsNow.NationOf(faction)?.Key ?? "";

    /// <summary>Breaking away costs the player the regard of the nation left (realm break_away_relation with its leading faction).</summary>
    internal static void Betray(string nation)
    {
        if (Ps is not { } p || LeadFaction(nation) is not { Length: > 0 } lead) return;
        p.Game.AddPlayerRelation(lead, Rules.BreakAwayRelation);
    }

    /// <summary>A town's squads (counted in the player's game at load).</summary>
    internal static int Defence(string town) => Ps?.FactsNow.File.Defence.GetValueOrDefault(town, 2) ?? 2;

    /// <summary>The overhaul's deterministic roll (the world seed and the key).</summary>
    internal static double Roll(ulong key) => Ps?.Game.Roll(key) ?? 1;

    internal static double Strength(string nation) => Ps is { } p ? p.War.Strength(p.Game, nation, O) : 0;

    /// <summary>(3.17.0) A nation's strength in words, with what it is made of (the garrisons of its towns, the recruits paid for, its losses).</summary>
    internal static string StrengthLine(string nation) => Ps is { } p ? p.War.StrengthLine(p.Game, nation, O) : "";

    // ---------------------------------------------------------------- the power's wars

    /// <summary>Whether the nation makes peace with the player's power (it holds <paramref name="townsTaken"/> of theirs), and why.</summary>
    internal static (bool Accept, string Why) PeaceAnswer(string nation, int townsTaken) =>
        Ps is { } p ? p.War.PeaceAnswer(p.Game, nation, townsTaken) : (false, "the world is not ready");

    /// <summary>The nations at peace with the player's power near one of its towns, with its strength as a share of theirs.</summary>
    internal static (string Nation, double Share)[] RisingNeighbours() =>
        Ps is { } p ? [.. p.War.RisingNeighbours(p.Game, p.Career.RealmHeld)] : [];

    /// <summary>Gives a town of the player's power to <paramref name="nation"/> (its own table when that nation has no row for it).</summary>
    internal static void GiveTown(string town, string nation)
    {
        if (Ps is not { } p) return;
        p.War.SetTownConqueror(p.Game, town, nation);
    }

    /// <summary>(3.18.0) The towns of the player's power whose own nation has no town left and still has a leader, by town id.</summary>
    internal static (string Town, string Name, string Nation)[] Givable() => Ps is { } p && O.Wars ? [.. p.War.Givable(p.Game)] : [];

    /// <summary>(3.18.0) Gives such a town back to its own nation, which no one storms for a while (<see cref="Warfare.ShieldDays"/>). Empty when done,
    /// else why not.</summary>
    internal static string GiveHome(string town, string giver) => Ps is { } p ? p.War.GiveHome(p.Game, town, giver) : "the world is not ready";

    /// <summary>Breaking away: the fiefs the player governs for the nation served become the towns of the player's power (their markers move now; each
    /// town turns when its area next loads). The service itself is ended by the caller (Career.Serve with the power). Returns the towns.</summary>
    internal static IReadOnlyList<string> BreakAway()
    {
        if (Ps is not { } p || p.Career.Served.Length == 0 || p.Career.Served == Career.PlayerPower) return [];
        var towns = p.Career.TakeFiefsAway();
        foreach (var t in towns) p.War.SetTownConqueror(p.Game, t, Career.PlayerPower);
        return towns;
    }
}
