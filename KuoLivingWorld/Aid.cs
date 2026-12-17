namespace KuoLivingWorld;

/// <summary>(3.9.0) A pact of a common cause: two nations of one cause against an enemy that pressed one of them (<see cref="Caller"/>), until a day.
/// Unlike an alliance the player brokers it raises no relations and marches with no one: the two are often too far apart for that.</summary>
sealed class Pact
{
    public string A = "", B = "";
    public string Against = "";
    public string Caller = "";
    public int Since, Until;
}

/// <summary>
/// (3.9.0) Nations of a common cause help each other (a Discord question, 2026-12-07: "If a certain faction is having difficulty defending, why won't they
/// seek aid or alliance from other factions?"; and the answer the players gave: the Outlaws, the Flotsam, the Anti-Slavers and the Rebel Farmers lie
/// too far apart to come to each other's aid, "so it would have to look more like a game of Risk, where you're attacking on the fringes
/// simultaneously"). The design's [[common_cause]] lists the nations that share a cause. A nation is pressed by an enemy when that enemy lays siege to
/// a town it holds, or took one of its towns in the last aid pressed_days; it calls on every other nation of its cause at war with that enemy, and a
/// pact forms (or lasts longer) for aid pact_days. While it holds: each counts aid share of the other's strength against the common enemy (as an ally
/// does, <see cref="AllyPart"/>); when the enemy lays siege to one member, or one member marches on the enemy, every other member with nothing under
/// way strikes the enemy's town nearest to it at once (a siege at the odds its posture asks, else a raid at aid strike_odds): a second front; and an
/// enemy struck on a second front (an operation of a member under way against it, or ended in the last aid drawn_hours) fights an
/// unseen siege or raid against another member with aid drawn_share of its strength drawn off. A truce of a member
/// with the enemy ends the pact. Setting: "Nations of a common cause help each other". All state hashed and saved (wars block version 6).
/// </summary>
sealed partial class Warfare
{
    readonly List<Pact> pacts = [];
    // "<enemy>|<nation>" -> game hour until which the enemy still feels a strike of that nation (aid drawn_hours after it ended)
    readonly SortedDictionary<string, double> drawnUntil = new(StringComparer.Ordinal);
    int pactsMade, strikes;

    AidRules Aid => facts.File.Aid;
    internal IReadOnlyList<Pact> PactsNow => pacts;
    internal int PactsMade => pactsMade;
    internal int Strikes => strikes;

    /// <summary>The other nations of every cause a nation shares, in key order.</summary>
    IEnumerable<string> CauseFellows(string nation) =>
        facts.File.CommonCauses.Where(c => c.Nations.Contains(nation)).SelectMany(c => c.Nations).Where(n => n != nation && facts.NationsByKey.ContainsKey(n))
            .Distinct().Order(StringComparer.Ordinal);

    Pact? PactOf(string a, string b, string enemy) =>
        pacts.FirstOrDefault(p => p.Against == enemy && ((p.A == a && p.B == b) || (p.A == b && p.B == a)));

    /// <summary>The nations a pact binds to <paramref name="nation"/> against <paramref name="enemy"/> now (in key order; none with the setting off).</summary>
    internal IEnumerable<string> PactPartners(string nation, string enemy) => !options().CommonCause ? []
        : pacts.Where(p => p.Against == enemy && (p.A == nation || p.B == nation)).Select(p => p.A == nation ? p.B : p.A).Distinct().Order(StringComparer.Ordinal);

    /// <summary>Whether a nation is pressed by an enemy now: the enemy lays siege to (or marches on) a town it holds, or took one of its towns in the last
    /// pressed_days days. With the reason, for the news.</summary>
    internal (bool Pressed, string Why) Pressed(IPolitics g, string nation, string enemy, int day)
    {
        foreach (var a in assaults)
        {
            if (a.Nation != enemy || a.Kind != OpKind.Siege) continue;
            int site = chronicle.SiteOf(a.Town);
            if (site >= 0 && HolderNation(g, site) == nation) return (true, $"with {Lower(NationName(enemy))} marching on {chronicle.Town(site)?.Name ?? a.Town}");
        }
        foreach (var e in ledger.AsEnumerable().Reverse())
        {
            if (day - e.Day > Math.Max(0, Aid.PressedDays)) break;
            if (e.From == nation && e.To == enemy && e.Assault)
                return (true, $"having lost {facts.TownsByRecord.GetValueOrDefault(e.Town)?.Name ?? e.Town} to {Lower(NationName(enemy))}");
        }
        return (false, "");
    }

