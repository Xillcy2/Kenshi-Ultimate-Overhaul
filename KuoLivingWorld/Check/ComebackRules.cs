using KuoLivingWorld;

namespace KuoLivingWorldCheck;

/// <summary>(3.18.0) A nation without a town returns (Comeback.cs), over the fake world of the other war rules: Testville is the First Realm's only
/// town, the Second Realm holds it, and each thing that must stop a rising does.</summary>
static class ComebackRules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "pass" : "FAIL")}  {what}");
        if (ok) passes++; else failures++;
    }

    sealed record Rig(FakeWar G, Chronicle C, Warfare W, Career K, Options O);

    static Rig Make(double chance = 0, bool taken = true, double roll = 0)
    {
        var o = new Options { ByStrength = false, Skirmishes = false };
        var facts = WarRulesCheck.Facts(chance);
        var g = new FakeWar { ForceRoll = roll };
        if (taken) g.SetMarker("CT", true);
        var c = new Chronicle(facts, ["T", "E"], () => o);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => o);
        c.Step(g);
        return new Rig(g, c, w, k, o);
    }

    static void Days(Rig r, int days) { for (int h = 0; h < days * 24; h++) { r.G.GameHours += 1; r.C.Step(r.G); r.W.Watch(r.G); } }
    static string Holder(Rig r) => r.C.HoldingNow(r.G, 0).Faction ?? "";
    static int Told(Rig r, string text) => r.C.News.Count(n => n.Text.Contains(text));
    static ulong HashOf(Rig r) { var h = new Meitou.Simulation.StateHasher(); r.W.Hash(ref h); return h.Value; }

    internal static int Run()
    {
        var a = Make();
        Days(a, 30);
        Check(Holder(a) == "F2" && Told(a, "The First Realm hold no town now. While Lord Lantern lives, their people wait for their hour.") == 1, "a nation loses its last town: told once, nothing for 30 days");
        Check(a.W.Lines(a.G).Any(l => l.Contains("they may rise")), "the Wars page says from when it may rise");
        Days(a, 2);
        Check(Holder(a) == "F1" && a.G.Unique("CT").State == 1 && Told(a, "The First Realm rise in Testville and drive out the Second Realm.") == 1, "then it rises in its own town");
        Check(a.W.Shielded("T") && a.W.LandlessSince("N1") < 0 && a.W.LossOf("N2") > 0, "the town is shielded, the clock is gone, the driven out garrison counts as a loss");

        var s = Make(chance: 1);
        Days(s, 32);
        s.K.Serve(s.G, "N2");
        Check(Holder(s) == "F1" && !s.W.CallTargets(s.G, "N2").Any(t => t.Town == "T"), "its enemy, at war with it every day, may not be called on it");
        int camps = s.G.Camps.Count(c => c.Target == 0);
        Days(s, 18);
        Check(s.G.Camps.Count(c => c.Target == 0) == camps, "and sends no army there while the shield lasts");
        Days(s, 8);
        Check(s.G.Camps.Count(c => c.Target == 0) > camps || s.W.CallTargets(s.G, "N2").Any(t => t.Town == "T") || s.W.MustersNow.Count > 0, "after 20 days the war goes on as before");

        var few = Make(roll: 0.9);
        Days(few, 60);
        Check(Holder(few) == "F2", "each day after the 30 is a roll, not a certainty");
        var off = Make();
        off.O.Comebacks = false;
        Days(off, 60);
        Check(Holder(off) == "F2" && Told(off, "hold no town") == 0, "setting off: nothing, and nothing told");
        var quick = Make();
        quick.O.ComebackDays = 5;
        Days(quick, 7);
        Check(Holder(quick) == "F1", "with 5 days in the settings it is back in a week");

        var dead = Make();
        Days(dead, 10);
        dead.G.Set("L1", 2);
        Days(dead, 40);
        Check(Holder(dead) == "F2" && Told(dead, "No one is left to lead the First Realm.") == 1, "its leader in a cell: no rising, told once");
        dead.G.Set("L1", 1);
        Days(dead, 25);
        Check(Holder(dead) == "F2", "freed: the days start again");
        Days(dead, 10);
        Check(Holder(dead) == "F1", "and then it rises");

        var here = Make();
        here.G.PlayerHere = true;
        Days(here, 45);
        Check(Holder(here) == "F2", "the player stands in the town: not there");
        here.G.PlayerHere = false; here.G.LoadedSites.Add(0);
        Days(here, 5);
        Check(Holder(here) == "F2", "the player is near enough to see it: not there");
        here.G.LoadedSites.Clear();
        Days(here, 2);
        Check(Holder(here) == "F1", "once they have left, it rises");

        var fief = Make();
        fief.K.Serve(fief.G, "N2");
        fief.K.Earn(fief.G, "N2", 5000, "for the check");
        fief.K.AssaultEnded(fief.G, new Assault { Nation = "N2", Faction = "F2", Town = "T", Enemy = "N1", PlayerSaw = true, Kind = OpKind.Siege }, 0, true);
        Days(fief, 45);
        Check(fief.K.Fiefs.Any(f => f.Town == "T") && Holder(fief) == "F2", "a town the player governs is never taken");

        var alive = Make(taken: false);
        Days(alive, 40);
        Check(alive.W.LandlessSince("N1") < 0 && Told(alive, "hold no town") == 0, "a nation with a town has no clock");

        // the save
        byte[] Bytes(Rig r) { var ms = new MemoryStream(); PoliticsSystem.WriteAll(ms, r.C, r.W, r.K); return ms.ToArray(); }
        int Version(Rig r) { var ms = new MemoryStream(); using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) r.W.Write(w); return BitConverter.ToInt32(ms.ToArray(), 0); }
        Rig Back(Rig r, byte[] b, out int notes)
        {
            var n = Make();
            foreach (var kv in r.G.Uniques) n.G.Uniques[kv.Key] = kv.Value;
            n.G.GameHours = r.G.GameHours;
            notes = PoliticsSystem.ReadAll(new MemoryStream(b), n.C, n.W, n.K).Count;
            return n;
        }
        var mid = Make();
        Days(mid, 20);
        var on = Back(mid, Bytes(mid), out int n1);
        Check(n1 == 0 && on.W.LandlessSince("N1") == mid.W.LandlessSince("N1") && HashOf(on) == HashOf(mid) && Version(mid) == 10, "a save keeps the clock (wars version 10) and hashes alike");
        Days(on, 12);
        Check(Holder(on) == "F1", "and the rising comes on its day after the load");
        var sh = Back(on, Bytes(on), out int n2);
        Check(n2 == 0 && sh.W.Shielded("T") && HashOf(sh) == HashOf(on), "a save keeps the shield");
        var old = Make();
        old.O.Comebacks = false;
        Days(old, 40);
        Check(Version(old) < 10 && Version(alive) < 10, "without a clock or a shield the block is the one 3.17.0 wrote");
        var up = Back(old, Bytes(old), out int n3);
        Days(up, 29);
        Check(n3 == 0 && Holder(up) == "F2", "an older save loads and its clock starts then");
        Days(up, 4);
        Check(Holder(up) == "F1", "and it returns about 30 days after the load");

        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      comeback rules: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
