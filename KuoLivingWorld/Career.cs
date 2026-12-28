namespace KuoLivingWorld;

/// <summary>The CHRONICLE's Career page asks the tick to put the player in a nation's service ("" = leave it). Handled in the tick's serial step.</summary>
public sealed record ServeCommand(string Nation) : SimCommand;

internal sealed record EnlistmentOffer(string Nation, string Name, string CurrentAllegiance, string CurrentName, int FiefsSurrendered);

/// <summary>A town the player governs for the nation they serve.</summary>
sealed class Fief
{
    public string Town = "";
    public string Nation = "";
    public int Since;
    public int LastTribute;
}

/// <summary>
/// C3, the player's politics (architecture 07 section 3; roadmap Phase 10): a career in one nation's service, its pay, and the towns it gives the
/// player to govern, with their tribute. Merit with a nation is earned by fighting its wars: killing or jailing a leader of a nation it is at war with
/// (the chronicle's leader events with the player's hand), standing in a town while its assault takes it (or is thrown back), and holding one of its
/// towns while an enemy assault breaks there; (3.2.0) a little for beating its enemies' soldiers. Harming its own leaders costs merit. The ranks, purses, stipends, fiefs and tribute are the facts'
/// <c>career</c> numbers. Rewards go through the engine's own systems: the player's money, the faction's rank of the player, the relation.
/// </summary>
sealed class Career
{
    internal const int SaveVersion = 1;
    /// <summary>(3.8.0) The nation key of the player's own power (made by the My Faction part of KuoCode). Its ruler earns no merit, no purse and no
    /// pay: its rank is the towns it holds (realm <c>rank_towns</c>), its income their tribute less its doctrine's upkeep (<see cref="RealmTribute"/>).</summary>
    internal const string PlayerPower = "my-faction";
    readonly Facts facts;
    readonly Chronicle chronicle;
    readonly Func<Options> options;
    /// <summary>(KUO Standalone, Task 5.3) The war layer (set by <see cref="PoliticsSystem.Wire"/>): which wars wait and which nations have risen.</summary>
    internal Warfare? War;

    string served = "";
    int servedSince = -1;
    int lastStipend = -1;
    readonly SortedDictionary<string, int> merit = new(StringComparer.Ordinal);
    readonly SortedDictionary<string, int> bestRank = new(StringComparer.Ordinal);   // highest rank reached in each nation (purse paid once)
    readonly List<Fief> fiefs = [];
    long paid;
    // (3.8.0) the towns the player's own power holds, counted every hour (not saved: the towns' markers are)
    readonly List<string> realmHeld = [];
    int realmCounted = -1;

    internal string Served => served;
    internal IReadOnlyDictionary<string, int> Merit => merit;
    internal IReadOnlyList<Fief> Fiefs => fiefs;
    internal long Paid => paid;
    internal int RealmTowns => realmHeld.Count;
    internal IReadOnlyList<string> RealmHeld => realmHeld;
    RealmRules Realm => facts.File.Realm;

    internal Career(Facts facts, Chronicle chronicle, Func<Options> options)
    {
        this.facts = facts;
        this.chronicle = chronicle;
        this.options = options;
    }

    CareerRules R => facts.File.Career;
    IReadOnlyList<(string Name, int Merit)> Ranks => R.RankList();

    internal int RankIn(string nation)
    {
        if (nation == PlayerPower) return Math.Clamp(Realm.RankFor(realmHeld.Count), 0, Math.Max(0, Ranks.Count - 1));
        int m = merit.GetValueOrDefault(nation), rank = 0;
        var ranks = Ranks;
        for (int i = 0; i < ranks.Count; i++)
            if (m >= ranks[i].Merit) rank = i;
        return rank;
    }

    internal string RankName(string nation) => nation == PlayerPower ? Realm.TitleAt(RankIn(nation)) : Ranks[RankIn(nation)].Name;

    /// <summary>Why a rank gate is not met, in the words of the nation served: a soldier's rank, or (your own power) the towns it must hold.</summary>
    internal string NeedRank(string nation, int need, string what)
    {
        if (nation != PlayerPower) return $"only a {Ranks[need].Name} or higher may {what} (you are a {RankName(nation)})";
        int towns = Realm.TownsFor(need);
        return $"your power must hold {towns} {(towns == 1 ? "town" : "towns")} to {what} (it holds {realmHeld.Count})";
    }
    static T At<T>(IReadOnlyList<T> list, int i, T fallback) => i >= 0 && i < list.Count ? list[i] : fallback;

    string NationName(string key) => facts.NationsByKey.TryGetValue(key, out var n) ? n.Name : key;

    bool AtWar(string a, string b) =>
        facts.File.Wars.Where((w, i) => Warfare.WarDeclared(w) && !(War?.Waits(i) ?? false)).Any(w => (w.A == a && w.B == b) || (w.A == b && w.B == a));

    /// <summary>(Task 5.3) A nation whose wars all wait has not risen: it is not offered and cannot be joined.</summary>
    bool Risen(string nation) => War?.Risen(nation) ?? true;

