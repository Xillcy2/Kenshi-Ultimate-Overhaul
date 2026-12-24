using System.Numerics;

namespace KuoLivingWorld;

/// <summary>(3.10.0) The Career page's Field orders: lie in wait on the roads near an enemy town (<see cref="Town"/>), or ("") call the ambush off.</summary>
public sealed record SortieCommand(string Town) : SimCommand;

/// <summary>(3.10.0) An ambush the player lays (<see cref="Warfare.LieInWait"/>): on the way (<see cref="Phase"/> 0), lying in wait (1), fighting (2);
/// the people of the patrols and caravans struck, by their keys.</summary>
sealed class Sortie
{
    public string Nation = "";        // the nation the player served when they laid it
    public string Town = "";          // the town whose roads they lie in wait on
    public byte Phase;
    public double Ordered;            // game hours
    public double WaitFrom = -1;
    public double StruckAt = -1;
    public double FightHours = 2;     // the setting "Ambush fight hours" when it was sprung
    public string Struck = "";        // the nation of the first squad struck
    public bool Caravan;              // a caravan was struck
    public readonly SortedSet<ulong> Killed = [];
    public readonly SortedSet<ulong> Downed = [];
}

/// <summary>
/// (3.10.0) Ambushes the player lays (a Discord request, 2026-12-08: "Would it be possible to do this with ambushes at all? So you follow a certain path
/// into and out of an enemy area looking for opportunities. With a start and end-timer possibly. If you find and attack a patrol or caravan the timer
/// stops within 1/2/3 ingame hours and scores get tallied?"). From the Career page (Field orders) the player who serves a nation picks one of the
/// towns of its enemies nearest to them. Their people must reach its roads (within the design's sortie <c>area</c> of the town's centre) within
/// <c>reach_hours</c>; then they lie in wait there up to <c>hunt_hours</c>. The first blow of one of the player's people that knocks down or kills
/// someone of a patrol or a caravan (a roaming squad, <see cref="PlayerBlow.Roam"/>) of a nation at war with the one they serve, on those roads,
/// springs the ambush; <c>fight_hours</c> later it is scored: the people of the patrols and caravans killed and knocked out on those roads (a little
/// further once the fight is on), and a caravan struck. The score brings merit with the nation served, and the town's roads count more ambushes
/// (its garrison worn down, as by the nations' own ambushes). The news says each step and its hour; the Career page and the box say the next. Off
/// with the setting "Ambushes you lay", or without a [sortie] block in the facts (KUO Standalone's). All state hashed and saved (wars block version 7).
/// </summary>
sealed partial class Warfare
{
    Sortie? sortie;
    double sortieEnded = -1000;           // the game hour the last ambush that struck ended (its rest)
    int sortiesLaid, sortiesStruck, sortieMerit, bestDay;
    double bestScore, totalScore;
    string bestTown = "";

    SortieRules? SortieR => facts.File.Sortie;
    internal Sortie? SortieNow => sortie;
    internal int SortiesLaid => sortiesLaid;
    internal int SortiesStruck => sortiesStruck;
    internal double BestScore => bestScore;
    internal double TotalScore => totalScore;
    internal int SortieMerit => sortieMerit;

    bool SortiesOn(Options o) => SortieR is not null && o.Sorties && o.CareerOn && o.Wars;

    /// <summary>The setting "Ambush fight hours" (1 to 3).</summary>
    static double Fight(Options o) => Math.Clamp(o.AmbushFightHours, 1, 3);

    /// <summary>Whether an ambush is laid now (the blows are then watched even with "Your fighting wears nations down" off).</summary>
    internal bool SortieActive => sortie is not null && SortiesOn(options());

    /// <summary>Whether the player may lay an ambush now, and why not.</summary>
    internal (bool Ok, string Why) SortieState(IWar g, Options o)
    {
        if (SortieR is not { } r) return (false, "there are no such orders in this game");
        if (!o.Wars) return (false, "the wars are off (setting)");
        if (!SortiesOn(o)) return (false, "laying ambushes is off (setting \"Ambushes you lay\")");
        if (Career is not { } k || k.Served.Length == 0) return (false, "you serve no nation");
        if (!AtWarAny(k.Served)) return (false, $"{Lower(NationName(k.Served))} are at war with no one now");
        var ranks = facts.File.Career.RankList();
        int need = Math.Clamp(r.Rank, 0, Math.Max(0, ranks.Count - 1));
        if (k.RankIn(k.Served) < need) return (false, k.NeedRank(k.Served, need, "lay one"));
        if (sortie is { } s) return (false, $"you are lying in wait near {TownName(s.Town)} already");
        double next = sortieEnded + Math.Max(0, r.CooldownHours);
        if (g.GameHours < next) return (false, $"your people rest after the last one; the next {When(Math.Ceiling(next))}");
        return (true, "");
    }