    /// <summary>A pressed nation calls on its cause: each fellow at war with the enemy now joins a pact against it (a new one is news; a standing one
    /// lasts longer). The fellows that joined, in key order.</summary>
    List<string> CallForAid(IPolitics g, string nation, string enemy, int day, string why)
    {
        var joined = new List<string>();
        if (!options().CommonCause || !AtWarNow(nation, enemy)) return joined;
        foreach (var fellow in CauseFellows(nation))
        {
            if (fellow == enemy || !AtWarNow(fellow, enemy)) continue;
            int until = day + Math.Max(1, Aid.PactDays);
            if (PactOf(nation, fellow, enemy) is { } p)
            {
                p.Until = Math.Max(p.Until, until);
            }
            else
            {
                var (a, b) = string.CompareOrdinal(nation, fellow) < 0 ? (nation, fellow) : (fellow, nation);
                pacts.Add(new Pact { A = a, B = b, Against = enemy, Caller = nation, Since = day, Until = until });
                pactsMade++;
                chronicle.Tell(NewsKind.War, $"{Sentence(why)}, {Lower(NationName(nation))} call on {Lower(NationName(fellow))} for aid, and they answer: until day {until} " +
                    $"the two stand together against {Lower(NationName(enemy))}, and each strikes at its towns when the other fights it.");
            }
            joined.Add(fellow);
        }
        return joined;
    }

    /// <summary>The political day: pacts that ran their days or lost their war end; a nation pressed by an enemy (a town lost lately) calls on its cause.</summary>
    void AidDaily(IPolitics g, int day, Options o)
    {
        foreach (var k in drawnUntil.Where(x => x.Value < g.GameHours).Select(x => x.Key).ToList()) drawnUntil.Remove(k);
        foreach (var p in pacts.ToList())
        {
            string both = $"{Lower(NationName(p.A))} and {Lower(NationName(p.B))}";
            if (!o.CommonCause) EndPact(p, "");
            else if (day > p.Until) EndPact(p, Sentence($"the common cause of {both} against {Lower(NationName(p.Against))} has run its course."));
            else if (!AtWarNow(p.A, p.Against) || !AtWarNow(p.B, p.Against))
                EndPact(p, Sentence($"with one of them no longer at war with {Lower(NationName(p.Against))}, the common cause of {both} ends."));
        }
        if (!o.CommonCause || facts.File.CommonCauses.Count == 0) return;
        foreach (var n in facts.File.CommonCauses.SelectMany(c => c.Nations).Distinct().Order(StringComparer.Ordinal).ToList())
        {
            if (!facts.NationsByKey.ContainsKey(n)) continue;
            foreach (var (_, w) in WarsOf(n).ToList())
            {
                string enemy = Other(w, n);
                if (!AtWarNow(n, enemy)) continue;
                var (pressed, why) = Pressed(g, n, enemy, day);
                if (pressed) CallForAid(g, n, enemy, day, why);
            }
        }
    }

    void EndPact(Pact p, string news)
    {
        pacts.Remove(p);
        if (news.Length > 0) chronicle.Tell(NewsKind.War, news);
    }

    /// <summary>A truce of a member with the enemy of its pact ends that pact at once.</summary>
    void TruceBreaksPacts(int war)
    {
        var w = facts.File.Wars[war];
        foreach (var p in pacts.ToList())
        {
            if (!((w.A == p.Against && (w.B == p.A || w.B == p.B)) || (w.B == p.Against && (w.A == p.A || w.A == p.B)))) continue;
            string member = w.A == p.Against ? w.B : w.A, other = member == p.A ? p.B : p.A;
            EndPact(p, $"Having made a truce with {Lower(NationName(p.Against))}, {Lower(NationName(member))} leave their common cause with {Lower(NationName(other))}.");
        }
    }

