using System.Numerics;

namespace KuoLivingWorld;

/// <summary>(3.10.0) An operation of the nation the player serves, gathering at its muster town before it marches (<see cref="Warfare.LaunchOrMuster"/>):
/// everything its launch needs, the town it musters at, the game hour it leaves, and the people the player was asked to bring.</summary>
sealed class Muster
{
    public string Nation = "";
    public string Enemy = "";
    public string Town = "";          // the target (a table's placed town record)
    public string Faction = "";       // the faction whose row takes it (a siege), or whose army raids (a raid): what Launch takes
    public bool Retake;
    public OpKind Kind;
    public int Forces;
    public string Staging = "";       // the neutral town the war layer picked to strike from ("" none): the muster town then
    public string At = "";            // the muster town (record)
    public double Due;                // the game hour the army leaves
    public int Day;                   // the day it was called
    public bool Called;               // the player called it (Career > Call an assault)
    public bool InForce;              // the siege after a regroup, marching in force
    public int Need;                  // the player's people asked for
    public string Answers = "";       // (3.10.5) a strike on a second front: the nation of its common cause whose fight it answers
    public bool Defending;            // (3.10.5) that nation was besieged (else it marched on the same enemy)
}

/// <summary>(3.10.0) The Career page's Field orders (and the chronicle box's word on them): the musters, the ambush, the towns to lie in wait near.</summary>
sealed record FieldView(string Muster, string Sortie, IReadOnlyList<(string Town, string Label)> Targets, bool CanCallOff, string Duty)
{
    internal static readonly FieldView Empty = new("", "", [], false, "");
}

/// <summary>
/// (3.10.0) Musters (a Discord request, 2026-12-08: "it might be nice to have staging areas for raids, sieges etc. So you get a message that you have to
/// meet at point X for an assault on whatever it is you're gonna attack. Then the army leaves from there at a previously determined time. Possibly with
/// consequences for not showing up with sufficient manpower for a number of times."). When the nation the player serves marches (a siege; a raid when
/// the design's muster <c>raids</c>; an assault the player calls) and the player's nearest person on their feet could reach its muster town in time,
/// it summons the player instead of marching at once: the news and the game's message say where, when the army leaves and how many people the
/// player's rank must bring. The muster town is the neutral town the war layer picked to strike from, else the town of the nation's marching faction
/// nearest the target: the one the engine gathers a campaign's new squads at. At the hour, the player's people on their feet within the town are
/// counted (answered, short, or missed: merit; failing musters in a row brings a reprimand, then a dismissal), the army is launched as before, and
/// its squads not in the world are put around the muster town (<see cref="IWar.FormUp"/>), so it forms up there and marches from there with the
/// player. A muster whose march is no longer possible (a truce, the target changed hands, the muster town lost) is dismissed at once, without
/// blame. A player too far away is not summoned: the army marches at once, as before. Off with the setting "Musters before your nation's attacks",
/// or without a [muster] block in the facts (KUO Standalone's): then every march is as before. All state hashed and saved (wars block version 7).
/// </summary>
sealed partial class Warfare
{
    readonly List<Muster> musters = [];
    string missNation = "";                     // the nation the failures below were against (they start again with another)
    readonly List<int> missDays = [];           // the days of the musters failed since the last one answered
    int mustersCalled, mustersAnswered, mustersShort, mustersMissed, reprimands, dismissals;

    MusterRules? MusterR => facts.File.Muster;

    /// <summary>Whether the wars block carries the musters' and ambushes' part (version 7) and the hash counts it: with either block in the facts, or
    /// state from a save (a game loaded into facts without them keeps it until it is spent). Without (KUO Standalone's facts), byte for byte as 3.9.1.</summary>
    bool FieldOrdersSaved => MusterR is not null || facts.File.Sortie is not null || musters.Count > 0 || sortie is not null;
    internal IReadOnlyList<Muster> MustersNow => musters;
    internal int MustersAnswered => mustersAnswered;
    internal int MustersShort => mustersShort;
    internal int MustersMissed => mustersMissed;
    internal int Reprimands => reprimands;
    internal int Dismissals => dismissals;
    internal int MusterFailures => missDays.Count;

