using System.Numerics;

namespace KuoLivingWorld;

/// <summary>
/// (3.11.0) Allies of the player, and fighting near the cities (a Discord thread of 2026-12-16: "The game's basic relationship system is quite weak; it's
/// easy to reach a 100-point standing, but once you're allies, all they really do is stop charging you taxes or provide minor help in small-scale
/// battles", and "it has seemed peaceful in the major cities so far").
///
/// Relief: a faction is the player's ally while its relation to the player is at least the design's [allies] relation (the game's own ally threshold,
/// 50). When a nation's siege or raid comes to a town of the player's own power, or to the town the player's people stand in, up to [allies] columns
/// allied nations (nearest first) send a relief column: a nation that is not the attacker, not the town's holder and not the player's power, at war
/// with or hostile to the attacker and not hostile to the town's holder, with a town of its own within reach and nothing else under way; each with the
/// chance of its relation / 100. The column is the nation's own war assault, started at the town (an operation of kind <see cref="OpKind.Relief"/>,
/// <see cref="Assault.Joins"/> = the attacker's nation): seen, its men fight the attackers; unseen, its men standing at the town add to the town's
/// defence. It goes home when the attack it came for ends. Asked when the attack starts and again when it reaches the town (the player may have come
/// meanwhile); the same roll and the column already sent keep the second ask from sending another. Setting "Allies come to your aid".
///
/// Prices (<see cref="PriceFactor"/>, the engine's trade price filter on <see cref="PoliticsSystem"/>): a shop whose people are the player's ally sells
/// to the player for less and buys for more. Setting "Allies trade at better prices".
///
/// Cities: a raid on a city or capital falls on its outskirts (<see cref="RaidGuard"/>), raiders weigh a city as nearer ([cities] pull), and a city the
/// player's people stand in draws raids from the nations at war with its holder (<see cref="RaidsDrawnToPlayer"/>). Setting "Raids reach the cities".
/// No new saved state: a relief column is an operation like the others (its kind and <see cref="Assault.Joins"/> are saved with it), and the rolls are
/// keyed on the day and the town.
/// </summary>
sealed partial class Warfare
{
    AlliesRules AR => facts.File.Allies;
    CitiesRules CR => facts.File.Cities;

    static bool ReliefOn(Options o) => o.Wars && o.AlliesRelieve;
    static bool CitiesOn(Options o) => o.Wars && o.Skirmishes && o.CityRaids;

    /// <summary>Whether a nation is the player's ally now: its leading faction's relation to the player reaches the design's ally relation. The
    /// player's own power is no one's ally.</summary>
    internal bool AlliedWithPlayer(IWar g, string nation) =>
        nation != Career.PlayerPower && facts.NationsByKey.TryGetValue(nation, out var n) && n.LeadFaction.Length > 0
        && g.PlayerRelation(n.LeadFaction) >= AR.Relation;

    /// <summary>The army of a relief column: a share of the nation's army, at least the smallest raid band.</summary>
    int ReliefArmy(IWar g, string nation, Options o)
    {
        int army = Army(g, nation, o);
        if (army <= 0) return 0;      // without strength: the record's own army
        return Math.Max(Math.Max(1, S.RaidMin), (int)Math.Round(army * Math.Clamp(AR.ArmyShare, 0, 1)));
    }