    /// <summary>
    /// An operation was launched: when it is the enemy's siege of a member's town, the member calls on its cause; when the enemy is besieged by a member
    /// (or a member's town is besieged), every other member of a pact against that enemy with nothing under way strikes the enemy's town nearest to it.
    /// </summary>
    void AnswerCalls(IWar g, Assault a, int site, int day)
    {
        var o = options();
        if (!o.CommonCause || facts.File.CommonCauses.Count == 0 || a.Kind != OpKind.Siege) return;
        // the enemy lays siege to a town of a member: the member calls, its fellows strike the besieger
        string? holder = HolderNation(g, site);
        if (holder is not null && holder != a.Nation && CauseFellows(holder).Any())
        {
            var joined = CallForAid(g, holder, a.Nation, day, $"with {Lower(NationName(a.Nation))} marching on {chronicle.Town(site)?.Name ?? a.Town}");
            foreach (var fellow in joined) Strike(g, fellow, a.Nation, day, holder, defending: true);
        }
        // a member marches on the enemy: its pact fellows strike the same enemy elsewhere (a fellow with something under way already fights)
        foreach (var fellow in PactPartners(a.Nation, a.Enemy).ToList()) Strike(g, fellow, a.Enemy, day, a.Nation, defending: false);
    }

    /// <summary>A member of a pact strikes the common enemy on a second front: its nearest town the member can storm at its posture's odds, else the
    /// nearest it can raid at aid strike_odds within reach. Nothing when the member has an operation under way, rests in a truce or regroups against the
    /// enemy, or can reach none of its towns.</summary>
    void Strike(IWar g, string nation, string enemy, int day, string fellow, bool defending)
    {
        var o = options();
        if (Busy(nation)) return;        // (3.10.0) an army gathering at a muster counts as under way
        int war = WarIndex(nation, enemy);
        // (KUO Standalone) Resting: a truce, or a war that waits (Waits is never true with the normal KUO's facts, so this is its truce check)
        if (war < 0 || Resting(war) || Regrouping(war, nation, day) || facts.File.Wars[war].Chance * o.WarIntensity <= 0) return;
        var origins = Origins(g, nation);
        if (origins.Count == 0) return;
        int army = Army(g, nation, o);
        if (PickSiege(g, nation, enemy, origins, army, o) is { } t)
        {
            // (3.10.5) the nation the player serves summons the player first (a muster), as for any march of its own
            int before = musters.Count;
            if (LaunchOrMuster(g, nation, enemy, t.Site, t.Faction, t.Retake, day, OpKind.Siege, army, t.Staging, answers: fellow, defending: defending) is null
                && musters.Count == before) strikes++;
            return;
        }
        if (!o.Skirmishes) return;
        int band = RaidBand(army);
        int was = musters.Count;
        if (PickRaid(g, nation, enemy, origins, band, o, Math.Clamp(Aid.StrikeOdds, 0, 1)) is { } r
            && LaunchOrMuster(g, nation, enemy, r.Site, NearestOwnFaction(g, nation, r.Site), false, day, OpKind.Raid, band, r.Staging, answers: fellow, defending: defending) is null
            && musters.Count == was)
            strikes++;
    }

    /// <summary>The nation whose strike elsewhere draws <paramref name="enemy"/> off at <paramref name="town"/>, where it fights <paramref name="side"/>: a
    /// nation with a pact with <paramref name="side"/> against the enemy that has an operation under way against it at another town, or ended one in the
    /// last aid drawn_hours (the enemy is still answering it); null when none.</summary>
    internal string? DrawnBy(IPolitics g, string enemy, string side, string town)
    {
        if (!options().CommonCause || Aid.DrawnShare <= 0) return null;
        var fellows = PactPartners(side, enemy).ToList();
        if (fellows.Count == 0) return null;
        foreach (var f in fellows)
        {
            if (assaults.Any(x => x.Nation == f && x.Enemy == enemy && x.Town != town && x.Kind is not (OpKind.Support or OpKind.Relief))) return f;
            if (drawnUntil.TryGetValue($"{enemy}|{f}", out double until) && g.GameHours <= until) return f;
        }
        return null;
    }