    /// <summary>Whether a nation has an operation under way or an army gathering at a muster: it starts no other.</summary>
    internal bool Busy(string nation) => assaults.Any(a => a.Nation == nation) || musters.Any(m => m.Nation == nation);

    bool MustersOn(Options o) => MusterR is not null && o.Musters && o.CareerOn;

    /// <summary>"day 41 at 18:00" (the chronicle's day: whole game days since its start).</summary>
    internal static string Clock(double hours) => $"day {(int)Math.Floor(hours / 24)} at {(int)Math.Floor(((hours % 24) + 24) % 24):00}:00";

    /// <summary>"on day 41 at 18:00".</summary>
    internal static string When(double hours) => "on " + Clock(hours);

    /// <summary>Launches an operation, or (the nation the player serves, the player within reach) musters it first. Null when it started or musters,
    /// else why not (as <see cref="Launch"/>).</summary>
    string? LaunchOrMuster(IWar g, string nation, string enemy, int site, string faction, bool retake, int day, OpKind kind, int forces, int staging,
        bool called = false, bool inForce = false, string answers = "", bool defending = false)
    {
        if (MusterPlan(g, nation, faction, kind, site, staging) is { } plan)
        {
            Summon(g, new Muster
            {
                Nation = nation, Enemy = enemy, Town = chronicle.Town(site)!.Town, Faction = faction, Retake = retake, Kind = kind, Forces = forces,
                Staging = staging >= 0 ? chronicle.Town(staging)?.Town ?? "" : "", At = chronicle.Town(plan.At)!.Town, Due = plan.Due, Day = day,
                Called = called, InForce = inForce, Need = plan.Need, Answers = answers, Defending = defending,
            }, plan.At, site);
            return null;
        }
        return Launch(g, nation, enemy, site, faction, retake, day, kind, forces, staging, called: called, inForce: inForce, answers: answers, defending: defending);
    }

    /// <summary>Whether this operation musters: where, when it leaves and the people asked; null when it marches at once (the setting, a nation the
    /// player does not serve or rules, a support, no muster town, or the player's people too far). (3.10.5) A strike on a second front for a nation of
    /// its common cause musters too (a Discord report, 2026-12-14: "Flotsam got attacked and HNO tried to distract their attackers by sieging another
    /// place ... I'm allied with HNO but didn't get called up even though I'm relatively close"): it marched at once and never summoned the player.</summary>
    (int At, double Due, int Need)? MusterPlan(IWar g, string nation, string faction, OpKind kind, int site, int staging)
    {
        var o = options();
        if (!MustersOn(o) || MusterR is not { } m || Career is not { } k || k.Served != nation || nation == Career.PlayerPower) return null;
        if (kind is OpKind.Support or OpKind.Relief || (kind == OpKind.Raid && !(m.Raids && o.MusterRaids))) return null;
        int at = staging >= 0 ? staging : MusterTown(g, nation, faction, site);
        if (at < 0 || chronicle.Town(at) is null) return null;
        double km = PartyKm(g, at);
        if (double.IsInfinity(km)) return null;
        double lead = Math.Max(0, m.SpareHours) + km / Math.Max(0.01, m.KmPerHour);
        double lo = Math.Max(0, m.LeadMinHours), hi = Math.Max(lo, m.LeadMaxHours);
        if (lead > hi) return null;
        return (at, Math.Ceiling(g.GameHours + Math.Clamp(lead, lo, hi)), m.NeedFor(k.RankIn(nation), kind == OpKind.Raid));
    }

    /// <summary>The town of the nation's marching faction (its war campaign's, which the engine gathers new squads at) nearest the target; else the
    /// nation's own town nearest it; -1 when it holds none.</summary>
    int MusterTown(IWar g, string nation, string faction, int site)
    {
        string? camp = CampaignFor(faction, nation)?.Faction;
        var target = XZ(g.SitePosition(site));
        (int Site, float D) best = (-1, float.MaxValue), any = (-1, float.MaxValue);
        foreach (int s in chronicle.Tracked)
        {
            if (s == site || HolderNation(g, s) != nation) continue;
            float d = Vector2.DistanceSquared(XZ(g.SitePosition(s)), target);
            if (d < any.D) any = (s, d);
            if (camp is not null && chronicle.HoldingNow(g, s).Faction == camp && d < best.D) best = (s, d);
        }
        return best.Site >= 0 ? best.Site : any.Site;
    }