    string TownName(string town) => facts.TownsByRecord.GetValueOrDefault(town)?.Name ?? town;

    /// <summary>The towns of the nations at war with the one served nearest the player's people on their feet (the design's sortie <c>towns</c>), with
    /// their holder and the km to their roads.</summary>
    internal List<(string Town, string Enemy, double Km)> SortieTargets(IWar g)
    {
        var list = new List<(string, string, double)>();
        if (SortieR is not { } r || Career is not { Served.Length: > 0 } k) return list;
        var party = g.PlayerParty().Where(p => !p.Carried && !p.Down).Select(p => new Vector2(p.X, p.Z)).ToList();
        if (party.Count == 0) return list;
        foreach (int s in chronicle.Tracked)
        {
            if (chronicle.Town(s) is not { } t || HolderNation(g, s) is not { } holder || holder == k.Served || !AtWarWith(k.Served, holder) || !CanTarget(k.Served, holder, t)) continue;
            var c = XZ(g.SitePosition(s));
            double d = party.Min(p => Vector2.Distance(p, c));
            list.Add((t.Town, holder, Math.Max(0, d - Math.Max(0, r.Area)) / 10000.0));
        }
        return [.. list.OrderBy(x => x.Item3).ThenBy(x => x.Item1, StringComparer.Ordinal).Take(Math.Max(1, r.Towns))];
    }

    /// <summary>Lays an ambush on the roads near a town (the Career page's order), or ("") calls the one laid off.</summary>
    internal void LieInWait(IWar g, string town)
    {
        var o = options();
        if (town.Length == 0)
        {
            if (sortie is not { } laid) return;
            sortie = null;
            if (laid.Phase == 2) sortieEnded = g.GameHours;     // a fight under way still costs its rest (and is not scored)
            chronicle.Tell(NewsKind.Career, $"You call off the ambush near {TownName(laid.Town)}.", chronicle.SiteOf(laid.Town));
            return;
        }
        var (ok, why) = SortieState(g, o);
        if (!ok) { chronicle.Tell(NewsKind.Career, $"You cannot lie in wait: {why}."); return; }
        var r = SortieR!;
        string served = Career!.Served;
        if (SortieTargets(g).FirstOrDefault(t => t.Town == town) is not { Town.Length: > 0 } hit)
        {
            chronicle.Tell(NewsKind.Career, $"You cannot lie in wait near {TownName(town)} now: it is not one of the enemy towns nearest your people.");
            return;
        }
        sortie = new Sortie { Nation = served, Town = town, Ordered = g.GameHours };
        sortiesLaid++;
        var enemies = WarsOf(served).Where(x => !Resting(x.Index) && x.War.Chance > 0).Select(x => Lower(NationName(Other(x.War, served)))).Distinct().ToList();
        chronicle.Tell(NewsKind.Career, $"You set out to lie in wait on the roads near {TownName(town)}, held by {NationName(hit.Enemy)}: reach them " +
            $"{When(g.GameHours + r.ReachHours)} (within {r.Area / 10000.0:0.#} km of the town), then wait up to {r.HuntHours:0} hours for a patrol or a caravan of " +
            $"{string.Join(" or ", enemies)}. Fall on it, and the fight is scored {Fight(o):0} {(Fight(o) == 1 ? "hour" : "hours")} after the first blow.",
            chronicle.SiteOf(town));
    }

    /// <summary>Whether one of the player's people on their feet stands within the design's sortie area of a town.</summary>
    bool PartyOnRoads(IWar g, int site, double area)
    {
        var c = XZ(g.SitePosition(site));
        double a2 = Math.Max(0, area) * Math.Max(0, area);
        return g.PlayerParty().Any(p => !p.Carried && !p.Down && Vector2.DistanceSquared(new Vector2(p.X, p.Z), c) <= a2);
    }