    // ---------------------------------------------------------------- events

    /// <summary>A registry leader killed or jailed by the player: merit with every nation at war with the leader's, and a fall with the leader's own.</summary>
    internal void LeaderHarmed(IPolitics g, LeaderFact l, byte was, byte now, bool player)
    {
        if (!options().CareerOn || !player || (now != 0 && now != 2) || was == now) return;
        if (facts.NationOf(l.Faction) is not { } own) return;
        int gain = now == 0 ? R.MeritKill : R.MeritCapture;
        if (facts.OutlawOfOwnNation(l))
        {
            // (3.7.0, a player: "-60 merit with the Shek for capturing Tora the Fearless, though she's opposed to them") a leader her own nation
            // has a bounty on is its outlaw: each nation that wants her thanks the player; no one counts it a blow against her nation.
            foreach (var n in facts.NationsWanting(l))
                Add(g, n.Key, gain, now == 0 ? $"for killing {l.Name}, an outlaw they want" : $"for capturing {l.Name}, an outlaw they want");
            return;
        }
        foreach (var n in facts.File.Nations)
            if (AtWar(n.Key, own.Key)) Add(g, n.Key, gain, $"for striking down {l.Name}");
        Add(g, own.Key, R.MeritBetrayal, $"for what you did to {l.Name}");
    }

    /// <summary>An assault of the war layer ended: merit for the player who stood in the town (attacking with the served nation, or defending it), or
    /// (1.3.0) who broke it on the road while serving the nation it marched on.
    /// (Task 7.2, review R1 I-1) <paramref name="held"/> false: a won siege that leaves the town with its holder (its table doesn't give it to the
    /// winner, or it is the holder's last town and kept): merit for beating the garrison, no "taking", no called bonus and no town to govern.</summary>
    internal void AssaultEnded(IWar g, Assault a, int site, bool victory, bool held = true)
    {
        if (!options().CareerOn || a.Kind == OpKind.Relief) return;      // (3.11.0) an ally's relief column earns no one merit
        string town = facts.TownsByRecord.GetValueOrDefault(a.Town)?.Name ?? a.Town;
        if (a.Friend.Length > 0) FriendBattle(g, a, town, victory);      // (3.23.0) neither side is the nation served
        if (!a.PlayerSaw)
        {
            Intercepted(g, a, town, victory);
            return;
        }
        if (a.Kind == OpKind.Support)
        {
            // (1.2.0) riding with an ally's joint march: the assault's merit, no town to govern.
            if (served == a.Nation) Add(g, a.Nation, victory ? R.MeritAssaultWon : R.MeritAssaultLost, $"for your part in the attack on {town}");
            return;
        }
        if (a.Kind == OpKind.Raid)
        {
            // (war by strength) a raid: merit for riding with it, or for holding the town against it; no town to govern.
            if (served == a.Nation) Add(g, a.Nation, victory ? R.MeritRaid : R.MeritRaid / 3, victory ? $"for the raid on {town}" : $"for your part in the raid on {town}");
            else if (served == a.Enemy && !victory) Add(g, a.Enemy, R.MeritRaid, $"for beating off the raiders at {town}");
            return;
        }
        if (served == a.Nation && victory && !held)
        {
            Add(g, a.Nation, R.MeritAssaultWon, $"for beating the garrison of {town}");
            return;
        }
        if (served == a.Nation)
        {
            Add(g, a.Nation, victory ? R.MeritAssaultWon : R.MeritAssaultLost, victory ? $"for the taking of {town}" : $"for your part in the attack on {town}");
            // (1.2.0) an assault the player called and stood at: merit_called on top
            if (victory && a.Called && facts.File.Influence.MeritCalled != 0) Add(g, a.Nation, facts.File.Influence.MeritCalled, $"for the assault on {town} you called");
            if (victory) GrantFief(g, a.Town, a.Nation);
        }
        else if (served == a.Enemy && !victory) Add(g, a.Enemy, R.MeritDefence, $"for holding {town}");
    }

    /// <summary>(3.23.0) What the nation served pays for standing with its friend in a battle that friend wins.</summary>
    internal int FriendMerit(Assault a) => a.Kind == OpKind.Raid ? R.MeritRaid : a.Friend == a.Nation ? R.MeritAssaultWon : R.MeritDefence;