    /// <summary>A siege or raid has started, or reached its town: allies of the player send relief to a town of the player's power, or to the town
    /// the player's people stand in.</summary>
    void CallRelief(IWar g, Assault a, int site, int day)
    {
        var o = options();
        if (!ReliefOn(o) || a.Kind is not (OpKind.Siege or OpKind.Raid) || site < 0) return;
        var holder = chronicle.HoldingNow(g, site);
        if (holder.Condition == "ruined") return;
        string? holderNation = facts.NationOf(holder.Faction)?.Key;
        if (holderNation != Career.PlayerPower && !g.PlayerAt(site)) return;
        int columns = Math.Max(0, AR.Columns);
        int sent = assaults.Count(x => x.Kind == OpKind.Relief && x.Town == a.Town && x.Joins == a.Nation);
        if (sent >= columns) return;
        var at = XZ(g.SitePosition(site));
        double reach = Math.Max(0, AR.Reach);
        var near = new List<(float D, string Nation, string Lead)>();
        foreach (var n in facts.File.Nations)
        {
            string k = n.Key, lead = n.LeadFaction;
            if (k == a.Nation || k == holderNation || k == Career.PlayerPower || lead.Length == 0 || Busy(k) || !AlliedWithPlayer(g, k)) continue;
            if (!AtWarNow(k, a.Nation) && !g.Hostile(lead, a.Faction)) continue;          // they would only stand and watch
            if (holder.Faction is { Length: > 0 } hf && g.Hostile(lead, hf)) continue;     // they would fight the town's own people
            var origins = Origins(g, k);
            if (origins.Count == 0) continue;
            var (d, _) = Nearest(origins, at);
            if (d > reach * reach) continue;
            near.Add((d, k, lead));
        }
        foreach (var (_, k, lead) in near.OrderBy(x => x.D).ThenBy(x => x.Nation, StringComparer.Ordinal))
        {
            if (sent >= columns) break;
            double chance = Math.Clamp(g.PlayerRelation(lead) / 100.0, 0, 1);
            ulong key = Rng.StableHash(a.Town) ^ ((ulong)(uint)a.StartDay << 24) ^ (Rng.StableHash(k) << 3) ^ (Rng.StableHash(a.Nation) << 5) ^ 0xA11Eu;
            if (g.Roll(key) >= chance) continue;
            if (Launch(g, k, a.Nation, site, NearestOwnFaction(g, k, site), false, day, OpKind.Relief, ReliefArmy(g, k, o), -1, joins: a.Nation) is null)
            {
                sent++;
                reliefs++;
            }
        }
    }

    /// <summary>The men of the relief columns standing at a town against an attacking nation (unseen: they add to the town's defence).</summary>
    double ReliefDefence(IWar g, Assault a, Options o)
    {
        double add = 0;
        foreach (var s in assaults)
        {
            if (s.Kind != OpKind.Relief || s.Town != a.Town || s.Joins != a.Nation || s.AtTarget < 0) continue;
            if (g.Assault(s.Faction, s.Id) is not { } l) continue;
            add += WarMen(g, o, l.Standing, s) * Prowess(s.Nation, o);
        }
        return add;
    }

    /// <summary>An attack ends: the relief columns that came for it go home (their engine campaigns quietly); a town that held thanks its allies.</summary>
    void EndReliefs(IWar g, Assault a, int site, bool attackerWon)
    {
        var columns = assaults.Where(s => s.Kind == OpKind.Relief && s.Town == a.Town && s.Joins == a.Nation).ToList();
        if (columns.Count == 0) return;
        var there = columns.Where(s => s.AtTarget >= 0).Select(s => Lower(NationName(s.Nation))).Distinct().ToList();
        foreach (var s in columns) Finish(g, s, site, !attackerWon, true, null);
        if (!attackerWon && there.Count > 0)
        {
            reliefsHeld++;
            chronicle.Tell(NewsKind.War, $"{chronicle.Town(site)?.Name ?? a.Town} holds against {Lower(NationName(a.Nation))}, with {string.Join(" and ", there)} at its side.", site);
        }
    }

    /// <summary>A relief column has ended: its losses, and the news when it never got there.</summary>
    void ReliefEnded(IWar g, Assault a, int site, bool held, double men, string? why)
    {
        AddLoss(g, a.Nation, OwnLoss(a, men * (held ? 0.15 : 0.4)));
        if (why is not null)
            chronicle.Tell(NewsKind.War, $"The relief column of {Lower(NationName(a.Nation))} bound for {chronicle.Town(site)?.Name ?? a.Town} {why}.", site);
    }

    // ---------------------------------------------------------------- the cities

    /// <summary>What a raiding band meets at a town: raid_defence of its garrison with the walls; at a city or capital (with "Raids reach the cities")
    /// its outskirts, the [cities] share of the garrison without the walls.</summary>
    double RaidGuard(IWar g, string town, int site, string? holderNation, Options o)
    {
        double d = Defence(g, town, site, holderNation, o);
        if (CitiesOn(o) && g.Walled(site)) return d / Math.Max(1e-9, facts.File.WarRules.DefenceWalls) * Math.Max(0, CR.OutskirtsDefence);
        return d * S.RaidDefence;
    }

