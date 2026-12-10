using System.Numerics;
using KuoLivingWorld;
using Meitou.Simulation;

namespace KuoLivingWorldCheck;

/// <summary>(KUO Standalone, Task 2.7b) The chronicle keeps every tracked site through a save, also two sites placed from the same town record (the
/// base game places 40631-Newwworld.mod on 8 sites): it saved a site by its record and read it back to the first site with that record, so the
/// others lost what the player had seen and a "You find ... as it is now" line was written for each of them at every load.</summary>
static class ChronicleSites
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    /// <summary>Three sites: 0 and 2 are both placed from the town record T (2 shows its ruins), 1 is another town's.</summary>
    sealed class TwinGame : IPolitics
    {
        public double GameHours { get; set; } = 7;
        public long UniquesVersion => 1;
        public (byte State, bool Player) Unique(string id) => ((byte)1, false);
        public bool Known(string id) => true;
        public int SiteCount => 3;
        public string SiteRecord(int site) => site == 1 ? "OTHER" : "T";
        public string SiteCurrent(int site) => site switch { 0 => "T", 2 => "RUIN", _ => "OTHER" };
        public string? SiteNext(int site) => null;
        public Vector3 SitePosition(int site) => new(site * 1000, 0, 0);
        public void SetMarker(string id, bool dead) { }
    }

    static readonly string[] Records = ["T", "OTHER", "T"];

    static Chronicle Make(Options o) => new(Rules.Facts(), Records, () => o);

    static ulong HashOf(Chronicle c)
    {
        var h = new StateHasher();
        c.Hash(ref h);
        return h.Value;
    }

    static void Hours(Chronicle c, TwinGame g, int n)
    {
        for (int i = 0; i < n; i++) { g.GameHours += 1; c.Step(g); }
    }

    /// <summary>A save as the chronicle wrote it before Task 2.7b: each site by its record alone, so two sites of one record have the same key.</summary>
    static MemoryStream OldFormat(string site2Key)
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Chronicle.SaveVersion); w.Write(true); w.Write(30L); w.Write(1);
            w.Write(1); w.Write("L"); w.Write((byte)1); w.Write(false);
            w.Write(2);
            w.Write("T"); w.Write("T"); w.Write("T"); w.Write(0);
            w.Write(site2Key); w.Write("RUIN"); w.Write("RUIN"); w.Write(0);
            w.Write(0);
            w.Write(1); w.Write(0); w.Write(7); w.Write((byte)NewsKind.Note); w.Write("The chronicle begins."); w.Write("T");
        }
        ms.Position = 0;
        return ms;
    }

    internal static int Run()
    {
        failures = passes = 0;
        var o = new Options();
        var g = new TwinGame();
        var c = Make(o);
        c.Step(g);
        Hours(c, g, 30);
        Check(c.Tracked.Count == 2 && c.Tracked[0] == 0 && c.Tracked[1] == 2, "two tracked sites share the town record T");
        int seenBefore = c.News.Count(n => n.Kind == NewsKind.Seen);

        // a save and a load: the same hash, each site's own state, and no news at the next hours
        var ms = new MemoryStream();
        c.Write(ms);
        ms.Position = 0;
        var c2 = Make(o);
        Check(c2.Read(ms) is null, "the save reads back");
        Check(HashOf(c2) == HashOf(c), "the loaded chronicle hashes as the saved one (both sites of T keep what was seen)");
        Check(c2.HoldingToday(2).Condition == "ruined" && c2.HoldingToday(0).Condition == "normal", "each site of T keeps its own state");
        var g2 = new TwinGame { GameHours = g.GameHours };
        Hours(c2, g2, 3);
        Hours(c, g, 3);
        Check(c2.News.Count(n => n.Kind == NewsKind.Seen) == seenBefore, "no 'You find ... as it is now' line after the load");
        Check(HashOf(c2) == HashOf(c), "after the load both go on the same way");

        string text = System.Text.Encoding.UTF8.GetString(ms.ToArray());
        Check(text.Contains("T|1/2") && !text.Contains("T|0/"), "the second site of T is saved as T|1/2, the first as T alone");
        var single = new Chronicle(Rules.Facts(), ["T", "OTHER"], () => o);
        single.Step(new TwinGame());
        var ms1 = new MemoryStream();
        single.Write(ms1);
        Check(!System.Text.Encoding.UTF8.GetString(ms1.ToArray()).Contains('|'), "sites that share no record are saved by their record alone, as before");

        // a save made when only one site of T was placed (another mod moved the layout): the second key's count no longer holds, so it is dropped
        var ms2 = new MemoryStream();
        c.Write(ms2);
        ms2.Position = 0;
        var one = new Chronicle(Rules.Facts(), ["T", "OTHER", "X"], () => o);
        string? r1 = null;
        Exception? e1 = null;
        try { r1 = one.Read(ms2); } catch (Exception e) { e1 = e; }
        Check(e1 is null && r1 is null, $"a save read where the record has fewer sites loads without a crash ({e1?.GetType().Name})");
        ms2.Position = 0;
        var three = new Chronicle(Rules.Facts(), ["T", "OTHER", "T", "T"], () => o);
        Check(three.Read(ms2) is null && three.HoldingToday(2).Condition == "normal" && three.HoldingToday(3).Condition == "normal",
              "a save read where the record has more sites: the second site's state is dropped, not given to whichever site is second now");

        // an old-format save: both sites saved as T; it loads without a crash (the second site's state may be lost, the rest is kept)
        foreach (var key in new[] { "T", "T|2/2", "T|1/3", "T|x", "T|", "|1/2", "T|-1/2", "T|x/2", "T|1/x", "T|1/", "T|99999999999/2" })
        {
            var old = Make(o);
            string? note = null;
            Exception? err = null;
            try { note = old.Read(OldFormat(key)); } catch (Exception e) { err = e; }
            Check(err is null && note is null, $"a save with the site key '{key}' loads without a crash ({err?.GetType().Name}: {err?.Message})");
            Check(old.News.Count == 1 && old.News[0].Site == 0, $"  and keeps its news ('{key}')");
            Check(old.HoldingToday(0).Condition is "normal" or "ruined", $"  and the first site's state ('{key}')");
        }
        var oldT = Make(o);
        oldT.Read(OldFormat("T"));
        Check(oldT.HoldingToday(2).Condition == "normal", "an old-format save gives the second site of T no saved state (it starts from the game's)");

        Console.WriteLine($"chronicle sites: {passes} pass, {failures} fail");
        return failures == 0 ? 0 : 1;
    }
}
