using Meitou.Data;

namespace KuoLivingWorld;

/// <summary>
/// (3.18.0, a player: "is there a way back in for factions? the Rebel Farmers and Anti-Slavers both lost their strongholds and stand at 0 power")
/// The engine raises an army only from a faction's own towns, so a nation with no town could never march again. A nation that holds no town while one
/// of its leaders is alive and free rises, after the setting's days, in one of its OWN home towns: the garrison there is driven out, and no one storms
/// the town for <see cref="ShieldDays"/> days. Never a town the player's power holds or the player governs, never one the player is near, and never
/// against an army already on its way there. The player's power can also give such a nation its town back (<see cref="GiveHome"/>).
/// Decided by the day and <see cref="IWar.Roll"/> only; the clocks and the shields are hashed and saved (save version 10).
/// </summary>
sealed partial class Warfare
{
    internal const int ShieldDays = 20;
    const double ComebackChance = 0.25;     // a day, once the days are over: several fallen nations do not all rise on one day
    readonly SortedDictionary<string, int> landlessSince = new(StringComparer.Ordinal);     // nation -> the day it was first seen without a town
    readonly SortedDictionary<string, int> shieldUntil = new(StringComparer.Ordinal);       // town -> last day no one storms it

    internal int LandlessSince(string nation) => landlessSince.GetValueOrDefault(nation, -1);
    internal bool Shielded(string town) => shieldUntil.TryGetValue(town, out int until) && chronicle.Day <= until;
    bool ComebackSaved => landlessSince.Count > 0 || shieldUntil.Count > 0;

    /// <summary>The nation's own towns that someone else holds now and that can be given back (<see cref="CanRetake"/>), by record id.</summary>
    List<(int Site, TownFact Town, string Holder)> LostHomes(IWar g, string nation)
    {
        var list = new List<(int, TownFact, string)>();
        foreach (int s in chronicle.Tracked)
            if (chronicle.Town(s) is { } t && OwnNation(t.Town) == nation && HolderNation(g, s) is { } h && h != nation && CanRetake(g, t.Town, nation))
                list.Add((s, t, h));
        list.Sort((a, b) => string.CompareOrdinal(a.Item2.Town, b.Item2.Town));
        return list;
    }

    /// <summary>The leader named in the news: the nation's head when free, else its first free leader; null when the registry knows none.</summary>
    string? FreeLeader(IWar g, string nation) => facts.NationsByKey.TryGetValue(nation, out var n)
        ? facts.File.Leaders.Where(l => l.Faction is not null && n.Factions.Contains(l.Faction) && g.Unique(l.Id).State == 1)
            .OrderBy(l => l.Rank == "head" ? 0 : 1).ThenBy(l => l.Id, StringComparer.Ordinal).FirstOrDefault()?.Name
        : null;

    /// <summary>Every political day: the clocks of the nations without a town, and the ones that rise today.</summary>
    void Comebacks(IWar g, int day, Options o)
    {
        foreach (var t in shieldUntil.Where(x => x.Value < day).Select(x => x.Key).ToList()) shieldUntil.Remove(t);
        if (!o.Comebacks) { landlessSince.Clear(); return; }
        foreach (var n in facts.File.Nations.Select(n => n.Key).Where(k => k != Career.PlayerPower).Order(StringComparer.Ordinal))
        {
            var homes = !Risen(n) || HoldsTown(g, n) ? [] : LostHomes(g, n);
            if (homes.Count == 0) { landlessSince.Remove(n); continue; }
            if (!Led(g, n))
            {
                if (landlessSince.Remove(n)) chronicle.Tell(NewsKind.War, $"No one is left to lead {Lower(NationName(n))}.");
                continue;
            }
            if (!landlessSince.TryGetValue(n, out int since))
            {
                landlessSince[n] = day;      // also for a save made before 3.18.0: its clock starts at the first day after the load
                chronicle.Tell(NewsKind.War, $"{NationName(n)} hold no town now. " + (FreeLeader(g, n) is { } who
                    ? $"While {who} lives, their people wait for their hour." : "Their people wait for their hour."));
                continue;
            }
            if (day - since < Math.Max(1, o.ComebackDays)) continue;
            if (g.Roll(Rng.StableHash(n) ^ ((ulong)(uint)day << 20) ^ 0xC0EBAC4u) >= ComebackChance) continue;
            (int Site, TownFact Town, string Holder, double D)? best = null;
            foreach (var (s, t, holder) in homes)
            {
                if (!MayRise(g, n, s, t, holder)) continue;
                double d = Defence(g, t.Town, s, holder, o);
                if (best is null || d < best.Value.D) best = (s, t, holder, d);
            }
            if (best is { } b) Rise(g, n, b.Site, b.Town, b.Holder, day);
        }
    }

    bool MayRise(IWar g, string nation, int site, TownFact t, string holder)
    {
        if (holder == Career.PlayerPower || Career?.Fiefs.Any(f => f.Town == t.Town) == true) return false;       // never the player's
        if (g.PlayerAt(site) || g.SiteLoaded(site)) return false;                                                 // nor before their eyes
        if (assaults.Any(a => a.Town == t.Town && a.Nation != nation) || musters.Any(m => m.Town == t.Town && m.Nation != nation)) return false;
        return WarIndex(nation, holder) is not (>= 0 and var war) || !Resting(war);                                // a truce is kept
    }

