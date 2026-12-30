namespace KuoLivingWorld;

/// <summary>(1.2.0) The Career page's acts: the tick's serial step hands them to the war layer (the window never touches the world).</summary>
public sealed record CallAssaultCommand(string Town) : SimCommand;
public sealed record RecruitCommand(int Men) : SimCommand;
public sealed record ArmCommand() : SimCommand;
public sealed record AllianceCommand(string Partner) : SimCommand;

/// <summary>(1.2.0) One side of a war as the political day saw it: its posture and every part of the strength ratio it came from, so a change of
/// posture is news with what changed it. <see cref="Ratio"/> is the war layer's own (<see cref="Warfare.Ratio"/>). (1.3.0) <see cref="Hand"/> and
/// <see cref="EnemyHand"/>: the part of <see cref="Loss"/> and <see cref="EnemyLoss"/> the player's blows made.</summary>
readonly record struct SideLook(Posture Posture, double Men, double Loss, double Recruits, double Prowess, double Ally,
    double EnemyMen, double EnemyLoss, double EnemyRecruits, double EnemyProwess, double EnemyAlly, double Hand = 0, double EnemyHand = 0)
{
    double Own => Math.Max(0, Men - Loss + Recruits) * Prowess + Ally;
    double Enemy => Math.Max(0, EnemyMen - EnemyLoss + EnemyRecruits) * EnemyProwess + EnemyAlly;
    internal double Ratio => Own / Math.Max(1, Enemy);
}

/// <summary>(1.2.0) An alliance the player brokered: two nations against their common enemies, until a day; the engine relations it raised between
/// their factions (to put back when it ends).</summary>
sealed class Alliance
{
    public string A = "", B = "";
    public int Since, Until;
    public readonly List<(string From, string To, float Before)> Raised = [];
}

/// <summary>(1.2.0) What the Career page offers now (an immutable copy the tick publishes): the call, the war chest, the alliances; each with a
/// status line that says what is possible or why not.</summary>
sealed record HandView(string Call, IReadOnlyList<(string Town, string Label)> Targets, string Chest, IReadOnlyList<(int Men, string Label)> Offers,
    string Arms, string Allies, IReadOnlyList<(string Partner, string Label)> Partners,
    string Friends = "", IReadOnlyList<(string Nation, int Men, string Label)>? FriendOffers = null)
{
    internal static readonly HandView Empty = new("", [], "", [], "", "", []);
}

/// <summary>(1.2.0) A town the served nation could storm now at the player's call.</summary>
readonly record struct CallTarget(int Site, string Town, string Enemy, string Faction, bool Retake, float D, int Staging);

/// <summary>
/// The player's hand in the war (1.2.0, development/players-hand-in-war-handoff.md in the overhaul's notes). Capability still decides the war; the
/// player changes its inputs, and what the player makes possible is decided by the real fight with the player there. Six parts, each with its
/// setting (off: it does nothing): news of a side's change of posture with its cause; an assault the player calls (from Sergeant, the posture and odds
/// gates waived for it); recruits and arms the player pays for; alliances the player brokers (from Commander: each ally counts a share of the other's
/// strength against a common enemy, and joins its sieges); recruits from deeds (freed slaves, freed captives, jailed enemy leaders) and a reinforced
/// main town while a nation's recruits are many; and the strong side turning on an enemy that rises. All state hashed and saved (wars block version 3).
/// </summary>
sealed partial class Warfare
{
    readonly SortedDictionary<string, SideLook> looks = new(StringComparer.Ordinal);                  // "<war>|<nation>" -> yesterday's look
    readonly SortedDictionary<string, double> recruits = new(StringComparer.Ordinal);                 // nation -> recruits in its ranks
    readonly SortedDictionary<string, int> armedUntil = new(StringComparer.Ordinal);                  // nation -> last day of the arms paid for
    readonly List<Alliance> alliances = [];
    readonly SortedDictionary<string, (string Enemy, int Until)> focus = new(StringComparer.Ordinal); // nation -> the rising enemy it turned on
    readonly SortedSet<ulong> counted = [];                                                           // people whose deed was counted (once each)
    readonly SortedDictionary<ulong, string> captives = [];                                           // people seen held captive -> the nation holding them
    int lastCall = -100000;
    int calls, callsWon, joints, shifts, rallied;
    long recruitsBought, spent;

    /// <summary>The relation pairs this session's alliances raised, with their values before (the engine keeps one relation table per session and a
    /// load rewrites only the pairs its save lists): another world's first hour puts back those it does not hold itself.</summary>
    static readonly Dictionary<(string, string), float> SessionRaised = [];

    InfluenceRules I => facts.File.Influence;
    internal IReadOnlyList<Alliance> AlliancesNow => alliances;
    internal int Calls => calls;
    internal int CallsWon => callsWon;
    internal int Joints => joints;
    internal int Shifts => shifts;
    internal int Rallied => rallied;
    internal double RecruitsIn(string nation) => recruits.GetValueOrDefault(nation);
    internal string? Focus(string nation) => focus.TryGetValue(nation, out var f) ? f.Enemy : null;
    internal bool Counted(ulong key) => counted.Contains(key);

    static string Pos(string name) => name.EndsWith('s') ? name + "'" : name + "'s";

    // ---------------------------------------------------------------- strength pieces (read by War.cs)

    /// <summary>Recruits in a nation's ranks (while one of the parts that make them is on).</summary>
    internal double RecruitsOf(string nation, Options o) => o.RecruitsCount ? recruits.GetValueOrDefault(nation) : 0;

    /// <summary>The prowess the arms the player paid for add, while they last.</summary>
    double ArmsOf(string nation, Options o) => o.WarChest && armedUntil.TryGetValue(nation, out int until) && until >= chronicle.Day ? Math.Max(0, I.ArmsBonus) : 0;

    IEnumerable<string> AlliesOf(string nation) =>
        alliances.Where(a => a.A == nation || a.B == nation).Select(a => a.A == nation ? a.B : a.A).Distinct().Order(StringComparer.Ordinal);

    bool AtWarNow(string a, string b)
    {
        int w = WarIndex(a, b);
        return w >= 0 && !Resting(w) && facts.File.Wars[w].Chance > 0;
    }