    /// <summary>Every look of the tick: the ambush's clocks (reaching the roads, the wait, the fight).</summary>
    void SortieWatch(IWar g)
    {
        var s = sortie!;
        var o = options();
        string town = TownName(s.Town);
        int site = chronicle.SiteOf(s.Town);
        if (SortieR is not { } r || site < 0)
        {
            sortie = null;
            return;
        }
        if (!SortiesOn(o) || Career?.Served != s.Nation)
        {
            sortie = null;
            chronicle.Tell(NewsKind.Career, Career?.Served == s.Nation ? $"The ambush near {town} is called off (setting)."
                : $"You no longer serve {Lower(NationName(s.Nation))}: the ambush near {town} is called off.", site);
            return;
        }
        double now = g.GameHours;
        switch (s.Phase)
        {
            case 0:
                if (PartyOnRoads(g, site, r.Area))
                {
                    s.Phase = 1;
                    s.WaitFrom = now;
                    chronicle.Tell(NewsKind.Career, $"Your people reach the roads near {town} and lie in wait until {Clock(now + r.HuntHours)}.", site);
                }
                else if (now - s.Ordered > r.ReachHours)
                {
                    sortie = null;
                    chronicle.Tell(NewsKind.Career, $"Your people never reached the roads near {town}: the ambush is called off.", site);
                }
                break;
            case 1:
                if (now - s.WaitFrom > r.HuntHours)
                {
                    sortie = null;
                    sortieEnded = now;
                    chronicle.Tell(NewsKind.Career, $"No patrol or caravan of the enemy came by the roads near {town} in {r.HuntHours:0} hours: your people give up the ambush.", site);
                }
                break;
            default:
                if (now - s.StruckAt >= s.FightHours) Tally(g);
                break;
        }
    }

    /// <summary>The player's blows the combat step saw (before the hour): those on patrols and caravans of the enemies of the nation served, on the
    /// ambush's roads, spring it and count in its score. Sorted, so any order of the same blows counts the same.</summary>
    internal void SortieBlows(IWar g, IReadOnlyList<PlayerBlow> blows)
    {
        if (blows.Count == 0 || sortie is not { } s || SortieR is not { } r || !SortiesOn(options()) || Career?.Served != s.Nation) return;
        int site = chronicle.SiteOf(s.Town);
        if (site < 0) return;
        var c = XZ(g.SitePosition(site));
        foreach (var b in blows.OrderBy(b => b.Key).ThenBy(b => b.Dead ? 1 : 0).ThenBy(b => b.Faction, StringComparer.Ordinal))
        {
            if (b.Roam == 0 || facts.NationOf(b.Faction) is not { } n || n.Key == s.Nation || !AtWarWith(s.Nation, n.Key)) continue;
            // the roads: the design's area; once the fight is on, a little further (a struck patrol runs)
            double reach = Math.Max(0, r.Area) * (s.Phase == 2 ? 1.5 : 1);
            if (Vector2.DistanceSquared(new Vector2(b.X, b.Z), c) > reach * reach) continue;
            if (s.Phase < 2)
            {
                if (s.WaitFrom < 0) s.WaitFrom = g.GameHours;
                s.Phase = 2;
                s.StruckAt = g.GameHours;
                s.FightHours = Fight(options());
                s.Struck = n.Key;
                sortiesStruck++;
                // the design's names say whose ("a Holy Sentinel patrol"); the bare defaults do not
                string what = b.Roam == 2 ? n.Caravan : n.Patrol;
                string whose = what is "patrol" or "caravan" ? $"{A(what)} of {Lower(n.Name)}" : A(what);
                chronicle.Tell(NewsKind.Career, $"Your people fall on {whose} near {TownName(s.Town)}: the fight is scored " +
                    $"{Clock(s.StruckAt + s.FightHours)}.", site);
            }
            if (b.Roam == 2) s.Caravan = true;
            if (b.Dead) { s.Killed.Add(b.Key); s.Downed.Remove(b.Key); }
            else if (!s.Killed.Contains(b.Key)) s.Downed.Add(b.Key);
        }
    }

    /// <summary>The score of what the ambush struck (the design's points).</summary>
    static double Score(SortieRules r, int killed, int downed, bool caravan) =>
        killed * r.KillPoints + downed * r.DownPoints + (caravan ? r.CaravanPoints : 0);