    /// <summary>(3.23.0, Friends.cs) A battle the nation served asked the player to join, on the side of a friend, has ended. Paid only when the attackers
    /// fought near the player's people (in the town, or a march on the friend's town broken on the road). A lost attack pays what the nation's own does.</summary>
    void FriendBattle(IWar g, Assault a, string town, bool victory)
    {
        if (!options().HelpPowers || served.Length == 0 || served == PlayerPower || served == a.Nation || served == a.Enemy || AtWar(served, a.Friend)) return;
        bool attacking = a.Friend == a.Nation, won = attacking ? victory : !victory;
        bool road = !a.PlayerSaw && a.Broken && a.AtTarget < 0 && !attacking;
        if (!a.PlayerFought || !(a.PlayerSaw || road)) return;
        string who = Lower(NationName(a.Friend));
        if (!won)
        {
            if (attacking) Add(g, served, a.Kind == OpKind.Raid ? R.MeritRaid / 3 : R.MeritAssaultLost, $"for standing with {who} at {town}");
            return;
        }
        Add(g, served, road && a.Kind != OpKind.Raid ? R.MeritIntercept : FriendMerit(a), $"for standing with {who} {(road ? $"on the road to {town}" : $"at {town}")}");
        if (facts.NationsByKey.TryGetValue(a.Friend, out var f) && f.LeadFaction.Length > 0) g.AddPlayerRelation(f.LeadFaction, facts.File.Influence.FriendRelation);
    }

    /// <summary>(1.3.0) A march broken before it reached its town (the engine defeated it: its lead squad all down; or no man of it stood), whose lead
    /// squad the engine saw fighting near a player character, while the player serves the nation it marched on: merit_intercept (a siege or a
    /// joint march), merit_raid (a raid). Only when the player was not in the town (that is the defence's merit, which needs the march to arrive).</summary>
    void Intercepted(IWar g, Assault a, string town, bool victory)
    {
        if (victory || !a.Broken || !a.PlayerFought || a.AtTarget >= 0 || served.Length == 0 || served != a.Enemy) return;
        string who = facts.NationsByKey.TryGetValue(a.Nation, out var n) ? Lower(n.Name) : a.Nation;
        if (a.Kind == OpKind.Raid) Add(g, a.Enemy, R.MeritRaid, $"for scattering the raiders of {who} on their way to {town}");
        else Add(g, a.Enemy, R.MeritIntercept, $"for breaking the march of {who} on {town}");
    }

    /// <summary>(3.2.0) Men of a nation at war with the served one the player's blows booked today went from <paramref name="before"/> to
    /// <paramref name="after"/>: the merit between the two. The day's first point with that nation is news; the rest only counts (the Career page
    /// shows it), so a battle does not fill the news.</summary>
    internal void SoldiersBeaten(IPolitics g, NationFact enemy, double before, double after)
    {
        if (!options().CareerOn || served.Length == 0) return;
        int had = R.SoldierMerit(before), gain = R.SoldierMerit(after) - had;
        if (gain > 0) Add(g, served, gain, $"for beating soldiers of {Lower(enemy.Name)}", tell: had == 0);
    }

    static string Lower(string s) => s.StartsWith("The ", StringComparison.Ordinal) ? "the " + s[4..] : s;

    /// <summary>Merit for the offline checks (as earned in the world: news, promotion, purse).</summary>
    internal void Earn(IPolitics g, string nation, int delta, string why) => Add(g, nation, delta, why);

    void Add(IPolitics g, string nation, int delta, string why, bool tell = true)
    {
        if (delta == 0 || nation == PlayerPower) return;      // (3.8.0) a ruler earns no merit from their own power
        int before = RankIn(nation);
        merit[nation] = merit.GetValueOrDefault(nation) + delta;
        if (nation == served && tell)
            chronicle.Tell(NewsKind.Career, $"{NationName(nation)} {(delta > 0 ? "honour you" : "hold it against you")} {why} ({(delta > 0 ? "+" : "")}{delta} merit, {merit[nation]} in all).");
        if (nation == served && RankIn(nation) != before) Promote(g, nation);
    }

    void Promote(IPolitics g, string nation)
    {
        int rank = RankIn(nation);
        int best = bestRank.GetValueOrDefault(nation);
        if (rank <= best)
        {
            chronicle.Tell(NewsKind.Career, $"You are now a {Ranks[rank].Name} of {NationName(nation)}.");
            return;
        }
        bestRank[nation] = rank;
        long purse = 0;
        // (3.8.0, the balance pass) a purse follows the "Pay and tribute" setting and the economy factor, as the pay always did (3.7.0 paid it as
        // designed: 41,000 cats to a founder with the setting at 0)
        for (int i = best + 1; i <= rank; i++) purse += Economy.Pay(facts, options(), At(R.Purse, i, 0L));
        string lead = facts.NationsByKey[nation].LeadFaction;
        if (g is IWar w)
        {
            if (purse > 0) { w.Pay(purse); paid += purse; }
            if (lead.Length > 0)
            {
                for (int i = best + 1; i <= rank; i++) w.RaiseRank(lead);
                w.AddPlayerRelation(lead, R.RelationPerRank * (rank - best));
            }
            // (3.8.0, setting "Serving makes enemies", off by default) the nations at war with the one you serve hold your rise against you
            if (options().ServingMakesEnemies && Realm.EnemyRelationPerRank > 0)
                foreach (var e in facts.File.Nations)
                    if (e.Key != nation && e.Key != PlayerPower && e.LeadFaction.Length > 0 && AtWar(nation, e.Key))
                        w.AddPlayerRelation(e.LeadFaction, -Realm.EnemyRelationPerRank * (rank - best));
        }
        chronicle.Tell(NewsKind.Career, $"{NationName(nation)} make you a {Ranks[rank].Name}" + (purse > 0 ? $", with a purse of {purse} cats." : "."));
    }

