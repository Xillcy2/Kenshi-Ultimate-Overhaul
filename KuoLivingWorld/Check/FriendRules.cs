using KuoLivingWorld;
using static KuoLivingWorldCheck.HandRules;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.23.0, Friends.cs) Helping powers the player does not serve, on HandRules' world: the player serves the Small Realm (at war with the Big Realm);
/// the Third Realm (48 men, at war with the Big Realm too) is its friend.
/// </summary>
static class FriendRules
{
    const int B1 = 1, T1 = 3;
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    static Rig Serving(string nation, Options? o = null, long money = 0, InfluenceRules? influence = null)
    {
        var r = Make(o, influence);
        if (nation.Length > 0) r.K.Serve(r.G, nation);
        r.G.Money = money;
        Days(r, 1);
        return r;
    }

    /// <summary>One nation's operation against another, asked about as Launch does at its end.</summary>
    static Assault Battle(Rig r, string nation, string enemy, string town, int site, OpKind kind)
    {
        var a = new Assault { Nation = nation, Enemy = enemy, Town = town, Kind = kind, Id = 9000 + site };
        r.W.AskForFriend(r.G, a, site, r.C.Day);
        return a;
    }

    static void Money()
    {
        var m = Serving("small", money: 100000);
        Check(m.W.Friends(m.G, m.O).SequenceEqual(["third"]), "serving the Small Realm, the Third Realm is a friend and its enemy the Big Realm is not");
        double s0 = m.W.Strength(m.G, "third", m.O), own = m.W.Strength(m.G, "small", m.O);
        m.W.AidPower(m.G, "third", 20);
        Check(m.W.RecruitsIn("third") == 20 && m.G.Money == 92000 && m.W.Strength(m.G, "third", m.O) == s0 + 20 && m.W.Strength(m.G, "small", m.O) == own
              && News(m, "Your silver puts 20 new recruits in the Third Realm's ranks (8000 cats)."), "20 recruits for the friend, at the war chest's price; its strength rises, the served nation's does not");
        m.W.AidPower(m.G, "third", 500);
        Check(m.W.RecruitsIn("third") == 120 && m.G.Money == 52000, $"at most 120 recruits (more than half of its 48 men): {m.W.RecruitsIn("third")}, {m.G.Money} cats left");
        m.W.AidPower(m.G, "third", 10);
        Check(m.W.RecruitsIn("third") == 120 && m.G.Money == 52000 && News(m, "The Third Realm can take no more recruits now."), "full: refused, nothing paid");
        var v = m.W.Hand(m.G);
        Check(v.FriendOffers is [{ Nation: "third", Men: 0 }] && v.FriendOffers[0].Label.Contains("full for now"), "the page shows the full friend without a button");
        Days(m, 1);
        Check(Math.Abs(m.W.RecruitsIn("third") - 120 * 0.97) < 1e-9, "a friend's recruits fade as a served nation's do");
        m.W.AidPower(m.G, "big", 10);
        m.W.AidPower(m.G, "small", 10);
        m.W.AidPower(m.G, "nobody", 10);
        Check(m.G.Money == 52000 && m.W.RecruitsIn("big") == 0 && m.W.RecruitsIn("small") == 0, "not the served nation's enemy, not the served nation itself (its own war chest), not an unknown power");

        var poor = Serving("small", money: 3999);
        poor.W.AidPower(poor.G, "third", 10);
        Check(poor.W.RecruitsIn("third") == 0 && poor.G.Money == 3999 && News(poor, "10 recruits cost 4000 cats; you have 3999."), "money first");
        var foe = Serving("small", money: 100000);
        foe.G.Relation["TF"] = -60;
        foe.W.AidPower(foe.G, "third", 10);
        Check(foe.G.Money == 100000 && foe.W.Friends(foe.G, foe.O).Count == 0, "not a power that counts the player an enemy");
        var free = Serving("", money: 100000);
        Check(free.W.Friends(free.G, free.O).Count == 3, "serving no one: any power that does not count the player an enemy");
        free.W.AidPower(free.G, "small", 10);
        Check(free.W.RecruitsIn("small") == 10, "and it takes the money");
        foreach (var (o, why) in new[] { (new Options { HelpPowers = false }, "helping other powers is off"), (new Options { WarChest = false }, "paying for recruits and arms is off"),
                     (new Options { ByStrength = false }, "strength does not decide the war"), (new Options { CareerOn = false }, "helping other powers is off") })
        {
            var x = Serving("small", o, 100000);
            x.W.AidPower(x.G, "third", 10);
            Check(x.G.Money == 100000 && x.W.RecruitsIn("third") == 0 && News(x, why), $"off: nothing is taken ({why})");
        }
    }