    /// <summary>The km from the player's nearest person on their feet to a town's edge (0 inside it); infinity with nobody.</summary>
    double PartyKm(IWar g, int site)
    {
        var centre = XZ(g.SitePosition(site));
        double best = double.PositiveInfinity;
        foreach (var p in g.PlayerParty())
        {
            if (p.Carried || p.Down) continue;
            best = Math.Min(best, Vector2.Distance(new Vector2(p.X, p.Z), centre));
        }
        return double.IsInfinity(best) ? best : Math.Max(0, best - g.SiteRadius(site)) / 10000.0;
    }

    /// <summary>The player's people on their feet within <paramref name="share"/> of a town's radius (the ones a muster counts).</summary>
    int PeopleAt(IWar g, int site, double share)
    {
        var centre = XZ(g.SitePosition(site));
        double r = Math.Max(0.1, share) * g.SiteRadius(site), r2 = r * r;
        return g.PlayerParty().Count(p => !p.Carried && !p.Down && Vector2.DistanceSquared(new Vector2(p.X, p.Z), centre) <= r2);
    }

    static string People(int n) => n == 1 ? "1 of your people" : $"{n} of your people";

    string Aim(Muster mu, string target) => mu.Kind == OpKind.Raid ? $"to raid {target}" : mu.Retake ? $"to win back {target}" : $"to march on {target}";

    /// <summary>The summons: news (the box's Career tab), and the game's own message.</summary>
    void Summon(IWar g, Muster mu, int at, int site)
    {
        musters.Add(mu);
        mustersCalled++;
        string place = chronicle.Town(at)!.Name, target = chronicle.Town(site)!.Name, N = NationName(mu.Nation);
        int hours = (int)Math.Round(mu.Due - g.GameHours);
        string rank = Career!.RankName(mu.Nation);
        string held = $"held by {NationName(mu.Enemy)}";
        string leave = $"The army leaves {When(mu.Due)} (in {hours} {(hours == 1 ? "hour" : "hours")})";
        string cause = mu.Answers.Length == 0 ? "" : mu.Defending
            ? $" Answering the call of {Lower(NationName(mu.Answers))}, to draw its enemies away from them."
            : $" Striking together with {Lower(NationName(mu.Answers))}.";
        if (mu.Answers.Length > 0) cause += " A second front: come if you can, missing it costs you nothing.";
        chronicle.Tell(NewsKind.Career, (mu.Called
            ? $"At your call, {Lower(N)} gather at {place} {Aim(mu, target)}, {held}. {leave}: as a {rank}, be there with {People(mu.Need)} on their feet."
            : $"Muster: {N} gather at {place} {Aim(mu, target)}, {held}. {leave}: as a {rank}, you are to be there with {People(mu.Need)} on their feet.") + cause, at);
        g.PostMarch($"Muster: {N} gather at {place} {Aim(mu, target)}. Leaves {When(mu.Due)}; be there with {People(mu.Need)}.");
    }