    void GrantFief(IWar g, string town, string nation)
    {
        if (nation == PlayerPower) return;      // (3.8.0) a town your own power takes is your realm's, not a fief
        int rank = RankIn(nation);
        if (rank < R.FiefRank || fiefs.Any(f => f.Town == town)) return;
        if (fiefs.Count(f => f.Nation == nation) >= At(R.FiefsPerRank, rank, 0)) return;
        fiefs.Add(new Fief { Town = town, Nation = nation, Since = chronicle.Day, LastTribute = chronicle.Day });
        string name = facts.TownsByRecord.GetValueOrDefault(town)?.Name ?? town;
        chronicle.Tell(NewsKind.Career, $"{NationName(nation)} give you {name} to govern. Its tribute will come every {R.TributeDays} days while it stays theirs.",
            chronicle.SiteOf(town));
    }

    /// <summary>The terms to display before asking the player to confirm an enlistment.</summary>
    internal IReadOnlyList<EnlistmentOffer> EnlistmentOffers(IWar g)
    {
        if (!options().CareerOn) return [];
        return facts.File.Nations
            .Where(nation => nation.Key != served && !nation.RaidsOnly && Risen(nation.Key) && !HostileToPlayer(g, nation))
            .Select(nation => Offer(nation))
            .ToArray();
    }

    /// <summary>Apply the displayed terms only while the underlying offer is still valid.</summary>
    internal bool ConfirmEnlistment(IWar g, EnlistmentOffer offer)
    {
        if (!options().CareerOn || offer.Nation == served ||
            !facts.NationsByKey.TryGetValue(offer.Nation, out var nation) || nation.RaidsOnly ||
            HostileToPlayer(g, nation) || Offer(nation) != offer)
            return false;

        Serve(g, offer.Nation);
        return served == offer.Nation;
    }

    EnlistmentOffer Offer(NationFact nation) => new(
        nation.Key, nation.Name, served, NationName(served), fiefs.Count(fief => fief.Nation == served));

    static bool HostileToPlayer(IWar g, NationFact nation)
    {
        string lead = nation.LeadFaction;
        return lead.Length > 0 && g.PlayerRelation(lead) <= -30;
    }

    /// <summary>Apply an allegiance change.</summary>
    internal void Serve(IWar g, string nation)
    {
        if (!options().CareerOn) return;
        if (nation.Length == 0)
        {
            if (served.Length == 0) return;
            chronicle.Tell(NewsKind.Career, served == PlayerPower ? $"You step down from ruling {NationName(served)}: its towns pay you nothing until you return (Chronicle > My Faction)."
                : $"You leave the service of {NationName(served)}.");
            LoseFiefs(g, f => f.Nation == served, "you no longer serve them");
            served = "";
            servedSince = -1;
            return;
        }
        if (!facts.NationsByKey.TryGetValue(nation, out var n) || nation == served || !Risen(nation)) return;
        if (HostileToPlayer(g, n))
        {
            chronicle.Tell(NewsKind.Career, $"{n.Name} will not take you into their service: they count you an enemy.");
            return;
        }
        if (served.Length > 0) LoseFiefs(g, f => f.Nation == served, "you changed your allegiance");
        served = nation;
        servedSince = chronicle.Day;
        lastStipend = chronicle.Day;
        if (nation == PlayerPower)
        {
            // (3.8.0) ruling your own power: no merit, no purse, no pay; its towns pay tribute
            CountRealm(g);
            chronicle.Tell(NewsKind.Career, $"You rule {n.Name} as its {RankName(nation)}. Its towns pay tribute every {R.TributeDays} days; the towns it holds bring its powers (Career > Full).");
            return;
        }
        chronicle.Tell(NewsKind.Career, $"You enter the service of {n.Name} as a {RankName(nation)} ({merit.GetValueOrDefault(nation)} merit).");
        chronicle.Tell(NewsKind.Career, "To earn merit, join their battles: see Earning merit on the Chronicle's Career page.");
        if (RankIn(nation) > bestRank.GetValueOrDefault(nation)) Promote(g, nation);
    }

    /// <summary>(3.10.0) The nation served dismisses the player from its service (the musters failed in a row): as leaving it, with its own words. Their
    /// merit with it stays; they may enter its service again.</summary>
    internal void Dismiss(IPolitics g, string nation, string why)
    {
        if (served != nation || nation == PlayerPower) return;
        chronicle.Tell(NewsKind.Career, $"{NationName(nation)} dismiss you from their service {why}. You may offer it again (Career > Full).");
        LoseFiefs(g, f => f.Nation == served, "you were dismissed from their service");
        served = "";
        servedSince = -1;
    }