    static void Requests()
    {
        // the friend is attacked
        var d = Serving("small");
        var hold = Battle(d, "big", "third", "T1", T1, OpKind.Siege);
        Check(hold.Friend == "third" && News(d, "The Small Realm ask you to stand with the Third Realm: help them hold Thirdton against the Big Realm. +30 merit if they win."), "asked to help the friend hold its town");
        hold.PlayerSaw = hold.PlayerFought = true;
        d.K.AssaultEnded(d.G, hold, T1, false);
        Check(d.K.Merit.GetValueOrDefault("small") == 30 && d.K.Merit.GetValueOrDefault("third") == 0 && d.G.Relation.GetValueOrDefault("TF") == 3
              && News(d, "The Small Realm honour you for standing with the Third Realm at Thirdton (+30 merit"), $"the town held: 30 merit with the served nation, relation +3 with the friend ({d.G.Relation.GetValueOrDefault("TF")})");

        // the friend attacks: won, lost
        foreach (var (kind, won, merit) in new[] { (OpKind.Siege, true, 40), (OpKind.Siege, false, 10), (OpKind.Raid, true, 15), (OpKind.Raid, false, 5) })
        {
            var s = Serving("small");
            var a = Battle(s, "third", "big", "B1", B1, kind);
            Check(a.Friend == "third", $"asked to join the friend's {kind}");
            a.PlayerSaw = a.PlayerFought = true;
            s.K.AssaultEnded(s.G, a, B1, won);
            Check(s.K.Merit.GetValueOrDefault("small") == merit, $"{kind} {(won ? "won" : "lost")} beside the friend: {merit} ({s.K.Merit.GetValueOrDefault("small")})");
        }

        // no pay: a town lost, only standing there, never there, not asked
        foreach (var (saw, fought, attackerWon, what) in new[] { (true, true, true, "the friend lost its town"), (true, false, false, "in the town, but no fight near the player"), (false, false, false, "never there") })
        {
            var n = Serving("small");
            var a = Battle(n, "big", "third", "T1", T1, OpKind.Siege);
            a.PlayerSaw = saw; a.PlayerFought = fought;
            n.K.AssaultEnded(n.G, a, T1, attackerWon);
            Check(n.K.Merit.GetValueOrDefault("small") == 0, $"no merit: {what}");
        }
        var q = Serving("small");
        q.K.AssaultEnded(q.G, new Assault { Nation = "big", Enemy = "third", Town = "T1", PlayerSaw = true, PlayerFought = true }, T1, false);
        Check(q.K.Merit.GetValueOrDefault("small") == 0, "a battle the nation did not ask about pays nothing");

        // on the road
        var road = Serving("small");
        var march = Battle(road, "big", "third", "T1", T1, OpKind.Siege);
        march.Broken = march.PlayerFought = true;
        road.K.AssaultEnded(road.G, march, T1, false);
        Check(road.K.Merit.GetValueOrDefault("small") == 30 && News(road, "for standing with the Third Realm on the road to Thirdton"), "the march on the friend broken on the road: merit_intercept, once");

        // changed sides since
        foreach (string now in new[] { "", "big", "third" })
        {
            var c = Serving("small");
            var a = Battle(c, "big", "third", "T1", T1, OpKind.Siege);
            a.PlayerSaw = a.PlayerFought = true;
            c.K.Serve(c.G, now);
            c.K.AssaultEnded(c.G, a, T1, false);
            Check(c.K.Merit.GetValueOrDefault("small") == 0 && c.K.Merit.GetValueOrDefault("third") == (now == "third" ? 30 : 0), $"now serving \"{now}\": no request merit (its own defence's only)");
        }

        // who is never asked
        Check(Battle(Serving(""), "big", "third", "T1", T1, OpKind.Siege).Friend == "", "serving no one: no request");
        Check(Battle(Serving("third"), "big", "third", "T1", T1, OpKind.Siege).Friend == "", "the served nation's own battle is no request");
        Check(Battle(Serving("small", new Options { HelpPowers = false }), "big", "third", "T1", T1, OpKind.Siege).Friend == "", "off: no request");
        Check(Battle(Serving("small"), "big", "third", "T1", T1, OpKind.Support).Friend == "", "a joint march is no request of its own");
        // the size of the friend: the Third Realm is 0.3 of the Big Realm, and the Small Realm may ally with it
        var tight = new InfluenceRules { FriendSmall = 0.2 };
        Check(Battle(Serving("small", influence: tight), "big", "third", "T1", T1, OpKind.Siege).Friend == "third", "a friend it may ally with is asked for whatever its size");
        var hostile = Serving("small");
        hostile.G.Hostility.Add(("SF", "TF"));
        Check(Battle(hostile, "big", "third", "T1", T1, OpKind.Siege).Friend == "", "people hostile to the served nation's own are never asked for");
        Check(Battle(Serving("small", influence: new InfluenceRules { FriendNever = ["third"] }), "big", "third", "T1", T1, OpKind.Siege).Friend == "", "nor one the rules name");
        var plain = Serving("small", influence: tight);
        plain.F.File.AllianceOptions.Clear();
        Check(Battle(plain, "big", "third", "T1", T1, OpKind.Siege).Friend == "", "one that is neither small nor of its cause is not");
        var t = Serving("small");
        Check(Battle(t, "big", "third", "T1", T1, OpKind.Siege).Friend == "third" && Battle(t, "big", "third", "T1", T1, OpKind.Raid).Friend == "", "not again the same day");
        Days(t, 4);
        Check(Battle(t, "big", "third", "T1", T1, OpKind.Raid).Friend == "third", "again after 4 days");
    }