    /// <summary>The share of its allies' strength a nation counts against one enemy: allies at war with that enemy now (no truce); (3.9.0) and the
    /// nations bound to it by a pact of a common cause against that enemy (aid share each; one that is also an ally the player brokered counts once,
    /// as an ally).</summary>
    double AllyPart(IPolitics g, string nation, string enemy, Options o)
    {
        if (!ByStrength(o)) return 0;
        double sum = 0, pactSum = 0;
        var counted = new HashSet<string>(StringComparer.Ordinal);
        if (o.Alliances && alliances.Count > 0)
            foreach (var ally in AlliesOf(nation))
                if (ally != enemy && AtWarNow(ally, enemy) && counted.Add(ally)) sum += Strength(g, ally, o);
        if (o.CommonCause && pacts.Count > 0)
            foreach (var fellow in PactPartners(nation, enemy))
                if (fellow != enemy && AtWarNow(fellow, enemy) && counted.Add(fellow)) pactSum += Strength(g, fellow, o);
        return Math.Max(0, I.AllyShare) * sum + Math.Max(0, Aid.Share) * pactSum;
    }

    /// <summary>The Wars page's note after a nation's strength: recruits, arms, allies.</summary>
    string StrengthNote(IPolitics g, string nation, string enemy, Options o)
    {
        var parts = new List<string>();
        double r = RecruitsOf(nation, o);
        if (r >= 0.5) parts.Add($"{r:0} recruits");
        if (ArmsOf(nation, o) > 0) parts.Add($"armed until day {armedUntil[nation]}");
        double ally = AllyPart(g, nation, enemy, o);
        if (ally >= 0.5) parts.Add($"{ally:0} from its allies");
        double hand = HandLossOf(nation);            // (1.3.0) the part of its losses your blows made (healing as the rest)
        if (hand >= 0.5) parts.Add($"{hand:0} lost to your blows");
        return parts.Count == 0 ? "" : $" ({string.Join(", ", parts)})";
    }

    // ---------------------------------------------------------------- the hour and the day

    void HandHourly(IWar g, Options o)
    {
        if (!o.Deeds || facts.File.Deeds.Count == 0) return;
        NoteCaptives(g);
        CountDeeds(g);
    }

    void HandDaily(IWar g, int day, Options o)
    {
        // recruits fade, the arms paid for run out
        foreach (var n in recruits.Keys.ToList())
        {
            double v = recruits[n] * (1 - Math.Clamp(I.RecruitDecay, 0, 1));
            if (v < 0.5) recruits.Remove(n);
            else recruits[n] = v;
        }
        foreach (var (n, until) in armedUntil.Where(x => x.Value < day).ToList())
        {
            armedUntil.Remove(n);
            if (o.WarChest) chronicle.Tell(NewsKind.War, $"The arms paid for {Lower(NationName(n))} are worn out: they fight as before.");
        }
        EndAlliances(g, day, o);
        AidDaily(g, day, o);     // (3.9.0) common causes: pacts end, pressed nations call
        foreach (var k in focus.Where(x => x.Value.Until < day).Select(x => x.Key).ToList()) focus.Remove(k);
        Reinforce(g, o);
        Turns(g, day, o);
    }

    // ---------------------------------------------------------------- part 1: the war's turns (and the strong side's answer)

    SideLook LookOf(IPolitics g, string n, string e, Options o) => new(PostureOf(g, n, e, o), Men(g, n), LossOf(n), RecruitsOf(n, o), Prowess(n, o),
        AllyPart(g, n, e, o), Men(g, e), LossOf(e), RecruitsOf(e, o), Prowess(e, o), AllyPart(g, e, n, o), HandLossOf(n), HandLossOf(e));

    /// <summary>The first look of a world (its first political hour: a new game or a load): every side at war with no look saved is taken as it is,
    /// so what the player changes in the world's first day is news at its first political day. Looks a save brings are kept.</summary>
    void SeedLooks(IWar g, Options o)
    {
        if (!ByStrength(o) || !o.PostureNews) return;
        for (int i = 0; i < facts.File.Wars.Count; i++)
        {
            var w = facts.File.Wars[i];
            if (Resting(i) || w.Chance <= 0) continue;
            foreach (var n in new[] { w.A, w.B })
                if (!looks.ContainsKey($"{i}|{n}")) looks[$"{i}|{n}"] = LookOf(g, n, Other(w, n), o);
        }
    }

    /// <summary>Each political day, every side of every war at war compared with yesterday's: a new posture is news, with what changed it. The first
    /// look of a world (taken at its first political hour) or of a side just out of a truce is the baseline: no news.</summary>
    void Turns(IWar g, int day, Options o)
    {
        if (!ByStrength(o) || !o.PostureNews) { looks.Clear(); return; }
        for (int i = 0; i < facts.File.Wars.Count; i++)
        {
            var w = facts.File.Wars[i];
            foreach (var n in new[] { w.A, w.B })
            {
                string key = $"{i}|{n}";
                if (Resting(i) || w.Chance <= 0) { looks.Remove(key); continue; }
                string e = Other(w, n);
                var now = LookOf(g, n, e, o);
                if (!looks.TryGetValue(key, out var was)) { looks[key] = now; continue; }
                looks[key] = now;
                if (now.Posture == was.Posture) continue;
                shifts++;
                bool rise = now.Posture < was.Posture;
                chronicle.Tell(NewsKind.War, TurnNews(n, e, was, now, rise));
                if (rise) Answer(g, e, n, day, o);
            }
        }
    }

    /// <summary>The part of the ratio whose change moved it furthest the way the posture went: (the side's own part?, which part); "" when none did.
    /// (1.3.0) The losses are two parts: those the player's blows made ("hand") and the rest ("losses"); with no blows, as in 1.2.0.</summary>
    internal static (bool Own, string What) Cause(SideLook was, SideLook now, bool rise)
    {
        double r = now.Ratio, best = 0;
        (bool, string) cause = (true, "");
        double hand = now.Hand - was.Hand, enemyHand = now.EnemyHand - was.EnemyHand;
        foreach (var (own, what, alt) in new (bool, string, SideLook)[]
        {
            (true, "recruits", now with { Recruits = was.Recruits }), (true, "allies", now with { Ally = was.Ally }),
            (true, "arms", now with { Prowess = was.Prowess }), (true, "towns", now with { Men = was.Men }),
            (true, "losses", now with { Loss = was.Loss + hand }), (true, "hand", now with { Loss = now.Loss - hand }),
            (false, "recruits", now with { EnemyRecruits = was.EnemyRecruits }), (false, "allies", now with { EnemyAlly = was.EnemyAlly }),
            (false, "arms", now with { EnemyProwess = was.EnemyProwess }), (false, "towns", now with { EnemyMen = was.EnemyMen }),
            (false, "losses", now with { EnemyLoss = was.EnemyLoss + enemyHand }), (false, "hand", now with { EnemyLoss = now.EnemyLoss - enemyHand }),
        })
        {
            double effect = (r - alt.Ratio) * (rise ? 1 : -1);
            if (effect > best + 1e-9) { best = effect; cause = (own, what); }
        }
        return cause;
    }