    void LoseFiefs(IPolitics g, Func<Fief, bool> which, string why)
    {
        foreach (var f in fiefs.Where(which).ToList())
        {
            fiefs.Remove(f);
            chronicle.Tell(NewsKind.Career, $"You no longer govern {facts.TownsByRecord.GetValueOrDefault(f.Town)?.Name ?? f.Town}: {why}.", chronicle.SiteOf(f.Town));
        }
    }

    // ---------------------------------------------------------------- (3.5.0) a save imported into a new world

    /// <summary>
    /// (3.5.0, a player report: "Importing resets career progress for me. Faction I'm serving is deselected and merits go back to 0.") Takes over
    /// the career of the save imported into this new world (<paramref name="from"/>, read from that save's sidecar at World ready, before the first
    /// tick). The game's import keeps the player's people, money and clock and, by its ticks, the relations and the dead; it starts the world's war
    /// states afresh, and so does the war layer. The career is the player's own, so it comes along: the nation served and since when, the merit and
    /// the best rank with every nation, the pay so far and the stipend's day. A nation or town these facts do not know is left behind. A town the
    /// player governed stays only while its nation holds it in this world (with "Import Dead NPCs" off, the conquests start afresh). The player's
    /// faction rank with a nation's lead faction is the engine's, saved with the relations: an import without them sets it to 0, so it is raised
    /// back to the career's best rank there, with no purse and no relation again (the relations stay as the import left them). Returns the lines
    /// for the news, the first one the summary.
    /// </summary>
    internal IReadOnlyList<string> TakeImported(IWar g, Career from)
    {
        merit.Clear();
        bestRank.Clear();
        fiefs.Clear();
        int top = Ranks.Count - 1;
        foreach (var (n, m) in from.merit)
            if (facts.NationsByKey.ContainsKey(n)) merit[n] = m;
        foreach (var (n, r) in from.bestRank)
            if (facts.NationsByKey.ContainsKey(n)) bestRank[n] = Math.Clamp(r, 0, Math.Max(0, top));
        served = from.served.Length > 0 && facts.NationsByKey.ContainsKey(from.served) ? from.served : "";
        servedSince = served.Length > 0 ? from.servedSince : -1;
        lastStipend = from.lastStipend;
        paid = from.paid;

        var lines = new List<string>
        {
            served.Length > 0
                ? $"Your career came with you from the save you imported: you serve {NationName(served)} as a {RankName(served)} ({merit.GetValueOrDefault(served)} merit)."
                : merit.Count > 0 ? "Your merit came with you from the save you imported. You serve no nation." : "You serve no nation.",
        };
        // the engine's faction rank, back to what the career gave (an import without the relations set it to 0)
        foreach (var (n, best) in bestRank)
        {
            string lead = facts.NationsByKey[n].LeadFaction;
            if (lead.Length == 0 || best <= 0) continue;
            int had = g.PlayerRank(lead);
            for (int i = had; i < best; i++) g.RaiseRank(lead);
            if (had < best) lines.Add($"{NationName(n)} know you as a {Ranks[best].Name} again.");
        }
        foreach (var f in from.fiefs)
        {
            if (!facts.NationsByKey.ContainsKey(f.Nation) || !facts.TownsByRecord.TryGetValue(f.Town, out var town)) continue;
            int site = chronicle.SiteOf(f.Town);
            var h = site >= 0 ? chronicle.HoldingNow(g, site) : new Holding(null, "ruined");
            if (f.Nation == served && h.Condition != "ruined" && facts.NationOf(h.Faction)?.Key == f.Nation)
            {
                fiefs.Add(new Fief { Town = f.Town, Nation = f.Nation, Since = f.Since, LastTribute = f.LastTribute });
                lines.Add($"You still govern {town.Name} for {NationName(f.Nation)}.");
            }
            else lines.Add($"You no longer govern {town.Name}: {NationName(f.Nation)} do not hold it in this world.");
        }
        return lines;
    }

    // ---------------------------------------------------------------- the day: pay and tribute

    internal void Daily(IWar g)
    {
        if (!options().CareerOn || served.Length == 0) return;
        int day = chronicle.Day;
        int rank = RankIn(served);
        if (served == PlayerPower)
        {
            RealmTribute(g, day);
            return;
        }
        if (day - lastStipend >= Math.Max(1, R.StipendDays))
        {
            lastStipend = day;
            long s = Economy.Pay(facts, options(), At(R.Stipend, rank, 0L));
            if (s > 0)
            {
                g.Pay(s);
                paid += s;
                chronicle.Tell(NewsKind.Career, $"Your pay as a {Ranks[rank].Name} of {NationName(served)}: {s} cats.");
            }
        }
        foreach (var f in fiefs.ToList())
        {
            int site = chronicle.SiteOf(f.Town);
            var h = site >= 0 ? chronicle.HoldingNow(g, site) : new Holding(null, "ruined");
            if (h.Condition == "ruined" || facts.NationOf(h.Faction)?.Key != f.Nation)
            {
                fiefs.Remove(f);
                chronicle.Tell(NewsKind.Career, $"{facts.TownsByRecord.GetValueOrDefault(f.Town)?.Name ?? f.Town} is lost to {NationName(f.Nation)}: you govern it no more.", site);
                continue;
            }
            if (day - f.LastTribute < Math.Max(1, R.TributeDays)) continue;
            f.LastTribute = day;
            long t = Economy.Pay(facts, options(), Math.Max(1, facts.File.Defence.GetValueOrDefault(f.Town, 1)) * R.TributePerSquad);
            g.Pay(t);
            paid += t;
            chronicle.Tell(NewsKind.Career, $"Tribute from {facts.TownsByRecord.GetValueOrDefault(f.Town)?.Name ?? f.Town}: {t} cats.", site);
        }
    }