    void Rise(IWar g, string nation, int site, TownFact t, string holder, int day)
    {
        if (!GiveBack(g, nation, site, t.Town)) return;
        foreach (var own in assaults.Where(a => a.Town == t.Town && a.Nation == nation).ToList())
        {
            assaults.Remove(own);           // its own men on the way there have arrived
            g.EndAssault(own.Faction, own.Id, true, quiet: true);
            g.DropRetries(own.Faction, own.Campaign);
        }
        AddLoss(g, holder, Math.Max(1, facts.File.Defence.GetValueOrDefault(t.Town, 2)) * facts.File.WarRules.DefencePerSquad * 0.5);
        ledger.Add((day, t.Town, holder, nation, false));
        Settled(nation, t.Town, day);
        chronicle.Tell(NewsKind.War, $"{NationName(nation)} rise in {t.Name} and drive out {Lower(NationName(holder))}.", site);
    }

    void Settled(string nation, string town, int day)
    {
        takenOn[town] = day;
        shieldUntil[town] = day + ShieldDays;
        landlessSince.Remove(nation);
        plundered.Remove(town);
        pressure.Remove(town);
        nextAssaultDay[nation] = day + Math.Max(0, facts.File.WarRules.CooldownDays);
    }

    /// <summary>The town goes back to its own nation: every conquest marker lives again, else (its table still gives it away) the nation's own "held
    /// again" row. Nothing is changed when neither gives it the town.</summary>
    bool GiveBack(IWar g, string nation, int site, string town)
    {
        var before = ConquestsOf(town).Where(c => g.Unique(c.Marker).State == 0).Select(c => c.Marker).ToList();
        SetTownConqueror(g, town, null);
        if (HolderNation(g, site) == nation) return true;
        var own = ConquestsOf(town).FirstOrDefault(c => c.Nation == nation);
        if (own is not null)
        {
            g.SetMarker(own.Marker, dead: true);
            if (HolderNation(g, site) == nation) return true;
            g.SetMarker(own.Marker, dead: false);
        }
        foreach (var m in before) g.SetMarker(m, dead: true);
        return false;
    }

    // ---------------------------------------------------------------- the player's hand (My Faction tab: "Give {town} to {nation}")

    /// <summary>The towns the player's power holds whose own nation has no town left and still has a leader: they can be given back.</summary>
    internal List<(string Town, string Name, string Nation)> Givable(IWar g)
    {
        var list = new List<(string, string, string)>();
        foreach (int s in chronicle.Tracked)
        {
            if (chronicle.Town(s) is not { } t || HolderNation(g, s) != Career.PlayerPower || OwnNation(t.Town) is not { } home || home == Career.PlayerPower) continue;
            if (!Risen(home) || HoldsTown(g, home) || !Led(g, home) || !CanRetake(g, t.Town, home)) continue;
            list.Add((t.Town, t.Name, home));
        }
        list.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return list;
    }

    /// <summary>The player gives a town of their power back to its own fallen nation. Empty when done, else why not.</summary>
    internal string GiveHome(IWar g, string town, string giver)
    {
        if (Givable(g).Where(x => x.Town == town).ToList() is not [var hit]) return "it cannot be given now";
        if (assaults.Any(a => a.Town == town && a.Kind != OpKind.Relief)) return $"an army is marching on {hit.Name}";
        int site = chronicle.SiteOf(town), day = chronicle.Day;
        if (!GiveBack(g, hit.Nation, site, town)) return "its people would not come back";
        ledger.Add((day, town, Career.PlayerPower, hit.Nation, false));
        Settled(hit.Nation, town, day);
        chronicle.Tell(NewsKind.War, $"{giver} give {hit.Name} back to {Lower(NationName(hit.Nation))}: they have a home again.", site);
        return "";
    }

    /// <summary>The Wars page: who waits for a way back, and until when.</summary>
    void ComebackLines(Options o, List<string> list)
    {
        if (!o.Comebacks) return;
        foreach (var (n, since) in landlessSince)
            list.Add($"{NationName(n)} hold no town; they may rise in one of their own from day {since + Math.Max(1, o.ComebackDays)}");
    }

    // ---------------------------------------------------------------- hash, save (version 10)

    void ComebackHash(ref StateHasher h)
    {
        if (!ComebackSaved) return;         // nothing fallen: the hash 3.17.0 gives
        h.Add(landlessSince.Count);
        foreach (var (n, d) in landlessSince) { h.Add(Rng.StableHash(n)); h.Add(d); }
        h.Add(shieldUntil.Count);
        foreach (var (t, d) in shieldUntil) { h.Add(Rng.StableHash(t)); h.Add(d); }
    }

    void ComebackWrite(BinaryWriter w)
    {
        w.Write(landlessSince.Count);
        foreach (var (n, d) in landlessSince) { w.Write(n); w.Write(d); }
        w.Write(shieldUntil.Count);
        foreach (var (t, d) in shieldUntil) { w.Write(t); w.Write(d); }
    }

    void ComebackRead(BinaryReader r, bool saved)
    {
        landlessSince.Clear(); shieldUntil.Clear();
        if (!saved) return;
        for (int n = r.ReadInt32(); n > 0; n--) landlessSince[r.ReadString()] = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--) shieldUntil[r.ReadString()] = r.ReadInt32();
    }
}