    /// <summary>Why a muster's march is no longer possible, or null: a truce or no war, the target in other hands (or, a siege, no longer to be taken
    /// by them), the muster town lost (or, neutral ground, no longer welcoming them).</summary>
    string? MusterVoid(IWar g, Muster mu)
    {
        int war = WarIndex(mu.Nation, mu.Enemy);
        string enemy = Lower(NationName(mu.Enemy));
        if (war < 0 || Resting(war) || facts.File.Wars[war].Chance <= 0) return $"they are no longer at war with {enemy}";
        int site = chronicle.SiteOf(mu.Town), at = chronicle.SiteOf(mu.At);
        if (site < 0 || at < 0) return "the towns are gone from this world";
        string target = chronicle.Town(site)?.Name ?? mu.Town;
        if (HolderNation(g, site) != mu.Enemy) return $"{target} is no longer held by {enemy}";
        if (mu.Kind == OpKind.Siege)
        {
            if (Shielded(mu.Town)) return $"the people of {target} have just risen and stand together";     // (3.18.0)
            if (LastTownKept(g, mu.Enemy)) return $"{target} is the last town of {enemy}, and they will not give it up";
            if (mu.Retake ? !CanRetake(g, mu.Town, mu.Nation) : !ConquestsOf(mu.Town).Any(c => c.Nation == mu.Nation)) return $"{target} cannot be theirs now";
            if (ByStrength(options()) && takenOn.TryGetValue(mu.Town, out int taken) && chronicle.Day - taken < Math.Max(0, facts.File.WarRules.ConquestCooldownDays))
                return $"{target} was taken lately and is held in strength";
        }
        string place = chronicle.Town(at)?.Name ?? mu.At;
        if (mu.Staging.Length > 0)
        {
            if (!options().NeutralStaging) return "neutral staging is off";
            if (!CanUseNeutralTown(g, mu.Nation, at)) return $"{place} no longer lets their army gather there";
        }
        else if (HolderNation(g, at) != mu.Nation) return $"they no longer hold {place}";
        return null;
    }

    /// <summary>Every political hour: a muster whose march is no longer possible is dismissed (no blame); with the setting off, every muster leaves now
    /// (unjudged).</summary>
    void MusterHourly(IWar g, Options o)
    {
        if (musters.Count == 0) return;
        foreach (var mu in musters.ToList())
        {
            if (!MustersOn(o)) { mu.Due = Math.Min(mu.Due, g.GameHours); continue; }
            if (MusterVoid(g, mu) is { } why) Dismiss(g, mu, why);
        }
    }

    void Dismiss(IWar g, Muster mu, string why)
    {
        musters.Remove(mu);
        nextAssaultDay[mu.Nation] = Math.Max(nextAssaultDay.GetValueOrDefault(mu.Nation), chronicle.Day + 1);
        if (mu.InForce && WarIndex(mu.Nation, mu.Enemy) is >= 0 and var war) regrouped.Add($"{war}|{mu.Nation}");     // its march in force is not spent
        if (mu.Called) lastCall = -100000;      // a call that could not march does not count towards its wait
        int at = chronicle.SiteOf(mu.At);
        chronicle.Tell(NewsKind.Career, $"{NationName(mu.Nation)} dismiss the muster at {chronicle.Town(at)?.Name ?? mu.At}: {why}.", at);
    }

    /// <summary>Every look of the tick (the war managers made): the musters whose hour has come leave.</summary>
    internal void FieldOrders(IWar g)
    {
        if (musters.Count > 0 && g.WarsReady)
            foreach (var mu in musters.ToList())
                if (g.GameHours >= mu.Due) Depart(g, mu);
        if (sortie is not null) SortieWatch(g);
    }

    /// <summary>The hour has come: the march checked once more, the player's people counted, the army launched and formed up at the muster town.</summary>
    void Depart(IWar g, Muster mu)
    {
        if (MusterVoid(g, mu) is { } why)
        {
            Dismiss(g, mu, why);
            return;
        }
        musters.Remove(mu);
        int site = chronicle.SiteOf(mu.Town), at = chronicle.SiteOf(mu.At);
        string place = chronicle.Town(at)?.Name ?? mu.At, target = chronicle.Town(site)?.Name ?? mu.Town;
        int staging = mu.Staging.Length > 0 ? chronicle.SiteOf(mu.Staging) : -1;
        if (Launch(g, mu.Nation, mu.Enemy, site, mu.Faction, mu.Retake, chronicle.Day, mu.Kind, mu.Forces, staging, called: mu.Called, inForce: mu.InForce,
                answers: mu.Answers, defending: mu.Defending) is { } fail)
        {
            if (mu.InForce && WarIndex(mu.Nation, mu.Enemy) is >= 0 and var war) regrouped.Add($"{war}|{mu.Nation}");
            if (mu.Called) lastCall = -100000;
            chronicle.Tell(NewsKind.Career, $"{NationName(mu.Nation)} cannot march from {place} on {target}: {fail}.", at);
            return;
        }
        if (mu.Answers.Length > 0) strikes++;     // (3.10.5) a second front that mustered counts when it marches
        Judge(g, mu, at, place);
        if (assaults.LastOrDefault(a => a.Nation == mu.Nation && a.Town == mu.Town && a.Kind == mu.Kind) is { } op)
        {
            int moved = g.FormUp(op.Faction, op.Id, at);
            if (moved > 0) KuoLivingWorldMod.Context?.Log($"war: {moved} squad(s) of {NationName(mu.Nation)} formed up at {place} for {target}");
        }
    }