    // ---------------------------------------------------------------- (3.8.0) the player's own power

    /// <summary>Counts the towns the player's own power holds (every hour, after the war's hour): a town whose answer now is a row of the power's
    /// faction. A change of its title while the player rules it is news, with the powers it brings.</summary>
    internal void Hourly(IWar g)
    {
        if (!facts.NationsByKey.ContainsKey(PlayerPower)) return;
        int before = RankIn(PlayerPower);
        CountRealm(g);
        int now = RankIn(PlayerPower);
        if (served != PlayerPower || now == before || realmCounted < 2) return;
        string name = NationName(PlayerPower);
        string powers = PowersAt(now);
        chronicle.Tell(NewsKind.Career, now > before
            ? $"{name} holds {realmHeld.Count} {(realmHeld.Count == 1 ? "town" : "towns")}: you are its {RankName(PlayerPower)} now{(powers.Length > 0 ? $" ({powers})" : "")}."
            : $"{name} holds only {realmHeld.Count} {(realmHeld.Count == 1 ? "town" : "towns")}: you are its {RankName(PlayerPower)} again.");
    }

    void CountRealm(IPolitics g)
    {
        realmHeld.Clear();
        foreach (var t in facts.File.Towns)
        {
            int site = chronicle.SiteOf(t.Town);
            if (site < 0) continue;
            var h = chronicle.HoldingNow(g, site);
            if (h.Condition != "ruined" && facts.NationOf(h.Faction)?.Key == PlayerPower) realmHeld.Add(t.Town);
        }
        realmHeld.Sort(StringComparer.Ordinal);
        if (realmCounted < 2) realmCounted++;
    }

    /// <summary>What the power's rank allows (the Career page's call, chest and alliance gates), in words.</summary>
    string PowersAt(int rank)
    {
        var i = facts.File.Influence;
        var list = new List<string>();
        if (rank >= i.CallRank && options().CallAssaults) list.Add("you may call assaults");
        if (realmHeld.Count >= Realm.ChestTowns && options().WarChest) list.Add("pay for recruits and arms");
        if (rank >= i.AllianceRank && options().Alliances) list.Add("broker alliances");
        return string.Join(", ", list);
    }

    /// <summary>The prowess the player's power fights with (its doctrine) and the share of its tribute that doctrine costs in upkeep (none while
    /// strength does not decide the war: the doctrine then changes nothing).</summary>
    double Upkeep()
    {
        if (!options().ByStrength || !facts.File.Skirmish.ByStrength || !facts.NationsByKey.TryGetValue(PlayerPower, out var p)) return 0;
        return Math.Clamp(Realm.UpkeepOf(p.Prowess), 0, 1);
    }

    /// <summary>The tribute of the power's towns every tribute_days (lastStipend is its clock: a ruler draws no pay): realm tribute_share of a fief's
    /// tribute for each town it holds, however it took it, less its doctrine's upkeep; times the pay setting and the economy factor.</summary>
    void RealmTribute(IWar g, int day)
    {
        if (day - lastStipend < Math.Max(1, R.TributeDays)) return;
        lastStipend = day;
        CountRealm(g);
        if (realmHeld.Count == 0) return;
        double gross = realmHeld.Sum(t => Math.Max(1, facts.File.Defence.GetValueOrDefault(t, 1)) * R.TributePerSquad * Math.Max(0, Realm.TributeShare));
        double upkeep = Upkeep();
        long net = Economy.Pay(facts, options(), gross * (1 - upkeep)), cost = Economy.Pay(facts, options(), gross * upkeep);
        if (net > 0) { g.Pay(net); paid += net; }
        chronicle.Tell(NewsKind.Career, $"Tribute from the {realmHeld.Count} {(realmHeld.Count == 1 ? "town" : "towns")} of {NationName(PlayerPower)}: {net} cats" +
            (cost > 0 ? $" ({cost} went to your army's upkeep)." : "."));
    }

    /// <summary>(For My Faction) Ends the service of another nation and takes its fiefs along as the towns of the player's new power: their list. The
    /// fiefs are dropped without the "no longer govern" news (they are not lost); the caller moves the towns.</summary>
    internal IReadOnlyList<string> TakeFiefsAway()
    {
        var towns = fiefs.Where(f => f.Nation == served).Select(f => f.Town).OrderBy(t => t, StringComparer.Ordinal).ToList();
        fiefs.RemoveAll(f => f.Nation == served);
        return towns;
    }