    /// <summary>The fight's hours are up: the score, the merit, the town's roads worn down, the news.</summary>
    void Tally(IWar g)
    {
        var s = sortie!;
        var r = SortieR!;
        sortie = null;
        sortieEnded = g.GameHours;
        int site = chronicle.SiteOf(s.Town);
        string town = TownName(s.Town);
        int k = s.Killed.Count, d = s.Downed.Count;
        double score = Score(r, k, d, s.Caravan);
        totalScore += score;
        bool best = score > bestScore && sortiesStruck > 1;
        if (score > bestScore) { bestScore = score; bestTown = s.Town; bestDay = chronicle.Day; }
        var n = facts.NationsByKey.GetValueOrDefault(s.Struck);
        string what = s.Caravan ? n?.Caravan ?? "caravan" : n?.Patrol ?? "patrol";
        string struck = k + d == 0 ? $"none of the {what} was cut down" : $"{k} killed and {d} knocked out";
        chronicle.Tell(NewsKind.Career, $"Your ambush near {town} is over: {struck}{(s.Caravan ? ", and a caravan's goods are left on the road" : "")}. Score {score:0.#}" +
            (best ? ", your best yet." : "."), site);
        if (score <= 0) return;
        int merit = Math.Min(Math.Max(0, r.MeritMax), (int)Math.Round(score * Math.Max(0, r.MeritPerPoint)));
        if (merit > 0 && s.Nation != Career.PlayerPower)
        {
            sortieMerit += merit;
            Career?.Earn(g, s.Nation, merit, $"for your ambush near {town} (score {score:0.#})");
        }
        if (r.Pressure > 0)
        {
            var cur = pressure.GetValueOrDefault(s.Town);
            pressure[s.Town] = (Math.Min(Math.Max(1, S.PressureMax), cur.Points + r.Pressure), chronicle.Day);
        }
    }

    /// <summary>The Career page's Field orders: the ambush under way and its clock, or what may be laid; the scores so far. And the towns to choose.</summary>
    internal (string Text, IReadOnlyList<(string Town, string Label)> Targets, bool CanCallOff) SortieView(IWar g)
    {
        if (SortieR is not { } r) return ("", [], false);
        var o = options();
        var targets = new List<(string, string)>();
        string text;
        if (sortie is { } s)
        {
            string town = TownName(s.Town);
            text = s.Phase switch
            {
                0 => $"AMBUSH: reach the roads near {town} (within {r.Area / 10000.0:0.#} km of it) by {Clock(s.Ordered + r.ReachHours)}.",
                1 => $"AMBUSH: lying in wait near {town} until {Clock(s.WaitFrom + r.HuntHours)}: fall on a patrol or a caravan of the enemy.",
                _ => $"AMBUSH: fighting near {town} since {Clock(s.StruckAt)}: {s.Killed.Count} killed, {s.Downed.Count} knocked out so far" +
                     $"{(s.Caravan ? ", a caravan struck" : "")}; scored {Clock(s.StruckAt + s.FightHours)}.",
            };
        }
        else
        {
            var (ok, why) = SortieState(g, o);
            text = ok ? $"Lie in wait on the roads near an enemy town: reach them within {r.ReachHours:0} hours, wait up to {r.HuntHours:0} for a patrol or a caravan, " +
                        $"and the fight is scored {Fight(o):0} {(Fight(o) == 1 ? "hour" : "hours")} after your first blow (killed {r.KillPoints:0.#}, knocked out {r.DownPoints:0.#}, a caravan " +
                        $"{r.CaravanPoints:0.#}; {r.MeritPerPoint:0.#} merit a point, at most {r.MeritMax})."
                : $"You cannot lie in wait now: {why}.";
            if (ok)
                foreach (var t in SortieTargets(g))
                    targets.Add((t.Town, $"Lie in wait near {TownName(t.Town)}  (held by {Lower(NationName(t.Enemy))}, {t.Km:0.0} km from your people)"));
            if (ok && targets.Count == 0) text += " Your people are nowhere near a town of the enemy (or none of them is on their feet).";
        }
        if (sortiesLaid > 0)
            text += $" Your ambushes: {sortiesLaid} laid, {sortiesStruck} sprung, {totalScore:0.#} points and {sortieMerit} merit in all" +
                    (bestScore > 0 ? $"; best {bestScore:0.#} near {TownName(bestTown)} (day {bestDay})." : ".");
        return (text, targets, sortie is not null);
    }

