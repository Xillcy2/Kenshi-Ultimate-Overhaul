using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Gameplay.Economy;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// ease &lt;order.json&gt; (3.14.0): UWE's grind by the player's choice (UweEase), on the edition's own records, asked through the engine's own readers:
/// with every setting off nothing differs from UWE; each setting changes what it names and nothing else.
/// </summary>
static class EaseRun
{
    static int fails, passes;
    static void Line(bool ok, string what) { if (ok) passes++; else fails++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }

    sealed record Shot(Dictionary<string, MachineData> Machines, Dictionary<string, ResearchData> Research, Dictionary<string, Dictionary<string, float>> Prices);

    static Shot Take(GameDatabase db) => new(
        db.OfType(FcsRecordType.Building).Select(b => MachineData.From(db, b)).OfType<MachineData>().ToDictionary(m => m.Id),
        ResearchData.LoadAll(db).ToDictionary(r => r.Id),
        db.OfType(FcsRecordType.ItemsCulture).ToDictionary(c => c.StringId, c => new Dictionary<string, float>(TradeCulture.From(db, [new RecordLink(c.StringId, 0, 0, 0)])!.Prices)));

    static string Cost(ResearchData r) => string.Join(",", r.Cost.Select(c => $"{c.Item1}x{c.Item2}"));
    static int Books(ResearchData r) => r.Cost.Where(c => c.Item1 == UweEase.AncientBook).Sum(c => c.Item2);
    static string Others(ResearchData r) => string.Join(",", r.Cost.Where(c => c.Item1 != UweEase.AncientBook).Select(c => $"{c.Item1}x{c.Item2}"));