    /// <summary>A real launch of the fake world: asked at its start, shown on the page, saved with it, paid at its end, one at a time.</summary>
    static void Whole()
    {
        var r = Make();
        r.K.Serve(r.G, "small");
        r.G.ForceRoll = 0;
        for (int i = 0; i < 30 && !r.W.Assaults.Any(x => x.Friend.Length > 0); i++) Pass(r, 12);
        var a = r.W.Assaults.FirstOrDefault(x => x.Friend.Length > 0);
        Check(a is { Friend: "third" } && News(r, "The Small Realm ask you to stand with the Third Realm"), "a real war operation of the friend is asked about");
        if (a is null) return;
        Check(r.W.Assaults.Count(x => x.Friend.Length > 0) == 1 && r.W.Hand(r.G).Friends.StartsWith("The Small Realm ask you to stand with the Third Realm at ", StringComparison.Ordinal), "one at a time, and the page shows it");
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, r.C, r.W, r.K);
        ms.Position = 0;
        var b = Make();
        b.G.GameHours = r.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, b.C, b.W, b.K);
        Check(notes.Count == 0 && b.W.Assaults.Any(x => x.Friend == "third" && x.Town == a.Town) && b.W.LastFriendAsk == r.W.LastFriendAsk && HashOf(r) == HashOf(b),
            $"the request survives the save ({string.Join("; ", notes)})");
    }

    /// <summary>Version 12 also says whether its wars have 3.20.0's numbers, so facts that add wars later still move an older save's.</summary>
    static void NoRequest()
    {
        var r = Serving("small");
        byte[] Save(Rig x) { var ms = new MemoryStream(); using (var b = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) x.W.Write(b); return ms.ToArray(); }
        Check(BitConverter.ToInt32(Save(r), 0) == 6, "before the first request the save is written as before");
        Battle(r, "big", "third", "T1", T1, OpKind.Siege);
        Check(BitConverter.ToInt32(Save(r), 0) == 12, "after it, version 12");
    }

    internal static int Run()
    {
        failures = passes = 0;
        Money();
        Requests();
        Whole();
        NoRequest();
        Console.WriteLine($"{passes} passed, {failures} failed (helping other powers)");
        return failures == 0 ? 0 : 1;
    }
}