    /// <summary>(2.1.0) Whether nation n can ever storm a town of enemy e: it has a conquest row for a town e owns.</summary>
    internal bool Storms(string n, string e) => facts.File.Conquests.Any(c => c.Nation == n && OwnNation(c.Town) == e);

    string TurnNews(string n, string e, SideLook was, SideLook now, bool rise)
    {
        string N = Lower(NationName(n)), E = Lower(NationName(e));
        var (own, what) = Cause(was, now, rise);
        string why = (own, what, rise) switch
        {
            (true, "recruits", true) => "Swelled by new recruits",
            (true, "recruits", false) => "With their new recruits gone",
            (true, "allies", true) => "With allies at their side",
            (true, "allies", false) => "Without their allies",
            (true, "arms", true) => "Newly armed",
            (true, "arms", false) => "With the arms they were given worn out",
            (true, "towns", true) => "Strengthened by the towns they have won",
            (true, "towns", false) => "Weakened by the towns they have lost",
            (true, "losses", true) => "Recovered from their losses",
            (true, "losses", false) => "Bled by their losses",
            (true, "hand", true) => "Recovered from their losses",
            (true, "hand", false) => "Bled by the men you have cut down",
            (false, "recruits", true) => $"With the new recruits of {E} gone",
            (false, "recruits", false) => $"With {E} swelled by new recruits",
            (false, "allies", true) => $"With the allies of {E} gone",
            (false, "allies", false) => $"With {E} joined by allies",
            (false, "arms", true) => $"With the new arms of {E} worn out",
            (false, "arms", false) => $"With {E} newly armed",
            (false, "towns", true) => $"With {E} weakened by the towns they have lost",
            (false, "towns", false) => $"With {E} strengthened by the towns they have won",
            (false, "losses", true) => $"With {E} bled by their losses",
            (false, "losses", false) => $"With {E} recovered from their losses",
            (false, "hand", true) => $"With {E} bled by the men you have cut down",
            (false, "hand", false) => $"With {E} recovered from their losses",
            _ => rise ? "Grown stronger" : "Grown weaker",
        };
        // (2.1.0) A nation with no conquest row against this enemy never storms its towns (it only raids them), so its news says raids.
        bool storms = Storms(n, e);
        string what2 = now.Posture switch
        {
            Posture.Offensive when storms => $"now storm {Pos(E)} towns",
            Posture.Offensive => $"now raid {Pos(E)} towns in force",
            Posture.Raiding when rise => $"now raid {Pos(E)} towns",
            Posture.Raiding when storms => $"can no longer storm {Pos(E)} towns",
            Posture.Raiding => $"fall back to smaller raids on {Pos(E)} towns",
            _ => $"are reduced to ambushes on {Pos(E)} roads",
        };
        return $"{why}, {N} {what2}.";
    }

    /// <summary>The strong side answers an enemy that rises: a nation strong enough to storm that enemy's towns marches on it first for focus_days.</summary>
    void Answer(IWar g, string strong, string rising, int day, Options o)
    {
        if (!o.StrongReact || !facts.NationsByKey.ContainsKey(strong) || !AtWarNow(strong, rising)) return;
        if (PostureOf(g, strong, rising, o) != Posture.Offensive) return;
        bool already = focus.TryGetValue(strong, out var f) && f.Enemy == rising;
        focus[strong] = (rising, day + Math.Max(1, I.FocusDays));
        if (!already)
            chronicle.Tell(NewsKind.War, $"Alarmed by the rise of {Lower(NationName(rising))}, {Lower(NationName(strong))} turn their armies on them.");
    }

    /// <summary>The enemy a nation has turned on (its march picks that enemy's towns first), or null.</summary>
    string? FocusOf(string nation, int day, Options o) =>
        o.StrongReact && focus.TryGetValue(nation, out var f) && f.Until >= day && AtWarNow(nation, f.Enemy) ? f.Enemy : null;

    // ---------------------------------------------------------------- part 2: the assault the player calls

    /// <summary>Whether the player may call an assault now, and why not.</summary>
    internal (bool Ok, string Why) CallState(IWar g, Options o)
    {
        string n = Career?.Served ?? "";
        if (!o.Wars) return (false, "the wars are off (setting)");
        if (!o.CareerOn || !o.CallAssaults) return (false, "calling assaults is off (setting)");
        if (n.Length == 0 || Career is null) return (false, "you serve no nation");
        var ranks = facts.File.Career.RankList();
        int need = Math.Clamp(I.CallRank, 0, ranks.Count - 1);
        if (Career.RankIn(n) < need) return (false, Career.NeedRank(n, need, "call one"));
        if (assaults.FirstOrDefault(a => a.Called) is { } on) return (false, $"the assault you called on {facts.TownsByRecord.GetValueOrDefault(on.Town)?.Name ?? on.Town} is under way");
        // (3.10.0) one you called that is still gathering at its muster town
        if (musters.FirstOrDefault(m => m.Called) is { } gathering)
            return (false, $"the assault you called on {facts.TownsByRecord.GetValueOrDefault(gathering.Town)?.Name ?? gathering.Town} is gathering at its muster");
        int next = lastCall + Math.Max(0, I.CallCooldownDays);
        if (chronicle.Day < next) return (false, $"you may call the next one on day {next}");
        return (true, "");
    }