    internal static int Run(string[] args)
    {
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var lo = LoadOrder.BaseGame(GameInstall.Open(order.GetProperty("install").GetString()!));
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Append(order.GetProperty("kuo"))
            .Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, Path.GetFullPath(m.GetProperty("path").GetString()!))));
        var db = GameDatabase.Load(lo);
        var harmony = new Harmony("kuo.check.ease");
        var uwe = Take(db);

        (Shot, string) With(Action<Options> set)
        {
            var o = new Options();
            set(o);
            string said = UweEase.Install(harmony, db, o);
            try { return (Take(db), said); }
            finally { harmony.UnpatchAll(harmony.Id); UweEase.Install(harmony, db, new Options()); }
        }
        List<string> Machines(Shot s) => uwe.Machines.Values.Where(m => { var n = s.Machines[m.Id]; return n.Stat != m.Stat || n.Rate != m.Rate || n.OutputValue != m.OutputValue; }).Select(m => m.Id).ToList();
        List<string> Research(Shot s) => uwe.Research.Values.Where(r => Cost(r) != Cost(s.Research[r.Id])).Select(r => r.Id).ToList();
        List<(string, string)> Prices(Shot s) => uwe.Prices.SelectMany(c => c.Value.Where(p => s.Prices[c.Key][p.Key] != p.Value).Select(p => (c.Key, p.Key))).ToList();

        // (3.15.0) locks and loot
        var peoples = db.OfType(FcsRecordType.Faction).Select(FactionData.From).ToList();
        int[] Rolls() => [.. peoples.SelectMany(f => Enumerable.Range(0, 40).Select(i => Meitou.Simulation.Locks.FixtureRegistry.RollLevel(7, "chest" + i, f, 0, false)))];
        double Mean(int[] r, string id) { int k = peoples.FindIndex(f => f.Id == id); return k < 0 ? -1 : r.Skip(k * 40).Take(40).Average(); }
        PriceConstants Sell() => PriceConstants.FromDatabase(db);
        var (locks0, sell0) = (Rolls(), Sell());
        (int[], PriceConstants) Theft(Action<Options> set)
        {
            var o = new Options(); set(o);
            UweEase.Install(harmony, db, o);
            try { return (Rolls(), Sell()); } finally { harmony.UnpatchAll(harmony.Id); UweEase.Install(harmony, db, new Options()); }
        }
        var (locksOff, sellOff) = Theft(_ => { });
        Line(locksOff.SequenceEqual(locks0) && sellOff == sell0, "locks and loot, settings off: nothing differs");
        var (locksOn, sellL) = Theft(o => o.BaseLocks = true);
        var (locksP, sellOn) = Theft(o => o.BaseLoot = true);
        if (db.Find(UweEase.Marker) is null) Line(locksOn.SequenceEqual(locks0) && sellOn == sell0, "  without UWE they do nothing");
        else
        {
            const string UC = "defaultEmpireFactionSID", HN = "1083-gamedata.base";
            Line(Mean(locks0, UC) > 60 && Mean(locksOn, UC) is > 20 and < 45 && Mean(locksOn, HN) < 35, $"locks: a United Cities chest rolls {Mean(locks0, UC):0} on average with UWE, {Mean(locksOn, UC):0} with the setting; the Holy Nation {Mean(locks0, HN):0} and {Mean(locksOn, HN):0}");
            var stale = UweEase.Locks.Where(l => peoples.FirstOrDefault(f => f.Id == l.Key) is not { } f || f.DoorsLockLevel != l.Value.Level || f.LockLevelRandom != l.Value.Random).Select(l => l.Key).ToList();
            Line(stale.Count == 0, $"  every one of the {UweEase.Locks.Count} peoples in the list has the lock level the list says ({string.Join(", ", stale)})");
            bool rest = Enumerable.Range(0, peoples.Count).Where(k => !UweEase.Locks.ContainsKey(peoples[k].Id)).All(k => locksOn.AsSpan(k * 40, 40).SequenceEqual(locks0.AsSpan(k * 40, 40)));
            Line(rest && sellL == sell0, $"  the other {peoples.Count - UweEase.Locks.Count} peoples' locks and every price as before");
            Line(sellOn.LootPriceMult == 0.5f && sellOn.LootPriceMultGear == 0.25f && sellOn with { LootPriceMult = sell0.LootPriceMult, LootPriceMultGear = sell0.LootPriceMultGear } == sell0 && locksP.SequenceEqual(locks0),
                $"loot: {sell0.LootPriceMult:0.##} and {sell0.LootPriceMultGear:0.##} of the price become 0.5 and 0.25, and nothing else");
        }

        // the rescue raids read from this edition's data
        var rescues = RescueGate.Read(db);
        Line(rescues.Count > 0 && rescues.Values.All(l => db.Find(l) is { Type: FcsRecordType.Character }), $"rescue raids: {rescues.Count}, each with its leader");

        var (off, offSaid) = With(_ => { });
        Line(Machines(off).Count + Research(off).Count + Prices(off).Count == 0, $"every setting off: nothing differs ({offSaid})");
        if (db.Find(UweEase.Marker) is null)
        {
            var (none, said) = With(o => { o.SmithBenches = o.BaseCopper = true; o.AncientBooks = UweEase.BooksFewer; });
            Line(Machines(none).Count + Research(none).Count + Prices(none).Count == 0, $"without UWE the settings do nothing ({said})");
        }
        else
        {
            var (a, _) = With(o => o.SmithBenches = true);
            var am = Machines(a);
            Line(am.Count == 3 && am.All(id => uwe.Machines[id].Stat == 3 && a.Machines[id].Stat == 8 && a.Machines[id].Rate == uwe.Machines[id].Rate) && Research(a).Count + Prices(a).Count == 0,
                $"armour smithing: {string.Join(", ", am.Select(id => uwe.Machines[id].Name))}, and nothing else");
            var (b, bSaid) = With(o => o.BaseCopper = true);
            var bm = Machines(b);
            var copper = uwe.Machines.Values.Where(m => m.Functionality == UweEase.CopperMine).Select(m => m.Id).ToHashSet();
            Line(copper.Count > 0 && copper.SetEquals(bm) && bm.All(id => Math.Abs(b.Machines[id].Rate / uwe.Machines[id].Rate - 72f / 43) < 1e-3 && b.Machines[id].Stat == uwe.Machines[id].Stat),
                $"copper: {bm.Count} copper mines and drills x1.67, and no other machine ({bSaid})");
            var bp = Prices(b);
            Line(bp.Count > 0 && bp.All(p => p.Item2 == UweEase.Copper && b.Prices[p.Item1][p.Item2] == 1 && uwe.Prices[p.Item1][p.Item2] < 1) && Research(b).Count == 0
                && b.Prices.Values.All(c => !c.TryGetValue(UweEase.Copper, out float v) || v >= 1), $"copper: full price in {bp.Count} trade cultures that paid less, dearer ones kept, no other price");
            foreach (var (mode, ids) in new[] { (UweEase.BooksStorage, UweEase.Storage), (UweEase.BooksEarly, UweEase.Early) })
            {
                var (s, _) = With(o => o.AncientBooks = mode);
                var rs = Research(s);
                Line(ids.SetEquals(rs) && rs.All(id => Books(s.Research[id]) == 0 && s.Research[id].Cost.Count > 0 && Others(s.Research[id]) == Others(uwe.Research[id])) && Machines(s).Count + Prices(s).Count == 0,
                    $"books, {mode}: {rs.Count} research without ancient books, {rs.Sum(id => Books(uwe.Research[id]))} books fewer, their other costs kept");
            }
            var (h, _) = With(o => o.AncientBooks = UweEase.BooksFewer);
            var vanilla = uwe.Research.Values.Where(r => Books(r) > 0 && !UweEase.Early.Contains(r.Id) && !UweEase.Late.Contains(r.Id)).ToList();
            Line(UweEase.Early.All(id => Books(h.Research[id]) == 0) && UweEase.Late.All(id => Books(h.Research[id]) == (Books(uwe.Research[id]) + 1) / 2 && Others(h.Research[id]) == Others(uwe.Research[id]))
                && vanilla.All(r => Cost(h.Research[r.Id]) == Cost(r)),
                $"books, {UweEase.BooksFewer}: UWE's {UweEase.Early.Concat(UweEase.Late).Sum(id => Books(uwe.Research[id]))} ancient books become {UweEase.Late.Sum(id => Books(h.Research[id]))}; {vanilla.Count} base game research unchanged ({vanilla.Sum(Books)} books)");
        }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}      ease: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>The engine's own campaign gate asked about <paramref name="leader"/>'s first rescue raid.</summary>
    internal static bool GateSays(Meitou.Simulation.World w, GameDatabase db, string leader)
    {
        string raid = RescueGate.Read(db).First(r => r.Value == leader).Key;
        var pop = w.Systems.OfType<PopulationSystem>().First();
        var campaign = typeof(PopulationSystem).GetMethod("CampaignOf", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)!.Invoke(pop, [raid]);
        return (bool)AccessTools.Method(typeof(PopulationSystem), "WorldStatesPass", [typeof(Meitou.Simulation.World), typeof(CampaignData), typeof(CampaignTown)])!.Invoke(pop, [w, campaign, CampaignTown.None])!;
    }
}