    /// <summary>
    /// (3.2.0, a player's question: "Says I enlisted with the shek kingdom with 0 merit. How do I gain some") The Career page's Earning merit
    /// section: every way <see cref="AssaultEnded"/>, <see cref="Intercepted"/> and <see cref="LeaderHarmed"/> pay (or cost) merit and what the
    /// ranks give, in the facts' own numbers; nothing about a feature that is switched off. One label each (the window's do not wrap), all on one page.
    /// </summary>
    internal static IReadOnlyList<string> HowLines(FactsFile f, Options o, double economy = 1)
    {
        if (!o.CareerOn) return ["You cannot earn merit now: the career is off (setting)."];
        var r = f.Career;
        var i = f.Influence;
        var ranks = r.RankList();
        string RankAt(int k) => ranks[Math.Clamp(k, 0, ranks.Count - 1)].Name;
        var list = new List<string>();
        if (o.Wars)
        {
            list.Add("Serve a nation and fight in its wars. The Wars page shows where each army is going and if it has arrived.");
            list.Add($"Join your nation's attack: be in the town while the army is there. +{r.MeritAssaultWon} merit if the town falls, +{r.MeritAssaultLost} if not.");
            list.Add($"Defend your nation's town: be there during an enemy attack that fails. +{r.MeritDefence} merit.");
            list.Add($"Meet an enemy army on its way to your nation's town and break it. +{r.MeritIntercept} merit" + (o.Skirmishes ? $" (raiders +{r.MeritRaid})." : "."));
            if (o.Skirmishes)
                list.Add($"Raids: be there when your nation raids (+{r.MeritRaid}, or +{r.MeritRaid / 3} if it fails) or when its town beats raiders off (+{r.MeritRaid}).");
        }
        else list.Add("Merit comes from your nation's wars, but the wars are off (setting): only leaders count now.");
        list.Add($"Defeat a leader of a nation at war with yours: +{r.MeritKill} merit for a kill, +{r.MeritCapture} for putting one in a cage.");
        if (o.Wars && o.CallAssaults && i.MeritCalled != 0)
            list.Add($"From {RankAt(i.CallRank)}: call an attack yourself (Call an assault), be there and win it. +{i.MeritCalled} merit on top.");
        if (o.Wars && o.ByStrength && f.Skirmish.ByStrength && o.PlayerBlows && r.SoldierMerit(i.PlayerLossCap) > 0)
            list.Add($"Beat enemy soldiers: +1 merit per {r.MenPerMerit} killed (a knock-out is half), up to {r.SoldierMerit(i.PlayerLossCap)} a day from each enemy nation.");
        // (3.10.0) musters and the ambushes the player lays (the normal KUO's facts have them); one line each (the rest on Career > Field orders)
        if (o.Wars && o.Musters && f.Muster is { } m)
            list.Add($"Answer a muster (your rank's people at its town when the army leaves): +{m.MeritAnswered}, too few {m.MeritShort}, none {m.MeritMissed}.");
        if (o.Wars && o.Sorties && f.Sortie is { } so && so.MeritMax > 0)
            list.Add($"{(so.Rank > 0 ? $"From {RankAt(so.Rank)}: l" : "L")}ay an ambush (Field orders): a kill {so.KillPoints:0.#} point, a knock-out {so.DownPoints:0.#}, " +
                     $"a caravan {so.CaravanPoints:0.#}; {so.MeritPerPoint:0.#} merit a point, at most {so.MeritMax}.");
        list.Add($"Killing or caging a leader costs you merit with that leader's own nation: {r.MeritBetrayal}.");
        list.Add($"An outlaw her own nation wants (Tora the Fearless): +{r.MeritKill} or +{r.MeritCapture} merit with it instead.");
        list.Add("Ranks: " + string.Join(", ", ranks.Skip(1).Select(x => $"{x.Name} at {x.Merit}")) + " merit.");
        list.Add($"Each new rank pays a purse, raises your relations with the nation by {r.RelationPerRank:0.##} and brings better pay every {r.StipendDays} days.");
        // (3.7.0, a player: "What influences the amount of cats you get per week") the pay and the tribute, in the facts' own numbers
        double k = o.PayMultiplier * (o.EconomyFollows ? economy : 1);
        var pay = r.Stipend.Skip(1).Take(Math.Max(0, ranks.Count - 1)).Select(x => (long)Math.Round(x * k)).ToList();
        if (pay.Any(x => x > 0))
            list.Add($"Pay every {r.StipendDays} days by rank, {ranks[1].Name} to {ranks[^1].Name}: {string.Join(", ", pay)} cats (setting: pay x{o.PayMultiplier:0.##}" +
                     (o.EconomyFollows && Math.Abs(economy - 1) > 0.005 ? $"; your game's economy x{economy:0.##})." : ")."));
        if (r.FiefRank < ranks.Count && r.FiefsPerRank.Any(x => x > 0))
            list.Add($"From {RankAt(r.FiefRank)} you may govern a town you helped take: {(long)Math.Round(r.TributePerSquad * k)} cats every {r.TributeDays} days per squad living there.");
        return list;
    }