    /// <summary>The player's people at the muster, counted when the army leaves (only while the player serves its nation and the setting is on): answered,
    /// short or missed, with their merit; failures in a row bring a reprimand, then a dismissal.</summary>
    void Judge(IWar g, Muster mu, int at, string place)
    {
        if (!MustersOn(options()) || MusterR is not { } m || Career is not { } k || k.Served != mu.Nation || at < 0) return;
        int day = chronicle.Day;
        if (missNation != mu.Nation) { missNation = mu.Nation; missDays.Clear(); }
        missDays.RemoveAll(d => day - d > Math.Max(0, m.ForgetDays));
        int men = PeopleAt(g, at, m.RadiusShare);
        if (men >= mu.Need)
        {
            mustersAnswered++;
            missDays.Clear();
            k.Earn(g, mu.Nation, m.MeritAnswered, $"for answering the muster at {place} with {People(men)}");
            return;
        }
        if (mu.Answers.Length > 0)
        {
            // A second front for a friend's cause is the player's choice (a player asked for it, 2026-12-15): no merit lost, not a failed muster.
            chronicle.Tell(NewsKind.Career, $"The army marched from {place} without you{(men > 0 ? $" ({men} of the {mu.Need} people)" : "")}. A second front: nobody holds it against you.", at);
            return;
        }
        missDays.Add(day);
        if (men > 0)
        {
            mustersShort++;
            k.Earn(g, mu.Nation, m.MeritShort, $"for coming to the muster at {place} with {men} of the {mu.Need} people a {k.RankName(mu.Nation)} must bring");
        }
        else
        {
            mustersMissed++;
            k.Earn(g, mu.Nation, m.MeritMissed, $"for missing the muster at {place}");
        }
        int failed = missDays.Count;
        if (m.DismissAfter > 0 && failed >= m.DismissAfter)
        {
            dismissals++;
            missDays.Clear();
            k.Dismiss(g, mu.Nation, $"for failing {failed} musters in a row");
            return;
        }
        if (m.ReprimandAfter > 0 && failed >= m.ReprimandAfter)
        {
            reprimands++;
            k.Earn(g, mu.Nation, m.MeritReprimand, $"for failing {failed} musters in a row: your commanders reprimand you");
            if (m.RelationReprimand > 0 && facts.NationsByKey.TryGetValue(mu.Nation, out var n) && n.LeadFaction.Length > 0)
                g.AddPlayerRelation(n.LeadFaction, (float)-m.RelationReprimand);
        }
        string next = m.ReprimandAfter > 0 && failed < m.ReprimandAfter ? $" {m.ReprimandAfter - failed} more and your commanders reprimand you"
            : m.DismissAfter > 0 ? $" {m.DismissAfter - failed} more and they dismiss you from their service" : "";
        chronicle.Tell(NewsKind.Career, $"That is {failed} {(failed == 1 ? "muster" : "musters")} of {Lower(NationName(mu.Nation))} failed in a row.{(next.Length > 0 ? next + "." : "")}" +
            " Answering one sets it right.", at);
    }

    /// <summary>The Wars page's lines of the armies gathering (under Active attacks).</summary>
    void MusterLines(List<string> list)
    {
        foreach (var mu in musters)
        {
            string place = facts.TownsByRecord.GetValueOrDefault(mu.At)?.Name ?? mu.At, target = facts.TownsByRecord.GetValueOrDefault(mu.Town)?.Name ?? mu.Town;
            list.Add($"{OperationLabel(mu.Kind)} gathering at {place} for {target}: {NationName(mu.Nation)} (leaves {When(mu.Due)}; you are summoned with {People(mu.Need)})");
        }
    }