    /// <summary>An operation ended: a nation in a pact against its enemy leaves that enemy answering its strike for aid drawn_hours more.</summary>
    void AidFinished(IPolitics g, Assault a)
    {
        if (a.Kind is OpKind.Support or OpKind.Relief || !pacts.Any(p => p.Against == a.Enemy && (p.A == a.Nation || p.B == a.Nation))) return;
        drawnUntil[$"{a.Enemy}|{a.Nation}"] = g.GameHours + Math.Max(0, Aid.DrawnHours);
    }

    /// <summary>What remains of a side's strength when it is drawn off (1 when it is not).</summary>
    double DrawnFactor(string? by) => by is null ? 1 : Math.Clamp(1 - Aid.DrawnShare, 0, 1);

    void AidLines(List<string> list)
    {
        foreach (var p in pacts.OrderBy(p => p.Since).ThenBy(p => p.A, StringComparer.Ordinal))
            list.Add($"Common cause: {NationName(p.A)} and {NationName(p.B)} against {Lower(NationName(p.Against))} until day {p.Until} (each counts " +
                     $"{Aid.Share * 100:0}% of the other's strength; they strike its towns together)");
        if (pactsMade > 0 || strikes > 0)
            list.Add($"Common causes: {pactsMade} {(pactsMade == 1 ? "call" : "calls")} for aid answered, {strikes} {(strikes == 1 ? "strike" : "strikes")} on a second front");
    }

    // ---------------------------------------------------------------- hash, save (wars block version 6)

    void AidHash(ref StateHasher h)
    {
        foreach (var a in assaults) { h.Add(Rng.StableHash(a.Answers)); h.Add(a.Defending); }
        h.Add(pacts.Count);
        foreach (var p in pacts)
        {
            h.Add(Rng.StableHash(p.A)); h.Add(Rng.StableHash(p.B)); h.Add(Rng.StableHash(p.Against)); h.Add(Rng.StableHash(p.Caller)); h.Add(p.Since); h.Add(p.Until);
        }
        foreach (var (k, until) in drawnUntil) { h.Add(Rng.StableHash(k)); h.Add(until); }
        h.Add(pactsMade); h.Add(strikes);
    }

    void AidWrite(BinaryWriter w)
    {
        w.Write(assaults.Count);
        foreach (var a in assaults) { w.Write(a.Answers); w.Write(a.Defending); }
        w.Write(pacts.Count);
        foreach (var p in pacts) { w.Write(p.A); w.Write(p.B); w.Write(p.Against); w.Write(p.Caller); w.Write(p.Since); w.Write(p.Until); }
        w.Write(drawnUntil.Count);
        foreach (var (k, until) in drawnUntil) { w.Write(k); w.Write(until); }
        w.Write(pactsMade); w.Write(strikes);
    }

    /// <summary>The version 6 block (3.9.0, common causes); older blocks start it empty.</summary>
    void AidRead(BinaryReader r, int v)
    {
        pacts.Clear();
        drawnUntil.Clear();
        pactsMade = strikes = 0;
        if (v < 6) return;
        int na = r.ReadInt32();
        for (int i = 0; i < na; i++)
        {
            string answers = r.ReadString();
            bool defending = r.ReadBoolean();
            if (i < assaults.Count) { assaults[i].Answers = answers; assaults[i].Defending = defending; }
        }
        for (int n = r.ReadInt32(); n > 0; n--)
            pacts.Add(new Pact { A = r.ReadString(), B = r.ReadString(), Against = r.ReadString(), Caller = r.ReadString(), Since = r.ReadInt32(), Until = r.ReadInt32() });
        for (int n = r.ReadInt32(); n > 0; n--) drawnUntil[r.ReadString()] = r.ReadDouble();
        pactsMade = r.ReadInt32(); strikes = r.ReadInt32();
    }
}