    /// <summary>The towns the served nation could storm now: held by an enemy it is at war with (no truce), a conquest row of the nation in the town's
    /// table or a town of its own; not a town held after a taking (8 days), not one under siege already. Nearest first.</summary>
    internal List<CallTarget> CallTargets(IWar g, string nation)
    {
        var list = new List<CallTarget>();
        if (!facts.NationsByKey.ContainsKey(nation)) return list;
        var origins = Origins(g, nation);
        if (origins.Count == 0) return list;
        foreach (var (i, w) in WarsOf(nation))
        {
            if (Resting(i) || w.Chance <= 0) continue;
            string enemy = Other(w, nation);
            if (LastTownKept(g, enemy)) continue;
            foreach (int s in chronicle.Tracked)
            {
                if (chronicle.Town(s) is not { } town || HolderNation(g, s) != enemy || !CanTarget(nation, enemy, town)) continue;
                string? faction = null;
                bool retake = false;
                if (OwnNation(town.Town) == nation)
                {
                    if (!CanRetake(g, town.Town, nation)) continue;
                    faction = town.Faction;
                    retake = true;
                }
                else if (ConquestsOf(town.Town).FirstOrDefault(c => c.Nation == nation) is { } c) faction = c.Faction;
                if (faction is null) continue;
                if (takenOn.TryGetValue(town.Town, out int taken) && chronicle.Day - taken < Math.Max(0, facts.File.WarRules.ConquestCooldownDays)) continue;
                if (Shielded(town.Town) || NotStormed(town.Town, options())) continue;          // (3.18.0; 3.25.0 Rebirth)
                if (assaults.Any(a => a.Town == town.Town && a.Kind is not (OpKind.Raid or OpKind.Relief))) continue;
                if (musters.Any(m => m.Town == town.Town && m.Kind != OpKind.Raid)) continue;     // (3.10.0) a siege gathering for it already
                var (d, staging) = Nearest(origins, XZ(g.SitePosition(s)));
                list.Add(new CallTarget(s, town.Town, enemy, faction, retake, d, staging));
            }
        }
        list.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : string.CompareOrdinal(a.Town, b.Town));
        return list;
    }

    /// <summary>A call from the Career page: the served nation's own army marches on the town, the posture and odds gates waived for this assault.</summary>
    internal void Call(IWar g, string town)
    {
        var o = options();
        var (ok, why) = CallState(g, o);
        string name = facts.TownsByRecord.GetValueOrDefault(town)?.Name ?? town;
        if (!ok) { chronicle.Tell(NewsKind.Career, $"You cannot call an assault: {why}."); return; }
        string n = Career!.Served;
        var hit = CallTargets(g, n).Where(t => t.Town == town).ToList();
        if (hit.Count == 0) { chronicle.Tell(NewsKind.Career, $"{NationName(n)} cannot storm {name} now."); return; }
        var t = hit[0];
        // (3.10.0) a call is mustered like any march of the nation you serve, when your people can get to its muster town in time
        if (LaunchOrMuster(g, n, t.Enemy, t.Site, t.Faction, t.Retake, chronicle.Day, OpKind.Siege, Army(g, n, o), t.Staging, called: true) is { } fail)
        {
            chronicle.Tell(NewsKind.Career, $"{NationName(n)} cannot answer your call to march on {name}: {fail}.", t.Site);
            return;
        }
        lastCall = chronicle.Day;
        calls++;
    }

    // ---------------------------------------------------------------- part 3: the war chest

    internal (bool Ok, string Why) ChestState(IWar g, Options o)
    {
        string n = Career?.Served ?? "";
        if (!o.WarChest || !o.CareerOn) return (false, "paying for recruits and arms is off (setting)");
        if (n.Length == 0) return (false, "you serve no nation");
        if (!ByStrength(o)) return (false, "strength does not decide the war in this game (setting), so recruits and arms would change nothing");
        // (3.8.0) your own power pays for its army once it has towns to pay with
        if (n == Career.PlayerPower && Career!.RealmTowns < facts.File.Realm.ChestTowns)
            return (false, $"your power must hold {facts.File.Realm.ChestTowns} towns to pay for recruits and arms (it holds {Career.RealmTowns})");
        return (true, "");
    }

    // (3.8.0, the balance pass) the war chest's and the alliances' prices in the player's economy (Economy.cs); your own power's recruits cost what
    // its doctrine asks (a better army costs more a man)
    long RecruitPriceFor(IWar g, string nation, Options o) => (long)Math.Ceiling(ChestShare(g) * Economy.Price(facts, o,
        nation == Career.PlayerPower && facts.NationsByKey.TryGetValue(nation, out var p) ? facts.File.Realm.RecruitPriceOf(p.Prowess, I.RecruitPrice) : I.RecruitPrice));

    long ArmsPriceNow(IWar g, Options o) => (long)Math.Ceiling(ChestShare(g) * Economy.Price(facts, o, I.ArmsPrice));     // (3.20.0) the Guild's price

    long AlliancePriceNow(Options o) => Economy.Price(facts, o, I.AlliancePrice);

    double RecruitRoom(IPolitics g, string nation) => Math.Max(0, Math.Max(0, I.RecruitCap) * Men(g, nation) - recruits.GetValueOrDefault(nation));

    /// <summary>Pays for recruits of the served nation, in steps, up to the cap (half its men by default).</summary>
    internal void Recruit(IWar g, int asked)
    {
        var o = options();
        var (ok, why) = ChestState(g, o);
        if (!ok) { chronicle.Tell(NewsKind.Career, $"You cannot pay for recruits: {why}."); return; }
        string n = Career!.Served;
        int step = Math.Max(1, I.RecruitStep);
        int men = Math.Max(step, asked / step * step);
        int room = (int)Math.Floor(RecruitRoom(g, n) / step) * step;
        if (room < step)
        {
            chronicle.Tell(NewsKind.Career, $"{NationName(n)} can take no more recruits now ({recruits.GetValueOrDefault(n):0} in their ranks, at most " +
                $"{Math.Max(0, I.RecruitCap) * Men(g, n):0}).");
            return;
        }
        men = Math.Min(men, room);
        long price = men * RecruitPriceFor(g, n, o);
        if (g.PlayerMoney < price) { chronicle.Tell(NewsKind.Career, $"{men} recruits cost {price} cats; you have {g.PlayerMoney}."); return; }
        g.Pay(-price);
        spent += price;
        recruitsBought += men;
        recruits[n] = recruits.GetValueOrDefault(n) + men;
        chronicle.Tell(NewsKind.Career, $"Your silver puts {men} new recruits in {Pos(Lower(NationName(n)))} ranks ({price} cats).");
    }

    /// <summary>Pays for arms of the served nation: its prowess rises for arms_days (paying again renews them).</summary>
    internal void Arm(IWar g)
    {
        var o = options();
        var (ok, why) = ChestState(g, o);
        if (!ok) { chronicle.Tell(NewsKind.Career, $"You cannot pay for arms: {why}."); return; }
        string n = Career!.Served;
        long price = ArmsPriceNow(g, o);
        if (g.PlayerMoney < price) { chronicle.Tell(NewsKind.Career, $"Arms for {Lower(NationName(n))} cost {price} cats; you have {g.PlayerMoney}."); return; }
        g.Pay(-price);
        spent += price;
        armedUntil[n] = chronicle.Day + Math.Max(1, I.ArmsDays);
        chronicle.Tell(NewsKind.Career, $"Your silver arms {Lower(NationName(n))}: their men fight harder (prowess +{I.ArmsBonus:0.##}) until day {armedUntil[n]} " +
            $"({price} cats).");
    }

    // ---------------------------------------------------------------- part 4: alliances the player brokers

    /// <summary>The nations at war with both a and b now.</summary>
    List<string> CommonEnemies(string a, string b) =>
        [.. facts.File.Nations.Select(n => n.Key).Where(e => e != a && e != b && AtWarNow(a, e) && AtWarNow(b, e)).Order(StringComparer.Ordinal)];

    bool Allied(string a, string b) => alliances.Any(x => (x.A == a && x.B == b) || (x.A == b && x.B == a));

    internal (bool Ok, string Why) AllianceState(Options o)
    {
        string n = Career?.Served ?? "";
        if (!o.Alliances || !o.CareerOn) return (false, "brokering alliances is off (setting)");
        if (n.Length == 0 || Career is null) return (false, "you serve no nation");
        var ranks = facts.File.Career.RankList();
        int need = Math.Clamp(I.AllianceRank, 0, ranks.Count - 1);
        if (Career.RankIn(n) < need) return (false, Career.NeedRank(n, need, "broker one"));
        return (true, "");
    }

    /// <summary>The partners the design allows the served nation (alliance options), each with why it can or cannot be brokered now.</summary>
    internal List<(string Partner, string Why)> AlliancePartners(IWar g, string nation)
    {
        var list = new List<(string, string)>();
        var o = options();
        if (!Risen(nation)) return list;                // (Task 5.3) no alliance of or with a nation that has not risen
        foreach (var opt in facts.File.AllianceOptions)
        {
            string? p = opt.A == nation ? opt.B : opt.B == nation ? opt.A : null;
            if (p is null || !facts.NationsByKey.TryGetValue(p, out var pn) || list.Any(x => x.Item1 == p) || !Risen(p)) continue;
            string lead = pn.LeadFaction;
            var common = CommonEnemies(nation, p);
            string why = Allied(nation, p) ? "allied now"
                : common.Count == 0 ? "no common enemy at war now"
                : lead.Length > 0 && g.PlayerRelation(lead) <= -30 ? "they count you an enemy"
                : nation == Career.PlayerPower ? PowerWorth(g, p, o) : "";
            list.Add((p, why));
        }
        return list;
    }

    internal void Broker(IWar g, string partner)
    {
        var o = options();
        var (ok, why) = AllianceState(o);
        if (!ok) { chronicle.Tell(NewsKind.Career, $"You cannot broker an alliance: {why}."); return; }
        string n = Career!.Served;
        var hit = AlliancePartners(g, n).Where(x => x.Partner == partner).ToList();
        if (hit.Count == 0) { chronicle.Tell(NewsKind.Career, $"{NationName(n)} will not ally with {Lower(NationName(partner))}."); return; }
        if (hit[0].Why.Length > 0) { chronicle.Tell(NewsKind.Career, $"No alliance of {Lower(NationName(n))} with {Lower(NationName(partner))}: {hit[0].Why}."); return; }
        long price = AlliancePriceNow(o);
        if (g.PlayerMoney < price) { chronicle.Tell(NewsKind.Career, $"Brokering the alliance costs {price} cats; you have {g.PlayerMoney}."); return; }
        g.Pay(-price);
        spent += price;
        var (a, b) = string.CompareOrdinal(n, partner) < 0 ? (n, partner) : (partner, n);
        var al = new Alliance { A = a, B = b, Since = chronicle.Day, Until = chronicle.Day + Math.Max(1, I.AllianceDays) };
        alliances.Add(al);
        Befriend(g, al);
        string against = string.Join(" and ", CommonEnemies(a, b).Select(e => Lower(NationName(e))));
        chronicle.Tell(NewsKind.War, $"Through your offices, {Lower(NationName(n))} and {Lower(NationName(partner))} ally against {against}, until day {al.Until} " +
            $"({price} cats).");
    }

    /// <summary>(3.8.0) Whether a partner thinks your own power worth an alliance: by strength, yours at least alliance_share of theirs ("" = yes).</summary>
    string PowerWorth(IPolitics g, string partner, Options o)
    {
        if (!ByStrength(o)) return "";
        double mine = Strength(g, Career.PlayerPower, o), theirs = Strength(g, partner, o), want = facts.File.Realm.AllianceShare * theirs;
        return mine >= want ? "" : $"they do not count your power worth an alliance yet (your strength {mine:0}, they want {want:0})";
    }

    /// <summary>The allies' factions friendly to each other in the engine (at least its ally threshold, both ways); the values before are kept.</summary>
    void Befriend(IWar g, Alliance al)
    {
        if (!facts.NationsByKey.TryGetValue(al.A, out var na) || !facts.NationsByKey.TryGetValue(al.B, out var nb)) return;
        foreach (var fa in na.Factions)
            foreach (var fb in nb.Factions)
                foreach (var (x, y) in new[] { (fa, fb), (fb, fa) })
                {
                    float before = g.RelationOf(x, y);
                    if (before >= 50) continue;
                    if (!al.Raised.Any(r => r.From == x && r.To == y)) al.Raised.Add((x, y, before));
                    SessionRaised.TryAdd((x, y), before);
                    g.SetRelation(x, y, 50);
                }
    }

    /// <summary>The relations an alliance raised go back to their values before (unless something else has moved them below the ally threshold).</summary>
    void Unfriend(IWar g, Alliance al)
    {
        foreach (var (x, y, before) in al.Raised)
        {
            if (g.RelationOf(x, y) >= 50) g.SetRelation(x, y, before);
            SessionRaised.Remove((x, y));
        }
        al.Raised.Clear();
    }

    /// <summary>Every world's first political hour: this world's alliances made friendly again, and pairs another world of this session raised put back.</summary>
    void AssertAlliances(IWar g)
    {
        var mine = new HashSet<(string, string)>(alliances.SelectMany(a => a.Raised.Select(r => (r.From, r.To))));
        foreach (var ((x, y), before) in SessionRaised.ToList())
        {
            if (mine.Contains((x, y))) continue;
            if (g.RelationOf(x, y) >= 50) g.SetRelation(x, y, before);
            SessionRaised.Remove((x, y));
        }
        foreach (var al in alliances)
            foreach (var (x, y, before) in al.Raised)
            {
                SessionRaised.TryAdd((x, y), before);
                if (g.RelationOf(x, y) < 50) g.SetRelation(x, y, 50);
            }
    }

    void EndAlliance(IWar g, Alliance al, string news)
    {
        alliances.Remove(al);
        Unfriend(g, al);
        if (news.Length > 0) chronicle.Tell(NewsKind.War, news);
    }

    /// <summary>The day: alliances that ran their days end (all end when the setting is off), as do those left with no common enemy at war.</summary>
    void EndAlliances(IWar g, int day, Options o)
    {
        foreach (var al in alliances.ToList())
        {
            string both = $"{Lower(NationName(al.A))} and {Lower(NationName(al.B))}";
            if (!o.Alliances) EndAlliance(g, al, "");
            else if (day > al.Until) EndAlliance(g, al, Sentence($"the alliance of {both} has run its course."));
            else if (CommonEnemies(al.A, al.B).Count == 0) EndAlliance(g, al, Sentence($"with no common enemy left at war, the alliance of {both} ends."));
        }
    }

    /// <summary>A truce between a nation and a common enemy of its alliance ends that alliance.</summary>
    void TruceBreaksAlliances(IWar g, int war)
    {
        var w = facts.File.Wars[war];
        foreach (var al in alliances.ToList())
        {
            foreach (var (member, other) in new[] { (al.A, al.B), (al.B, al.A) })
            {
                if (member != w.A && member != w.B) continue;
                string enemy = Other(w, member);
                if (enemy == other || WarIndex(other, enemy) < 0) continue;
                EndAlliance(g, al, $"Having made a truce with {Lower(NationName(enemy))}, {Lower(NationName(member))} leave their alliance with {Lower(NationName(other))}.");
                break;
            }
        }
    }

    /// <summary>A siege of an allied nation: each ally at war with the town's holder that has no operation under way marches on the town too (its own
    /// war assault, a second engine campaign), and their attack values add in the unseen roll.</summary>
    void JoinAllies(IWar g, Assault a, int site, int day)
    {
        var o = options();
        if (!o.Alliances) return;
        foreach (var ally in AlliesOf(a.Nation).ToList())
        {
            if (ally == a.Enemy || Busy(ally) || !AtWarNow(ally, a.Enemy)) continue;
            if (Launch(g, ally, a.Enemy, site, NearestOwnFaction(g, ally, site), false, day, OpKind.Support, Army(g, ally, o), -1, joins: a.Nation) is null) joints++;
        }
    }

    /// <summary>The attack the allies standing at a siege's town add (unseen).</summary>
    double JointAttack(IWar g, Assault a, Options o)
    {
        double add = 0;
        foreach (var s in assaults)
        {
            if (s.Kind != OpKind.Support || s.Town != a.Town || s.Joins != a.Nation || s.AtTarget < 0) continue;
            if (g.Assault(s.Faction, s.Id) is not { } l) continue;
            add += WarMen(g, o, l.Standing, s) * Prowess(s.Nation, o);       // (1.3.0) its men still standing (an ally with none adds nothing)
        }
        return add;
    }

    /// <summary>A siege ends: the allies that joined it end with it (their engine campaigns quietly).</summary>
    void EndSupports(IWar g, Assault a, int site, bool victory)
    {
        foreach (var s in assaults.Where(s => s.Kind == OpKind.Support && s.Town == a.Town && s.Joins == a.Nation).ToList())
            Finish(g, s, site, victory, true, null);
    }

    void SupportEnded(IWar g, Assault a, int site, bool victory, double men, string? why)
    {
        AddLoss(g, a.Nation, OwnLoss(a, men * (victory ? 0.15 : 0.4)));
        if (why is not null)
            chronicle.Tell(NewsKind.War, $"The march of {Lower(NationName(a.Nation))} to join the siege of {chronicle.Town(site)?.Name ?? a.Town} {why}.", site);
        Career?.AssaultEnded(g, a, site, victory);
    }

    // ---------------------------------------------------------------- part 5: recruits from deeds, reinforced towns

    /// <summary>A leader of an enemy of the served nation jailed by the player: people rally to the served nation.</summary>
    internal void LeaderHarmed(IPolitics g, LeaderFact l, byte was, byte now, bool player)
    {
        var o = options();
        if (!o.Deeds || !player || now != 2 || was == 2 || I.RecruitsForCapture <= 0 || Career is not { Served.Length: > 0 } k) return;
        if (facts.NationOf(l.Faction) is not { } own || !AtWarNow(k.Served, own.Key) || facts.OutlawOfOwnNation(l)) return;   // (3.7.0) an outlaw rallies no one
        recruits[k.Served] = recruits.GetValueOrDefault(k.Served) + I.RecruitsForCapture;
        rallied += I.RecruitsForCapture;
        chronicle.Tell(NewsKind.War, $"Word that {l.Name} is in your hands spreads: {I.RecruitsForCapture} men rally to {Lower(NationName(k.Served))}.");
    }

    /// <summary>The captives held in loaded towns of the nations a freed_captives deed names (noted, so that once freed they can be told apart).</summary>
    void NoteCaptives(IWar g)
    {
        var deeds = facts.File.Deeds.Where(d => d.Kind == "freed_captives" && d.From.Length > 0).ToList();
        if (deeds.Count == 0) return;
        foreach (int s in chronicle.Tracked)
        {
            if (!g.SiteLoaded(s)) continue;
            var holding = chronicle.HoldingNow(g, s);
            if (holding.Condition == "ruined") continue;
            string? nation = facts.NationOf(holding.Faction)?.Key;
            // a prison of the captor: one of its towns, or a town of a faction the deed names (Rebirth)
            var by = deeds.FirstOrDefault(d => d.From == nation || (holding.Faction is { } hf && d.Prisons.Contains(hf)))?.From;
            if (by is null) continue;
            foreach (var key in g.CaptivesAt(s))
                if (!counted.Contains(key)) captives[key] = by;
        }
        // bounded: the oldest notes go first (keys are not ordered by age, so the smallest; a captive seen again is noted again)
        while (captives.Count > 4000) captives.Remove(captives.Keys.First());
    }

    /// <summary>The deeds: people the player's squad brings within a deed nation's town that count for it, once each.</summary>
    void CountDeeds(IWar g)
    {
        IReadOnlyList<PartyMember>? party = null;
        foreach (var deed in facts.File.Deeds)
        {
            if (!facts.NationsByKey.ContainsKey(deed.Nation)) continue;
            var ofFaction = new HashSet<string>(deed.Factions, StringComparer.Ordinal);
            foreach (int s in chronicle.Tracked)
            {
                if (HolderNation(g, s) != deed.Nation) continue;
                party ??= g.PlayerParty();
                if (party.Count == 0) return;
                var c = XZ(g.SitePosition(s));
                float r = g.SiteRadius(s), r2 = r * r;
                int n = 0;
                foreach (var m in party)
                {
                    if (counted.Contains(m.Key) || System.Numerics.Vector2.DistanceSquared(new(m.X, m.Z), c) > r2) continue;
                    bool counts = deed.Kind switch
                    {
                        "freed_slaves" => m.SlaveState is >= 1 and <= 3 || (m.Faction is { } f && ofFaction.Contains(f)),
                        "freed_captives" => (captives.TryGetValue(m.Key, out var by) && by == deed.From) || (m.Faction is { } f2 && ofFaction.Contains(f2)),
                        _ => false,
                    };
                    if (!counts) continue;
                    counted.Add(m.Key);
                    captives.Remove(m.Key);
                    n++;
                }
                if (n == 0) continue;
                int men = n * Math.Max(0, I.MenPerFreed);
                recruits[deed.Nation] = recruits.GetValueOrDefault(deed.Nation) + men;
                rallied += men;
                string who = deed.Kind == "freed_slaves" ? "freed slave" : "freed captive";
                string town = chronicle.Town(s)?.Name ?? "";
                chronicle.Tell(NewsKind.War, n == 1
                    ? $"The {who} you brought to {town} tells their story: {men} men join {Lower(NationName(deed.Nation))}."
                    : $"The {n} {who}s you brought to {town} tell their story: {men} men join {Lower(NationName(deed.Nation))}.", s);
            }
        }
    }

    /// <summary>The political day: a nation's main town is reinforced (its marker dies, the table's reinforced row holds on the town's next load) while
    /// the nation holds it and its recruits are at least reinforce_at of its men; else the marker lives.</summary>
    void Reinforce(IWar g, Options o)
    {
        foreach (var r in facts.File.Reinforced)
        {
            int site = chronicle.SiteOf(r.Town);
            if (site < 0) continue;
            double men = Men(g, r.Nation);
            bool want = o.ReinforcedTowns && o.RecruitsCount && men > 0 && HolderNation(g, site) == r.Nation
                && RecruitsOf(r.Nation, o) >= Math.Max(0, I.ReinforceAt) * men;
            bool dead = g.Unique(r.Marker).State == 0;
            if (want == dead) continue;
            g.SetMarker(r.Marker, want);
            if (o.ReinforcedTowns)
                chronicle.Tell(NewsKind.War, want
                    ? $"{NationName(r.Nation)} station their new recruits at {r.Name}: more soldiers stand at its gates."
                    : $"With fewer recruits in their ranks, the extra soldiers of {Lower(NationName(r.Nation))} leave {r.Name}.", site);
        }
    }

    // ---------------------------------------------------------------- what the player sees

    /// <summary>The Career page's acts now.</summary>
    internal HandView Hand(IWar g)
    {
        var o = options();
        string n = Career?.Served ?? "";
        string N = n.Length > 0 ? Lower(NationName(n)) : "";
        var (callOk, callWhy) = CallState(g, o);
        var targets = new List<(string, string)>();
        string call;
        if (n.Length == 0) call = "Serve a nation first (Service).";
        else
        {
            var list = CallTargets(g, n);
            call = callOk ? $"As a {Career!.RankName(n)} you may call an assault of {N} on one of these towns (one at a time, every {I.CallCooldownDays} days). " +
                "If you stand in the town when it is decided, the fight decides it; if not, the odds do."
                : $"You cannot call an assault now: {callWhy}.";
            if (list.Count == 0) call += $" There is no enemy town {N} could storm now.";
            foreach (var t in list.Take(12))
            {
                string km = (MathF.Sqrt(t.D) / 10000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                targets.Add((t.Town, $"{chronicle.Town(t.Site)?.Name}  ({(t.Retake ? "yours, " : "")}held by {Lower(NationName(t.Enemy))}, {km} km)"));
            }
        }
        var (chestOk, chestWhy) = ChestState(g, o);
        var offers = new List<(int, string)>();
        string chest, arms = "";
        if (!chestOk) chest = $"You cannot pay for recruits or arms now: {chestWhy}.";
        else
        {
            double cap = Math.Max(0, I.RecruitCap) * Men(g, n);
            chest = $"{Sentence(N)}: {Strength(g, n, o):0} strength from {Manpower(g, n, o):0} men; {recruits.GetValueOrDefault(n):0} recruits of at most {cap:0} " +
                    $"(they fade {I.RecruitDecay * 100:0}% a day). A recruit costs {RecruitPriceFor(g, n, o)} cats. Your purse: {g.PlayerMoney} cats.";
            int step = Math.Max(1, I.RecruitStep);
            int room = (int)Math.Floor(RecruitRoom(g, n) / step) * step;
            foreach (int k in new[] { step, step * 2, step * 5 }.Where(x => x <= room).Distinct())
                offers.Add((k, $"Pay: {k} recruits ({k * RecruitPriceFor(g, n, o)} cats)"));
            if (room >= step && !offers.Any(x => x.Item1 == room)) offers.Add((room, $"Pay: {room} recruits ({room * RecruitPriceFor(g, n, o)} cats)"));
            if (room < step) chest += " Their ranks are full for now.";
            arms = armedUntil.TryGetValue(n, out int until) && until >= chronicle.Day
                ? $"Arm them again ({ArmsPriceNow(g, o)} cats: armed until day {until} now)" : $"Arm them ({ArmsPriceNow(g, o)} cats: prowess +{I.ArmsBonus:0.##} for {I.ArmsDays} days)";
        }
        var (allyOk, allyWhy) = AllianceState(o);
        var partners = new List<(string, string)>();
        var lines = new List<string>();
        foreach (var al in alliances)
            lines.Add($"{Sentence(Lower(NationName(al.A)))} and {Lower(NationName(al.B))} are allied until day {al.Until}.");
        string allies;
        if (!allyOk) allies = $"You cannot broker an alliance now: {allyWhy}.";
        else
        {
            allies = $"As a {Career!.RankName(n)} you may broker an alliance of {N} ({AlliancePriceNow(o)} cats, {I.AllianceDays} days): against a common enemy each ally counts " +
                     $"{I.AllyShare * 100:0}% of the other's strength, and joins its sieges.";
            foreach (var (p, why) in AlliancePartners(g, n))
                partners.Add((p, why.Length == 0 ? $"Ally: {NationName(p)} (against {string.Join(", ", CommonEnemies(n, p).Select(e => Lower(NationName(e))))})"
                    : $"{NationName(p)}: {why}"));
        }
        if (lines.Count > 0) allies = string.Join(" ", lines) + " " + allies;
        var friends = FriendsView(g, o);      // (3.23.0)
        return new HandView(call, targets, chest, offers, arms, allies, partners, friends.Text, friends.Offers);
    }

    void HandLines(IPolitics g, Options o, List<string> list)
    {
        foreach (var al in alliances)
        {
            var common = CommonEnemies(al.A, al.B);
            list.Add($"Alliance: {NationName(al.A)} and {NationName(al.B)} against {string.Join(", ", common.Select(NationName))} until day {al.Until} " +
                     $"(each counts {I.AllyShare * 100:0}% of the other's strength)");
        }
        foreach (var (n, f) in focus)
            if (f.Until >= chronicle.Day) list.Add($"{NationName(n)} have turned their armies on {Lower(NationName(f.Enemy))} (until day {f.Until})");
        if (calls > 0 || joints > 0 || rallied > 0)
            list.Add($"Your hand: {calls} {(calls == 1 ? "assault" : "assaults")} called ({callsWon} won), {joints} joint {(joints == 1 ? "march" : "marches")}, " +
                     $"{recruitsBought} recruits paid for, {rallied} men from your deeds");
    }

    // ---------------------------------------------------------------- hash, save (wars block version 3)

    void HandHash(ref StateHasher h)
    {
        foreach (var a in assaults) { h.Add(a.Called); h.Add(Rng.StableHash(a.Joins)); }
        foreach (var (k, l) in looks)
        {
            h.Add(Rng.StableHash(k)); h.Add((int)l.Posture); h.Add(l.Men); h.Add(l.Loss); h.Add(l.Recruits); h.Add(l.Prowess); h.Add(l.Ally);
            h.Add(l.EnemyMen); h.Add(l.EnemyLoss); h.Add(l.EnemyRecruits); h.Add(l.EnemyProwess); h.Add(l.EnemyAlly);
        }
        foreach (var (n, v) in recruits) { h.Add(Rng.StableHash(n)); h.Add(v); }
        foreach (var (n, d) in armedUntil) { h.Add(Rng.StableHash(n)); h.Add(d); }
        h.Add(alliances.Count);
        foreach (var al in alliances)
        {
            h.Add(Rng.StableHash(al.A)); h.Add(Rng.StableHash(al.B)); h.Add(al.Since); h.Add(al.Until);
            foreach (var (x, y, b) in al.Raised) { h.Add(Rng.StableHash(x)); h.Add(Rng.StableHash(y)); h.Add((double)b); }
        }
        foreach (var (n, f) in focus) { h.Add(Rng.StableHash(n)); h.Add(Rng.StableHash(f.Enemy)); h.Add(f.Until); }
        h.Add(counted.Count);
        foreach (var k in counted) h.Add(k);
        foreach (var (k, by) in captives) { h.Add(k); h.Add(Rng.StableHash(by)); }
        h.Add(lastCall); h.Add(calls); h.Add(callsWon); h.Add(joints); h.Add(shifts); h.Add(rallied); h.Add(recruitsBought); h.Add(spent);
    }

    void HandWrite(BinaryWriter w)
    {
        w.Write(assaults.Count);
        foreach (var a in assaults) { w.Write(a.Called); w.Write(a.Joins); }
        w.Write(looks.Count);
        foreach (var (k, l) in looks)
        {
            w.Write(k); w.Write((byte)l.Posture); w.Write(l.Men); w.Write(l.Loss); w.Write(l.Recruits); w.Write(l.Prowess); w.Write(l.Ally);
            w.Write(l.EnemyMen); w.Write(l.EnemyLoss); w.Write(l.EnemyRecruits); w.Write(l.EnemyProwess); w.Write(l.EnemyAlly);
        }
        w.Write(recruits.Count);
        foreach (var (n, v) in recruits) { w.Write(n); w.Write(v); }
        w.Write(armedUntil.Count);
        foreach (var (n, d) in armedUntil) { w.Write(n); w.Write(d); }
        w.Write(alliances.Count);
        foreach (var al in alliances)
        {
            w.Write(al.A); w.Write(al.B); w.Write(al.Since); w.Write(al.Until);
            w.Write(al.Raised.Count);
            foreach (var (x, y, b) in al.Raised) { w.Write(x); w.Write(y); w.Write(b); }
        }
        w.Write(focus.Count);
        foreach (var (n, f) in focus) { w.Write(n); w.Write(f.Enemy); w.Write(f.Until); }
        w.Write(counted.Count);
        foreach (var k in counted) w.Write(k);
        w.Write(captives.Count);
        foreach (var (k, by) in captives) { w.Write(k); w.Write(by); }
        w.Write(lastCall); w.Write(calls); w.Write(callsWon); w.Write(joints); w.Write(shifts); w.Write(rallied); w.Write(recruitsBought); w.Write(spent);
    }

    /// <summary>The version 3 block (the player's hand); older blocks start it empty.</summary>
    void HandRead(BinaryReader r, int v)
    {
        looks.Clear(); recruits.Clear(); armedUntil.Clear(); alliances.Clear(); focus.Clear(); counted.Clear(); captives.Clear();
        lastCall = -100000;
        calls = callsWon = joints = shifts = rallied = 0;
        recruitsBought = spent = 0;
        if (v < 3) return;
        int na = r.ReadInt32();
        for (int i = 0; i < na; i++)
        {
            bool called = r.ReadBoolean();
            string joins = r.ReadString();
            if (i < assaults.Count) { assaults[i].Called = called; assaults[i].Joins = joins; }
        }
        for (int n = r.ReadInt32(); n > 0; n--)
            looks[r.ReadString()] = new SideLook((Posture)r.ReadByte(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(),
                r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        for (int n = r.ReadInt32(); n > 0; n--) recruits[r.ReadString()] = r.ReadDouble();
        for (int n = r.ReadInt32(); n > 0; n--) armedUntil[r.ReadString()] = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var al = new Alliance { A = r.ReadString(), B = r.ReadString(), Since = r.ReadInt32(), Until = r.ReadInt32() };
            for (int k = r.ReadInt32(); k > 0; k--) al.Raised.Add((r.ReadString(), r.ReadString(), r.ReadSingle()));
            alliances.Add(al);
        }
        for (int n = r.ReadInt32(); n > 0; n--) focus[r.ReadString()] = (r.ReadString(), r.ReadInt32());
        for (int n = r.ReadInt32(); n > 0; n--) counted.Add(r.ReadUInt64());
        for (int n = r.ReadInt32(); n > 0; n--) captives[r.ReadUInt64()] = r.ReadString();
        lastCall = r.ReadInt32(); calls = r.ReadInt32(); callsWon = r.ReadInt32(); joints = r.ReadInt32(); shifts = r.ReadInt32(); rallied = r.ReadInt32();
        recruitsBought = r.ReadInt64(); spent = r.ReadInt64();
    }
}