    internal IReadOnlyList<string> Lines()
    {
        var list = new List<string>();
        var o = options();
        if (served == PlayerPower)
        {
            // (3.8.0) the ruler of the player's own power: its towns, its title, its tribute
            int r = RankIn(served), towns = realmHeld.Count;
            list.Add($"You rule {NationName(served)} as its {RankName(served)} since day {servedSince}: it holds {towns} {(towns == 1 ? "town" : "towns")}.");
            int next = Enumerable.Range(r + 1, Math.Max(0, Ranks.Count - r - 1)).FirstOrDefault(i => Realm.TownsFor(i) > towns, -1);
            if (next > 0) list.Add($"Next title: {Realm.TitleAt(next)} at {Realm.TownsFor(next)} towns{(PowersAt(next) is { Length: > 0 } pw && pw != PowersAt(r) ? $" ({pw})" : "")}.");
            double gross = realmHeld.Sum(t => Math.Max(1, facts.File.Defence.GetValueOrDefault(t, 1)) * R.TributePerSquad * Math.Max(0, Realm.TributeShare));
            list.Add(towns == 0 ? "Your power pays no tribute until it holds a town (take one from a power you are at war with)."
                : $"Tribute every {R.TributeDays} days: {Economy.Pay(facts, o, gross * (1 - Upkeep()))} cats" + (Upkeep() > 0 ? $" after your army's upkeep ({Upkeep():P0})." : "."));
            list.Add(Economy.Line(facts, o));
            list.Add($"Paid to you so far: {paid} cats.");
            return list;
        }
        list.Add(served.Length == 0 ? "You serve no nation. Choose one below (it must not count you an enemy)." :
            $"You serve {NationName(served)} as a {RankName(served)} since day {servedSince} ({merit.GetValueOrDefault(served)} merit).");
        var ranks = Ranks;
        if (served.Length > 0)
        {
            int r = RankIn(served);
            // (3.8.0) the pay as it is paid: with the pay setting and the economy factor (3.7.0 showed the design's number)
            long pay = Economy.Pay(facts, o, At(R.Stipend, r, 0L));
            list.Add(r + 1 < ranks.Count ? $"Next rank: {ranks[r + 1].Name} at {ranks[r + 1].Merit} merit; pay {pay} cats every {R.StipendDays} days."
                : $"You hold the highest rank; pay {pay} cats every {R.StipendDays} days.");
            if (o.EconomyFollows && Math.Abs(facts.EconomyFactor - 1) > 0.005) list.Add(Economy.Line(facts, o));
        }
        foreach (var f in fiefs)
            list.Add($"You govern {facts.TownsByRecord.GetValueOrDefault(f.Town)?.Name ?? f.Town} for {NationName(f.Nation)} since day {f.Since}.");
        list.Add($"Paid to you so far: {paid} cats.");
        return list;
    }

    // ---------------------------------------------------------------- hash, save

    internal void Hash(ref StateHasher h)
    {
        h.Add(Rng.StableHash(served));
        h.Add(servedSince);
        h.Add(lastStipend);
        h.Add(paid);
        h.Add(realmHeld.Count);
        foreach (var (n, m) in merit) { h.Add(Rng.StableHash(n)); h.Add(m); }
        foreach (var (n, r) in bestRank) { h.Add(Rng.StableHash(n)); h.Add(r); }
        foreach (var f in fiefs) { h.Add(Rng.StableHash(f.Town)); h.Add(Rng.StableHash(f.Nation)); h.Add(f.Since); h.Add(f.LastTribute); }
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(SaveVersion);
        w.Write(served);
        w.Write(servedSince);
        w.Write(lastStipend);
        w.Write(paid);
        w.Write(merit.Count);
        foreach (var (n, m) in merit) { w.Write(n); w.Write(m); }
        w.Write(bestRank.Count);
        foreach (var (n, r) in bestRank) { w.Write(n); w.Write(r); }
        w.Write(fiefs.Count);
        foreach (var f in fiefs) { w.Write(f.Town); w.Write(f.Nation); w.Write(f.Since); w.Write(f.LastTribute); }
    }

    internal string? Read(BinaryReader r)
    {
        int v = r.ReadInt32();
        if (v != SaveVersion) return $"saved career version {v} is not {SaveVersion}: the career starts afresh";
        served = r.ReadString();
        servedSince = r.ReadInt32();
        lastStipend = r.ReadInt32();
        paid = r.ReadInt64();
        merit.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) merit[r.ReadString()] = r.ReadInt32();
        bestRank.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) bestRank[r.ReadString()] = r.ReadInt32();
        fiefs.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) fiefs.Add(new Fief { Town = r.ReadString(), Nation = r.ReadString(), Since = r.ReadInt32(), LastTribute = r.ReadInt32() });
        return null;
    }
}