    /// <summary>The Career page's Field orders: the summons now, what the player's rank must bring, and the musters answered and failed.</summary>
    internal string MusterView(IWar g)
    {
        var o = options();
        if (MusterR is not { } m) return "";
        if (!o.Wars) return "None: the wars are off (setting).";
        if (!MustersOn(o)) return "Off (setting \"Musters before your nation's attacks\"): your nation's armies march at once and summon no one.";
        if (Career is not { } k || k.Served.Length == 0) return "Serve a nation, and it summons you before it marches.";
        if (k.Served == Career.PlayerPower) return "You rule your own power: its armies need no summons from anyone.";
        var parts = new List<string>();
        foreach (var mu in musters.Where(x => x.Nation == k.Served))
        {
            string place = facts.TownsByRecord.GetValueOrDefault(mu.At)?.Name ?? mu.At, target = facts.TownsByRecord.GetValueOrDefault(mu.Town)?.Name ?? mu.Town;
            int at = chronicle.SiteOf(mu.At);
            int here = at >= 0 ? PeopleAt(g, at, m.RadiusShare) : 0;
            int hours = (int)Math.Max(0, Math.Ceiling(mu.Due - g.GameHours));
            parts.Add($"SUMMONED: {Lower(NationName(mu.Nation))} gather at {place} {Aim(mu, target)} and leave {When(mu.Due)} (in {hours} {(hours == 1 ? "hour" : "hours")}). " +
                      $"Be there with {People(mu.Need)} on their feet: {here} {(here == 1 ? "is" : "are")} there now.");
        }
        int rank = k.RankIn(k.Served);
        string N = Lower(NationName(k.Served));
        if (parts.Count == 0)
            parts.Add($"No muster now. When {N} march and your people could reach their muster town within {m.LeadMaxHours:0} hours (about " +
                      $"{Math.Max(0, (m.LeadMaxHours - m.SpareHours) * m.KmPerHour):0} km), they summon you (news and a message).");
        parts.Add($"As a {k.RankName(k.Served)} you bring {People(m.NeedFor(rank, false))} to a siege's muster{(m.Raids && o.MusterRaids ? $", {m.NeedFor(rank, true)} to a raid's" : "")}. " +
                  $"Answered: +{m.MeritAnswered} merit; too few: {m.MeritShort}; nobody: {m.MeritMissed} (a second front for a friend: nothing lost)." +
                  (m.ReprimandAfter > 0 ? $" {m.ReprimandAfter} failed in a row: a reprimand ({m.MeritReprimand} merit)" : "") +
                  (m.DismissAfter > 0 ? $"; {m.DismissAfter}: they dismiss you." : "."));
        parts.Add($"Your musters: {mustersAnswered} answered, {mustersShort} short, {mustersMissed} missed" +
                  (missNation == k.Served && missDays.Count > 0 ? $"; {missDays.Count} failed in a row now." : "."));
        return string.Join(" ", parts);
    }

    /// <summary>The Career page's Field orders, made when the war view is published.</summary>
    internal FieldView Field(IWar g)
    {
        if (MusterR is null && SortieR is null) return FieldView.Empty;
        var (sortieText, targets, callOff) = SortieView(g);
        return new FieldView(MusterView(g), sortieText, targets, callOff, Duty(g));
    }

    /// <summary>A key that changes every game hour while a muster or an ambush is under way (the Field orders' clocks and counts), else -1.</summary>
    internal int FieldKey(IWar g) => musters.Count > 0 || sortie is not null ? (int)Math.Floor(g.GameHours) : -1;

    /// <summary>The chronicle box's word on the summons now (the Career tab's status), "" without one.</summary>
    internal string Duty(IWar g)
    {
        var parts = new List<string>();
        if (Career is { Served.Length: > 0 } k)
            foreach (var mu in musters.Where(x => x.Nation == k.Served))
                parts.Add($"Muster at {facts.TownsByRecord.GetValueOrDefault(mu.At)?.Name ?? mu.At} {When(mu.Due)}, bring {mu.Need}");
        if (SortieDuty(g) is { Length: > 0 } s) parts.Add(s);
        return string.Join("; ", parts);
    }

