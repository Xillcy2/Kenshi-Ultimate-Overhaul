using KuoLivingWorld;
using Meitou.Simulation;

namespace KuoLivingWorldCheck;

/// <summary>
/// (1.3.0) The player's fight in the war, over the hand checks' fake world (<see cref="HandRules"/>: the Big Realm at war with the Small and the Third
/// Realm; Bigwall, Bigkeep, Smallhold, Thirdton). A: merit for breaking a march on the road (the engine's defeat of a march whose lead squad it saw
/// fighting near the player) while serving the nation it marched on. B: the player's knock-outs and kills of a nation at war's soldiers are its
/// losses, once a man a day, at most player_loss_cap men a nation a day. C: a march with no man standing is broken (1.2.0 weighed it at the count the
/// engine gathered).
/// </summary>
static class InterceptRules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    const int S1 = 0, B1 = 1, T1 = 3;

    static HandRules.Rig Make(Options? o = null, InfluenceRules? influence = null, double roll = 0.999) => HandRules.Make(o, influence, roll);
    static void Pass(HandRules.Rig r, double hours) => HandRules.Pass(r, hours);
    static void Days(HandRules.Rig r, int days) => HandRules.Days(r, days);
    static bool News(HandRules.Rig r, string text) => HandRules.News(r, text);
    static int Count(HandRules.Rig r, string text) => HandRules.Count(r, text);

    /// <summary>The Big Realm's march on Thirdton (the first political day's roll passes; the world is quiet after), the player serving
    /// <paramref name="serve"/> ("" no one) with <paramref name="merit"/> merit there.</summary>
    static (HandRules.Rig R, FakeWar.Camp Camp) March(string serve = "third", int merit = 0, Options? o = null)
    {
        var r = Make(o, roll: 0.1);
        if (serve.Length > 0)
        {
            r.K.Serve(r.G, serve);
            if (merit != 0) r.K.Earn(r.G, serve, merit, "for the checks");
        }
        Pass(r, 17.2);
        r.G.ForceRoll = 0.999;
        var camp = r.G.Camps.First(cp => cp.Faction == "BF");
        return (r, camp);
    }

    /// <summary>The player's people fight the march's lead squad on the road (loaded; the engine marks the fight), then it falls (the engine's defeat).</summary>
    static void BreakIt(HandRules.Rig r, FakeWar.Camp camp, bool fought = true)
    {
        camp.Loaded = true;
        camp.FoughtPlayer = fought;
        Pass(r, 0.2);
        camp.Phase = 2;
        Pass(r, 0.2);
    }

    static void Blows(HandRules.Rig r, params PlayerBlow[] blows)
    {
        r.G.Blows.AddRange(blows);
        r.W.PlayerBlows(r.G, r.G.TakePlayerBlows());
    }

    static PlayerBlow Kill(ulong key, string faction = "BF") => new(key, faction, true);
    static PlayerBlow Down(ulong key, string faction = "BF") => new(key, faction, false);

    // ---------------------------------------------------------------- A: merit for breaking a march

    static void Breaking()
    {
        // 60. Broken on the road with the player fighting its lead squad, while serving the nation it marched on: merit_intercept, and a rank.
        var (m, camp) = March("third", 80);
        Check(camp.Target == T1 && m.W.Assaults.Any(a => a.Nation == "big" && a.Town == "T1" && a.AtTarget < 0), $"the Big Realm marches on Thirdton (target {camp.Target})");
        BreakIt(m, camp);
        Check(m.K.Merit.GetValueOrDefault("third") == 110 && News(m, "The Third Realm honour you for breaking the march of the Big Realm on Thirdton (+30 merit, 110 in all)."),
            $"breaking the march earns merit_intercept ({m.K.Merit.GetValueOrDefault("third")})");
        Check(News(m, "The Third Realm make you a Sergeant"), "and the merit that crosses a rank promotes");
        Check(News(m, "The assault of The Big Realm on Thirdton is broken before it can take the town.") && m.W.Lost == 1 && m.W.Breaks == 1,
            "the chronicle's news of the broken march stays, and it is a lost assault");
        Check(m.W.Lines(m.G).Any(l => l.StartsWith("Your fight: 1 march broken on the road", StringComparison.Ordinal)), "the Wars page counts the march you broke");

        // 61. The engine's mark seen at one look, the instance gone at the next (a load, a long tick): the merit is still given.
        var (g, gc) = March("third");
        gc.Loaded = true;
        gc.FoughtPlayer = true;
        Pass(g, 0.2);
        g.G.Camps.Remove(gc);
        Pass(g, 0.2);
        Check(g.K.Merit.GetValueOrDefault("third") == 30 && g.W.Assaults.Count(a => a.Nation == "big") == 0, "the mark is kept when the engine's instance is gone at the next look");

        // 62. Serving the attacker, serving another enemy of it, or serving no one: no merit.
        var (atk, ac) = March("big");
        BreakIt(atk, ac);
        Check(atk.K.Merit.Values.All(v => v == 0) && !News(atk, "for breaking the march"), "serving the nation that marched: nothing");
        var (other, oc) = March("small", o: new Options { HelpPowers = false });      // (3.23.0) with it on, a request may pay: FriendRules
        BreakIt(other, oc);
        Check(other.K.Merit.Values.All(v => v == 0), "serving another enemy of the marching nation: nothing");
        var (none, nc) = March("");
        BreakIt(none, nc);
        Check(none.K.Merit.Count == 0 && none.W.Breaks == 1, "serving no one: no merit (the Wars page still counts the march)");

        // 63. Broken without the engine's mark (the player was not there): nothing.
        var (away, wc) = March("third");
        BreakIt(away, wc, fought: false);
        Check(away.K.Merit.GetValueOrDefault("third") == 0 && away.W.Breaks == 0 && News(away, "is broken before it can take the town"), "a march broken without the player's fight: nothing");

        // 64. No double merit: a march that reaches the town, where the player holds it, earns merit_defence alone.
        var (def, dc) = March("third");
        def.G.PlayerSite = T1;
        dc.Phase = 1;
        dc.PhaseStart = def.G.GameHours;
        Pass(def, 0.2);
        dc.Loaded = true;
        dc.FoughtPlayer = true;
        dc.Standing = 0;
        Pass(def, 0.2);
        Check(def.K.Merit.GetValueOrDefault("third") == 30 && News(def, "for holding Thirdton") && !News(def, "for breaking the march") && def.W.Breaks == 0,
            $"a march cut down at the walls with the player in the town: merit_defence alone ({def.K.Merit.GetValueOrDefault("third")})");

        // 65. With the career off: nothing.
        var (off, fc) = March("third", o: new Options { CareerOn = false });
        BreakIt(off, fc);
        Check(off.K.Merit.Count == 0 && !News(off, "honour you"), "with the career off: nothing");

        // 66. A raid scattered on its way: merit_raid; a march broken after it reached the town (the player not in it): no intercept merit.
        var r = Make();
        r.K.Serve(r.G, "big");
        Days(r, 1);
        r.K.AssaultEnded(r.G, new Assault { Nation = "third", Faction = "TF", Enemy = "big", Town = "B1", Kind = OpKind.Raid, Broken = true, PlayerFought = true }, B1, false);
        Check(r.K.Merit.GetValueOrDefault("big") == 15 && News(r, "for scattering the raiders of the Third Realm on their way to Bigwall (+15 merit"), "a raid scattered on its way: merit_raid");
        r.K.AssaultEnded(r.G, new Assault { Nation = "third", Faction = "TF", Enemy = "big", Town = "B1", Kind = OpKind.Siege, Broken = true, PlayerFought = true, AtTarget = 30 }, B1, false);
        r.K.AssaultEnded(r.G, new Assault { Nation = "third", Faction = "TF", Enemy = "big", Town = "B1", Kind = OpKind.Siege, Broken = false, PlayerFought = true }, B1, false);
        Check(r.K.Merit.GetValueOrDefault("big") == 15, "a march broken at the walls, or one that turned back unbroken, gives no intercept merit");
    }

    // ---------------------------------------------------------------- B: the player's blows

    static void Fighting()
    {
        // 70. A kill: one man of the Big Realm's losses, the player's part of them.
        var m = Make();
        Days(m, 1);
        double l0 = m.W.LossOf("big");
        Blows(m, Kill(1001));
        Check(m.W.LossOf("big") == l0 + 1 && m.W.HandLossOf("big") == 1 && m.W.BlowsKilled == 1, $"a kill books one man ({m.W.LossOf("big")})");
        Blows(m, Kill(1010), Kill(1011));
        Check(m.W.Lines(m.G).Any(l => l.Contains("The Big Realm: strength", StringComparison.Ordinal) && l.Contains("3 lost to your blows", StringComparison.Ordinal)),
            "the Wars page shows the part of a nation's losses your blows made");
        Check(m.W.Lines(m.G).Any(l => l.StartsWith("Your fight: 0 marches broken on the road, 3 soldiers of nations at war killed", StringComparison.Ordinal)), "and your fight's tally");
        l0 += 2;
        // 71. A man knocked down and hit again while down: half a man, once.
        Blows(m, Down(1002));
        Blows(m, Down(1002), Down(1002));
        Check(m.W.LossOf("big") == l0 + 1.5 && m.W.BlowsDowned == 1, "a knock-out books half a man, once (hit again while down: nothing)");
        // 72. Knocked down, then killed: one man in all; killed, then hit again: nothing more.
        Blows(m, Down(1003));
        Blows(m, Kill(1003));
        Blows(m, Down(1003), Kill(1003));
        Check(m.W.LossOf("big") == l0 + 2.5, $"knocked down then killed: one man in all ({m.W.LossOf("big") - l0})");
        // 73. Not counted: the nation the player serves, a faction of no nation.
        var s = Make();
        s.K.Serve(s.G, "big");
        Days(s, 1);
        Blows(s, Kill(2001), Kill(2002, "XF"), Kill(2003, "PF"), Down(2004, "nobody"));
        Check(s.W.LossOf("big") == 0 && s.W.BlowMen == 0, "soldiers of the nation the player serves, and people of no nation at war, are not counted");
        Blows(s, Kill(2005, "SF"));
        Check(s.W.LossOf("small") == 1, "while serving one nation, its enemies' soldiers count");
        // 74. The cap: at most 20 men of one nation a day, said once; another nation has its own.
        var c = Make();
        Days(c, 1);
        Blows(c, [.. Enumerable.Range(0, 25).Select(i => Kill(3000 + (ulong)i))]);
        Check(c.W.BookedToday("big") == 20 && c.W.LossOf("big") == 20 && c.W.BlowsKilled == 20, $"25 kills in a day book 20 men ({c.W.LossOf("big")})");
        Check(Count(c, "Your fighting has cost the Big Realm 20 men of their strength today, as many as one day can.") == 1, "reaching the cap is news, once");
        Blows(c, Kill(3100, "TF"), Kill(3101, "TF"), Kill(3102, "TF"));
        Check(c.W.LossOf("third") == 3, "another nation's cap is its own");
        // 75. The next day: the losses heal as the others, and the player's blows count again.
        Days(c, 1);
        Check(Math.Abs(c.W.LossOf("big") - 18) < 1e-9 && Math.Abs(c.W.HandLossOf("big") - 18) < 1e-9, $"the next day 10% heals ({c.W.LossOf("big"):0.##})");
        Blows(c, Kill(3000), Kill(3200));
        Check(c.W.BookedToday("big") == 2 && Math.Abs(c.W.LossOf("big") - 20) < 1e-9, "a new day: the cap starts again, and a man counted yesterday counts again");
        // 76. Off: the setting, the wars, strength deciding the war.
        foreach (var (o, what) in new[] { (new Options { PlayerBlows = false }, "the setting"), (new Options { Wars = false }, "the wars"),
                                          (new Options { ByStrength = false }, "strength deciding the war") })
        {
            var x = Make(o);
            Days(x, 1);
            Blows(x, Kill(4001), Down(4002));
            Check(x.W.LossOf("big") == 0 && x.W.BlowMen == 0 && x.W.BlowsKilled == 0, $"with {what} off nothing is booked");
        }
        // 77. Determinism: the same blows in another order book the same.
        var d1 = Make();
        var d2 = Make();
        Days(d1, 1);
        Days(d2, 1);
        var blows = new[] { Down(5001), Kill(5001), Kill(5002, "TF"), Down(5003), Down(5004, "SF"), Kill(5003) };
        Blows(d1, blows);
        Blows(d2, [.. blows.Reverse()]);
        Check(HandRules.HashOf(d1) == HandRules.HashOf(d2) && d1.W.LossOf("big") == 2 && d2.W.LossOf("big") == 2, "blows in another order book the same");
        // 78. A posture the player's blows changed names them (a cap of 40 to do it in one day): the Small Realm rises against the bled Big Realm.
        var p = Make(influence: new InfluenceRules { PlayerLossCap = 40 });
        Days(p, 1);
        Blows(p, [.. Enumerable.Range(0, 40).Select(i => Kill(6000 + (ulong)i))]);
        Days(p, 1);
        Check(News(p, "With the Big Realm bled by the men you have cut down, the Small Realm now raid the Big Realm's towns."),
            $"a rise the player's blows made names them ({p.W.Ratio(p.G, "small", "big", p.O):0.000})");
        var was = new SideLook(Posture.Offensive, 100, 0, 0, 1, 0, 160, 0, 0, 1, 0);
        Check(Warfare.Cause(was, was with { Posture = Posture.Raiding, Loss = 20 }, rise: false) == (true, "losses"), "losses of other causes still read 'losses'");
        Check(Warfare.Cause(was, was with { Posture = Posture.Raiding, Loss = 20, Hand = 15 }, rise: false) == (true, "hand"), "a fall the player's blows made most names them");
        Check(Warfare.Cause(was, was with { Posture = Posture.Raiding, Loss = 20, Hand = 5 }, rise: false) == (true, "losses"), "a fall other losses made most names the losses");
        // 79. A march's men the player's blows booked are not booked again when it ends.
        var (h, hc) = March("");
        double h0 = h.W.LossOf("big");
        Blows(h, [.. Enumerable.Range(0, 10).Select(i => new PlayerBlow(7000 + (ulong)i, "BF", true, "BF", hc.Id))]);
        var march = h.W.Assaults.First(a => a.Nation == "big");
        Check(march.HandMen == 10, $"the blows on the march's men are its own ({march.HandMen})");
        hc.Phase = 2;
        Pass(h, 0.2);
        Check(Math.Abs(h.W.LossOf("big") - h0 - 15) < 1e-9, $"broken, it books half its men less the 10 already booked: 15 in all, not 25 ({h.W.LossOf("big") - h0})");
    }

    // ---------------------------------------------------------------- B2: (3.2.0) merit for soldiers

    static void Soldiers()
    {
        HandRules.Rig Serving(string nation, Options? o = null)
        {
            var r = Make(o);
            if (nation.Length > 0) r.K.Serve(r.G, nation);
            Days(r, 1);
            return r;
        }
        static int M(HandRules.Rig r, string nation) => r.K.Merit.GetValueOrDefault(nation);

        // 90. Serving the Small Realm (at war with the Big): 1 merit for every 2 men; a knock-out is half a man; the day's first point is news, once.
        var s = Serving("small");
        Blows(s, Kill(1));
        Check(M(s, "small") == 0, "one kill: no merit yet");
        Blows(s, Down(2));
        Check(M(s, "small") == 0, "and a knock-out (1.5 men): none yet");
        Blows(s, Kill(2));
        Check(M(s, "small") == 1, $"the man killed too (2 men): 1 merit ({M(s, "small")})");
        Check(Count(s, "The Small Realm honour you for beating soldiers of the Big Realm (+1 merit, 1 in all).") == 1, "the first point is news");
        Blows(s, Kill(1), Kill(2), Down(1));
        Check(M(s, "small") == 1, "the same men again today: nothing");
        Blows(s, Kill(3), Kill(4), Kill(5), Kill(6));
        Check(M(s, "small") == 3 && Count(s, "for beating soldiers of") == 1, $"6 men: 3 merit, and no more news ({M(s, "small")})");
        // 91. At most 5 a day from each nation; the next day it counts again.
        Blows(s, [.. Enumerable.Range(0, 30).Select(i => Kill(100 + (ulong)i))]);
        Check(M(s, "small") == 5, $"at most 5 a day ({M(s, "small")})");
        Days(s, 1);
        Blows(s, Kill(3), Kill(4));
        Check(M(s, "small") == 6, $"the next day counts again ({M(s, "small")})");
        // 92. Only the nation served, only for its own enemies: the Third Realm is no enemy of the Small.
        var t = Serving("small");
        Blows(t, [.. Enumerable.Range(0, 10).Select(i => Kill(200 + (ulong)i, "TF"))]);
        Check(t.W.LossOf("third") == 10 && t.K.Merit.Values.All(v => v == 0), "a nation at war, but not with the one served: its losses, no merit");
        // 93. Two enemies: each its own count.
        var two = Serving("big");
        Blows(two, [.. Enumerable.Range(0, 20).Select(i => Kill(300 + (ulong)i, i % 2 == 0 ? "SF" : "TF"))]);
        Check(M(two, "big") == 10, $"5 from each of two enemies ({M(two, "big")})");
        Blows(two, Kill(400), Kill(401));
        Check(M(two, "big") == 10, "the served nation's own soldiers: nothing");
        // 94. Serving no one, with the career off, with the setting off: nothing.
        foreach (var (who, o, what) in new[] { ("", new Options(), "serving no one"), ("small", new Options { PlayerBlows = false }, "the setting off"),
                                               ("small", new Options { ByStrength = false }, "strength off"), ("small", new Options { Wars = false }, "the wars off") })
        {
            var x = Serving(who, o);
            Blows(x, Kill(500), Kill(501), Kill(502), Kill(503));
            Check(x.K.Merit.Values.All(v => v == 0) && !News(x, "for beating soldiers"), $"{what}: no merit");
        }
        var co = new Options();
        var off = Serving("small", co);
        co.CareerOn = false;
        Blows(off, Kill(510), Kill(511));
        Check(off.W.LossOf("big") == 2 && M(off, "small") == 0, "the career off after enlisting: its losses, no merit");
        // 95. Enlisting in the middle of a day's fight: only the men after it pay.
        var mid = Serving("");
        Blows(mid, Kill(600), Kill(601), Kill(602), Kill(603));
        mid.K.Serve(mid.G, "small");
        Check(M(mid, "small") == 0, "the men before enlisting pay nothing");
        Blows(mid, Kill(604), Kill(605));
        Check(M(mid, "small") == 1, $"the two after pay 1 ({M(mid, "small")})");
        // 96. It promotes as any merit does, and the order of the blows changes nothing.
        var up = Serving("small");
        up.K.Earn(up.G, "small", 99, "for the checks");
        Blows(up, Kill(700), Kill(701));
        Check(M(up, "small") == 100 && News(up, "The Small Realm make you a Sergeant"), "soldiers' merit that crosses a rank promotes");
        var d1 = Serving("big");
        var d2 = Serving("big");
        var blows = new[] { Down(800, "SF"), Kill(800, "SF"), Kill(801, "TF"), Down(802, "SF"), Kill(803, "TF"), Kill(804, "SF") };
        Blows(d1, blows);
        Blows(d2, [.. blows.Reverse()]);
        Check(HandRules.HashOf(d1) == HandRules.HashOf(d2) && M(d1, "big") == 2, $"the same blows in another order give the same merit ({M(d1, "big")})");
        // 97. A save in the middle of the day: nothing is paid twice, and the half-earned point is kept.
        var a = Serving("small");
        Blows(a, Kill(900), Kill(901), Kill(902));
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, a.C, a.W, a.K);
        ms.Position = 0;
        var b = Make();
        foreach (var kv in a.G.Uniques) b.G.Uniques[kv.Key] = kv.Value;
        b.G.GameHours = a.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, b.C, b.W, b.K);
        Blows(b, Kill(900), Kill(901), Kill(902));
        Check(notes.Count == 0 && M(b, "small") == 1, $"loaded, the same men pay nothing more ({M(b, "small")})");
        Blows(b, Kill(903));
        Check(M(b, "small") == 2, $"loaded, the fourth man earns the second point ({M(b, "small")})");
    }

    // ---------------------------------------------------------------- C: the men still standing

    static void Standing()
    {
        // 80. No man of the march standing on the road (its squads died while loaded, then left the world): broken, the engine's campaign ended.
        var (m, camp) = March("");
        camp.Standing = 0;
        Pass(m, 0.2);
        Check(camp.EndedDefeat && m.W.Lost == 1 && News(m, "The assault of The Big Realm on Thirdton is broken before it can take the town."),
            "a march with no man standing is broken (1.2.0 weighed it at the count gathered)");
        // 81. The same at the walls.
        var (w, wc) = March("");
        wc.Phase = 1;
        wc.PhaseStart = w.G.GameHours;
        Pass(w, 0.2);
        wc.Standing = 0;
        Pass(w, 0.2);
        Check(wc.EndedDefeat && News(w, "The assault of The Big Realm on Thirdton is cut down at the walls."), "no man standing at the walls: cut down");
        // 82. While some stand, the march goes on.
        var (s, sc) = March("");
        sc.Standing = 3;
        Pass(s, 1);
        Check(!sc.EndedDefeat && s.W.Assaults.Any(a => a.Nation == "big"), "a march with men standing goes on");
    }

    // ---------------------------------------------------------------- saves

    static void Saves()
    {
        // 85. The version 4 block: the player's fight survives the save.
        var (a, ac) = March("");
        ac.Loaded = true;
        ac.FoughtPlayer = true;
        Pass(a, 0.2);
        Blows(a, Down(8001), Kill(8002), new PlayerBlow(8003, "BF", true, "BF", ac.Id));
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, a.C, a.W, a.K);
        ms.Position = 0;
        var b = Make();
        foreach (var kv in a.G.Uniques) b.G.Uniques[kv.Key] = kv.Value;
        b.G.GameHours = a.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, b.C, b.W, b.K);
        var bm = b.W.Assaults.FirstOrDefault(x => x.Nation == "big");
        Check(notes.Count == 0 && bm is { PlayerFought: true, HandMen: 1 } && b.W.BookedToday("big") == 2.5 && b.W.HandLossOf("big") == a.W.HandLossOf("big")
              && b.W.BlowsKilled == 2 && b.W.BlowsDowned == 1, $"the march's mark, its booked men, the day's count survive ({string.Join("; ", notes)})");
        Check(HandRules.HashOf(a) == HandRules.HashOf(b), "the loaded fight hashes as the saved one");
        Blows(b, Kill(8001), Kill(8002));
        Check(b.W.BookedToday("big") == 3, "loaded mid-day, a man counted before the save is not counted again (knocked down then killed: half a man more)");
        // 86. 1.2.0's version 3 wars block loads, with the fight empty.
        var v3 = new MemoryStream();
        using (var w = new BinaryWriter(v3, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(-PoliticsSystem.SaveVersion);
            w.Flush();
            a.C.Write(v3);
            w.Write(3); w.Write(true); w.Write(2); w.Write(1);   // 1.2.0's wars block: version 3, declared, 2 won, 1 lost
            for (int i = 0; i < 6; i++) w.Write(0);             // no assaults, next days, truces, defeats in a row, takings, ledger
            w.Write(1); w.Write("big"); w.Write(12.5);          // losses
            w.Write(0); w.Write(0);                             // pressure, plundered
            for (int i = 0; i < 6; i++) w.Write(0);             // the skirmish tallies
            for (int i = 0; i < 8; i++) w.Write(0);             // the hand: assaults' flags, looks, recruits, arms, alliances, focus, counted, captives
            for (int i = 0; i < 6; i++) w.Write(0);             // last call, calls, called won, joint marches, turns, rallied
            w.Write(0L); w.Write(0L);                           // recruits bought, money spent
            w.Flush();
            a.K.Write(w);
        }
        v3.Position = 0;
        var c = Make();
        var n3 = PoliticsSystem.ReadAll(v3, c.C, c.W, c.K);
        Check(n3.Count == 0 && c.W.Won == 2 && c.W.LossOf("big") == 12.5 && c.W.HandLossOf("big") == 0 && c.W.BlowsKilled == 0 && c.W.Breaks == 0,
            $"a 1.2.0 save's wars load, the fight empty ({string.Join("; ", n3)})");
        // 87. Determinism: the same world, march and blows give the same war.
        ulong Run1()
        {
            var (r, rc) = March("third");
            Blows(r, Down(9001), Kill(9002), new PlayerBlow(9003, "BF", true, "BF", rc.Id));
            BreakIt(r, rc);
            Days(r, 2);
            return HandRules.HashOf(r);
        }
        Check(Run1() == Run1(), "two runs of the same world, march and blows agree");
    }

    internal static int Run()
    {
        Breaking();
        Fighting();
        Soldiers();
        Standing();
        Saves();
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      intercept: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