    /// <summary>The chronicle box's word on the ambush now, "" without one.</summary>
    string SortieDuty(IWar g)
    {
        if (sortie is not { } s || SortieR is not { } r) return "";
        string town = TownName(s.Town);
        return s.Phase switch
        {
            0 => $"Ambush: reach {town}'s roads by {Clock(s.Ordered + r.ReachHours)}",
            1 => $"Ambush near {town} until {Clock(s.WaitFrom + r.HuntHours)}",
            _ => $"Ambush near {town}: scored {Clock(s.StruckAt + s.FightHours)}",
        };
    }

    /// <summary>The Wars page's line of the player's ambushes.</summary>
    void SortieLines(List<string> list)
    {
        if (sortiesLaid == 0) return;
        list.Add($"Your ambushes: {sortiesLaid} laid, {sortiesStruck} sprung, {totalScore:0.#} points in all" +
                 (bestScore > 0 ? $" (best {bestScore:0.#} near {TownName(bestTown)}, day {bestDay})" : ""));
    }

    // ---------------------------------------------------------------- hash, save (wars block version 7)

    void SortieHash(ref StateHasher h)
    {
        h.Add(sortie is not null);
        if (sortie is { } s)
        {
            h.Add(Rng.StableHash(s.Nation)); h.Add(Rng.StableHash(s.Town)); h.Add((int)s.Phase); h.Add(s.Ordered); h.Add(s.WaitFrom); h.Add(s.StruckAt); h.Add(s.FightHours);
            h.Add(Rng.StableHash(s.Struck)); h.Add(s.Caravan);
            h.Add(s.Killed.Count);
            foreach (var x in s.Killed) h.Add(x);
            h.Add(s.Downed.Count);
            foreach (var x in s.Downed) h.Add(x);
        }
        h.Add(sortieEnded); h.Add(sortiesLaid); h.Add(sortiesStruck); h.Add(sortieMerit); h.Add(bestDay); h.Add(bestScore); h.Add(totalScore); h.Add(Rng.StableHash(bestTown));
    }

    void SortieWrite(BinaryWriter w)
    {
        w.Write(sortie is not null);
        if (sortie is { } s)
        {
            w.Write(s.Nation); w.Write(s.Town); w.Write(s.Phase); w.Write(s.Ordered); w.Write(s.WaitFrom); w.Write(s.StruckAt); w.Write(s.FightHours); w.Write(s.Struck); w.Write(s.Caravan);
            w.Write(s.Killed.Count);
            foreach (var x in s.Killed) w.Write(x);
            w.Write(s.Downed.Count);
            foreach (var x in s.Downed) w.Write(x);
        }
        w.Write(sortieEnded); w.Write(sortiesLaid); w.Write(sortiesStruck); w.Write(sortieMerit); w.Write(bestDay); w.Write(bestScore); w.Write(totalScore); w.Write(bestTown);
    }

    /// <summary>The version 7 ambush block; older blocks start it empty.</summary>
    void SortieRead(BinaryReader r, int v)
    {
        sortie = null;
        sortieEnded = -1000;
        sortiesLaid = sortiesStruck = sortieMerit = bestDay = 0;
        bestScore = totalScore = 0;
        bestTown = "";
        if (v < 7) return;
        if (r.ReadBoolean())
        {
            var s = new Sortie
            {
                Nation = r.ReadString(), Town = r.ReadString(), Phase = r.ReadByte(), Ordered = r.ReadDouble(), WaitFrom = r.ReadDouble(), StruckAt = r.ReadDouble(), FightHours = r.ReadDouble(),
                Struck = r.ReadString(), Caravan = r.ReadBoolean(),
            };
            for (int n = r.ReadInt32(); n > 0; n--) s.Killed.Add(r.ReadUInt64());
            for (int n = r.ReadInt32(); n > 0; n--) s.Downed.Add(r.ReadUInt64());
            sortie = s;
        }
        sortieEnded = r.ReadDouble(); sortiesLaid = r.ReadInt32(); sortiesStruck = r.ReadInt32(); sortieMerit = r.ReadInt32(); bestDay = r.ReadInt32();
        bestScore = r.ReadDouble(); totalScore = r.ReadDouble(); bestTown = r.ReadString();
    }
}