    /// <summary>How near a raid target weighs for the raiders: a city (with "Raids reach the cities") as if it were [cities] pull times nearer.</summary>
    float RaidWeight(IWar g, int site, float d, Options o)
    {
        if (!CitiesOn(o) || !g.Walled(site)) return d;
        double pull = Math.Max(1, CR.Pull);
        return (float)(d / (pull * pull));
    }

    /// <summary>Once a day: a city the player's people stand in draws a raid of the nearest nation at war with its holder that has nothing under way
    /// and may march today, its town (or neutral gathering place) within reach, at odds of at least the [cities] player_min_odds; with the [cities]
    /// player_chance (times "How often skirmishes happen") for each city and day. A plundered city draws none until it recovers.</summary>
    void RaidsDrawnToPlayer(IWar g, int day, Options o)
    {
        if (!CitiesOn(o)) return;
        float reach2 = (float)(S.Reach * S.Reach);
        foreach (int s in chronicle.Tracked)
        {
            if (!g.Walled(s) || !g.PlayerAt(s) || chronicle.Town(s) is not { } town || Plundered(town.Town)) continue;
            if (HolderNation(g, s) is not { } enemy) continue;
            if (assaults.Any(x => x.Town == town.Town && x.Kind is (OpKind.Siege or OpKind.Raid))) continue;
            double chance = Math.Clamp(CR.PlayerChance * o.SkirmishIntensity, 0, 1);
            ulong key = Rng.StableHash(town.Town) ^ ((ulong)(uint)day << 20) ^ 0xC17Eu;
            if (g.Roll(key) >= chance) continue;
            var at = XZ(g.SitePosition(s));
            (float D, string Nation, int Staging, int Band)? best = null;
            foreach (var (i, w) in WarsOf(enemy))
            {
                string nation = Other(w, enemy);
                if (Resting(i) || Regrouping(i, nation, day) || w.Chance * o.WarIntensity <= 0) continue;
                if (!CanTarget(nation, enemy, town) || Busy(nation) || day < nextAssaultDay.GetValueOrDefault(nation)) continue;
                var origins = Origins(g, nation);
                if (origins.Count == 0) continue;
                var (d, staging) = Nearest(origins, at);
                if (d > reach2) continue;
                int band = RaidBand(Army(g, nation, o));
                if (Odds(band * PlanScale(g, o) * Prowess(nation, o), RaidGuard(g, town.Town, s, enemy, o)) < CR.PlayerMinOdds) continue;
                if (best is null || d < best.Value.D || (d == best.Value.D && string.CompareOrdinal(nation, best.Value.Nation) < 0))
                    best = (d, nation, staging, band);
            }
            if (best is { } b && LaunchOrMuster(g, b.Nation, enemy, s, NearestOwnFaction(g, b.Nation, s), false, day, OpKind.Raid, b.Band, b.Staging) is null)
                cityRaids++;
        }
    }

    // ---------------------------------------------------------------- prices

    /// <summary>The price factor of a deal with a shop whose people's relation to the player is <paramref name="relation"/>: below the ally relation 1;
    /// from it to 100 the player buys for buy_discount..buy_discount_max less and sells for sell_bonus..sell_bonus_max more.</summary>
    internal static double PriceFactor(AlliesRules r, double relation, bool playerSells)
    {
        if (relation < r.Relation) return 1;
        double t = r.Relation >= 100 ? 1 : Math.Clamp((relation - r.Relation) / (100 - r.Relation), 0, 1);
        if (playerSells) return 1 + Math.Max(0, r.SellBonus + t * (r.SellBonusMax - r.SellBonus));
        return 1 - Math.Clamp(r.BuyDiscount + t * (r.BuyDiscountMax - r.BuyDiscount), 0, 0.9);
    }

    // ---------------------------------------------------------------- counts for the offline checks only: not hashed, not saved, nothing reads them in a game

    int reliefs, reliefsHeld, cityRaids;
    internal int Reliefs => reliefs;
    internal int ReliefsHeld => reliefsHeld;
    internal int CityRaids => cityRaids;
}