    // ---------------------------------------------------------------- hash, save (wars block version 7; version 8: the second fronts' causes)

    void MusterHash(ref StateHasher h)
    {
        h.Add(musters.Count);
        foreach (var mu in musters)
        {
            h.Add(Rng.StableHash(mu.Nation)); h.Add(Rng.StableHash(mu.Enemy)); h.Add(Rng.StableHash(mu.Town)); h.Add(Rng.StableHash(mu.Faction));
            h.Add(mu.Retake); h.Add((int)mu.Kind); h.Add(mu.Forces); h.Add(Rng.StableHash(mu.Staging)); h.Add(Rng.StableHash(mu.At)); h.Add(mu.Due);
            h.Add(mu.Day); h.Add(mu.Called); h.Add(mu.InForce); h.Add(mu.Need); h.Add(Rng.StableHash(mu.Answers)); h.Add(mu.Defending);
        }
        h.Add(Rng.StableHash(missNation));
        h.Add(missDays.Count);
        foreach (int d in missDays) h.Add(d);
        h.Add(mustersCalled); h.Add(mustersAnswered); h.Add(mustersShort); h.Add(mustersMissed); h.Add(reprimands); h.Add(dismissals);
    }

    void MusterWrite(BinaryWriter w)
    {
        w.Write(musters.Count);
        foreach (var mu in musters)
        {
            w.Write(mu.Nation); w.Write(mu.Enemy); w.Write(mu.Town); w.Write(mu.Faction); w.Write(mu.Retake); w.Write((byte)mu.Kind); w.Write(mu.Forces);
            w.Write(mu.Staging); w.Write(mu.At); w.Write(mu.Due); w.Write(mu.Day); w.Write(mu.Called); w.Write(mu.InForce); w.Write(mu.Need);
        }
        w.Write(missNation);
        w.Write(missDays.Count);
        foreach (int d in missDays) w.Write(d);
        w.Write(mustersCalled); w.Write(mustersAnswered); w.Write(mustersShort); w.Write(mustersMissed); w.Write(reprimands); w.Write(dismissals);
    }

    /// <summary>The version 7 musters block; older blocks start it empty.</summary>
    void MusterRead(BinaryReader r, int v)
    {
        musters.Clear();
        missNation = "";
        missDays.Clear();
        mustersCalled = mustersAnswered = mustersShort = mustersMissed = reprimands = dismissals = 0;
        if (v < 7) return;
        for (int n = r.ReadInt32(); n > 0; n--)
            musters.Add(new Muster
            {
                Nation = r.ReadString(), Enemy = r.ReadString(), Town = r.ReadString(), Faction = r.ReadString(), Retake = r.ReadBoolean(), Kind = (OpKind)r.ReadByte(),
                Forces = r.ReadInt32(), Staging = r.ReadString(), At = r.ReadString(), Due = r.ReadDouble(), Day = r.ReadInt32(), Called = r.ReadBoolean(),
                InForce = r.ReadBoolean(), Need = r.ReadInt32(),
            });
        missNation = r.ReadString();
        for (int n = r.ReadInt32(); n > 0; n--) missDays.Add(r.ReadInt32());
        mustersCalled = r.ReadInt32(); mustersAnswered = r.ReadInt32(); mustersShort = r.ReadInt32(); mustersMissed = r.ReadInt32(); reprimands = r.ReadInt32();
        dismissals = r.ReadInt32();
    }

    /// <summary>(3.10.5, version 8) The cause each muster answers (a second front), after the musters and ambushes.</summary>
    void MusterCauseWrite(BinaryWriter w)
    {
        w.Write(musters.Count);
        foreach (var mu in musters) { w.Write(mu.Answers); w.Write(mu.Defending); }
    }

    /// <summary>The version 8 part; older blocks leave every muster answering no one (as it was).</summary>
    void MusterCauseRead(BinaryReader r, int v)
    {
        if (v < 8) return;
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            string answers = r.ReadString();
            bool defending = r.ReadBoolean();
            if (i < musters.Count) { musters[i].Answers = answers; musters[i].Defending = defending; }
        }
    }
}
