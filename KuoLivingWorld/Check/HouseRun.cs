using Meitou.Data.Save;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using Meitou.Simulation.Crime;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// house &lt;order.json&gt; (3.20.0): with the code mod as it ships, in a real new game: the player's own goods (Household), a visitor locked in, a guard
/// with neither gear nor skill made afresh when the town loads again (GuardRepair; a guard only robbed is left alone), and an old weapon's maker.
/// </summary>
static class HouseRun
{
    static World? s_current;
    internal static int Run(string[] args)
    {
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        LoadOrderEntry Entry(JsonElement m) => new(m.GetProperty("name").GetString()!, Path.GetFullPath(m.GetProperty("path").GetString()!));
        var lo = LoadOrder.BaseGame(install);
        bool code = !args.Contains("--nocode"), kuoData = !args.Contains("--nokuo");
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(Entry));
        if (kuoData) lo.Entries.Add(Entry(order.GetProperty("kuo")));
        string kuo = Path.GetFullPath(order.GetProperty("kuo").GetProperty("path").GetString()!);
        var mod = new ModInfo(Path.GetFileName(Path.GetDirectoryName(kuo)!), kuo, ModSource.Local);
        ModHost? host = null;
        var db = code && kuoData ? GameDatabase.Load(lo, d => { host = ModHost.Prepare([mod]); host.EditData(d, new HashSet<string>(StringComparer.Ordinal) { mod.Name }); }) : GameDatabase.Load(lo);
        bool Part(string x) => args.Length < 2 || args[1] == x;
        Determinism.WithSight = Part("inside");
        var setup = Determinism.SetupFrom(install, lo, db);
        host?.Start(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        { SynchronousPaths = true, Extensions = host?.Simulation, Population = new PopulationSettings { Background = false } }).Systems;
        using var w = new World(new WorldSettings { Seed = 1, Threads = 4, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        s_current = w;
        setup.Data.Relations.Reset();
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();
        var you = JailRun.Player(w);
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        int fails = 0;
        void Line(bool ok, string what) { if (!ok) fails++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }
        var sys = w.Systems.First(x => x.GetType().FullName == "KuoLivingWorld.PoliticsSystem"); var asm = sys.GetType().Assembly;
        var optT = asm.GetType("KuoLivingWorld.Options")!; var live = optT.GetField("Live", Any)!.GetValue(null)!;
        void Set(string name, bool v) { optT.GetProperty(name)!.SetValue(live, v); optT.GetMethod("Take", Any)!.Invoke(null, null); JailRun.Until(w, 0.2, () => false); }
        void Go(Vector3 to)
        {
            var g = new Vector3(to.X, setup.Walk.GroundHeight(to.X, to.Z), to.Z);
            w.Commands.Enqueue(new DebugTeleport(you, g) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(g) { Tick = w.Tick });
            JailRun.Until(w, 0.5, () => false);
        }
        int Site(string name) => Enumerable.Range(0, setup.Data.Sites.Count).First(x => setup.Data.Sites[x].Record.Name == name);
        var crimes = w.SystemOf<CrimeSystem>()!; var rel = setup.Data.Relations;

        // 1. the player's own goods
        var my = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetType("KuoMyFaction.Ids") != null).GetType("KuoMyFaction.Ids")!;
        int mine = rel.IndexOf((string)my.GetField("Faction", Any)!.GetValue(null)!);
        w.Characters.TryResolveNext(you[0], out int me);
        bool Crime(int who, CrimeCode code, int victim)
        {
            w.Characters.Cold(who)!.Pending = null;
            bool set = crimes.SetPending(w, who, code, victim, CharacterId.None, CrimeSystem.MinTimer);
            w.Characters.Cold(who)!.Pending = null;
            return set;
        }
        Line(mine >= 0, $"the player's power is faction {mine}");
        if (Part("goods"))
        {
        //GOODS
        CrimeCode[] goods = [CrimeCode.Theft, CrimeCode.Looting, CrimeCode.Burglary, CrimeCode.Trespassing, CrimeCode.CropTheft];
        Line(goods.All(c => !Crime(me, c, mine)), "taking, looting, breaking in, entering, picking crops of your own power: no crime");
        Line(Crime(me, CrimeCode.Assault, mine) && Crime(me, CrimeCode.Kidnapping, mine), "striking and kidnapping its people: still crimes");
        int hn = rel.IndexOf("1083-gamedata.base");
        Line(goods.All(c => Crime(me, c, hn)), "the same against the Holy Nation: crimes as ever");
        Set("OwnGoods", false); Line(goods.All(c => Crime(me, c, mine)), "  setting off: crimes against your own power again"); Set("OwnGoods", true);
        Line(goods.All(c => !Crime(me, c, mine)), "  on again: none");

        }
        // 2. locked in
        if (Part("inside"))
        {
        int hub = Site("The Hub"); var at = setup.Data.Sites[hub].Position; Go(at);
        int inside = 0, outside = 0, wrong = 0, war = 0, booked = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            Set("LockedInVisitors", pass == 0);
            for (int i = 0; i < w.Characters.HighWater; i++)
            {
                if (!w.Characters.Next[i].Alive || w.Characters.Cold(i) is not { IsPlayer: false, IsImprisoned: false } c || c.Fighter?.IsAnimal == true || c.Pending is not null) continue;
                int owner = Enumerable.Range(0, rel.Count).FirstOrDefault(f => f != c.Faction && !crimes.Factions.Lawless(f) && !rel.IsHostile(c.Faction, f) && !rel.IsHostile(f, c.Faction), -1);
                int foe = Enumerable.Range(0, rel.Count).FirstOrDefault(f => f != c.Faction && !crimes.Factions.Lawless(f) && rel.IsHostile(c.Faction, f), -1);
                if (owner < 0) continue;
                bool within = w.Sight.BuildingOf(i) is not null;
                if (pass == 0)
                {
                    if (within) { inside++; if (Crime(i, CrimeCode.Burglary, owner)) wrong++; if (foe >= 0 && Crime(i, CrimeCode.Burglary, foe)) war++; }
                    else if (Crime(i, CrimeCode.Burglary, owner)) outside++;
                }
                else if (within && Crime(i, CrimeCode.Burglary, owner)) booked++;
            }
            if (pass == 0) { Line(inside > 3 && wrong == 0, $"The Hub: {inside} people inside buildings: none is a burglar for getting out"); Line(outside > 0 && war > 0, $"  {outside} people outside are, breaking in; so are {war} inside an enemy's house"); }
            else Line(booked > 3, $"  setting off: the game books {booked} of them (the rest it never books)");
        }
        Set("LockedInVisitors", true);

        }
        // 3. guards with neither gear nor skill
        if (Part("guards"))
        {
        var fix = asm.GetType("KuoLivingWorld.GuardRepair")!; int Remade() => (int)fix.GetField("Remade", Any)!.GetValue(null)!;
        int sq = Site("Squin"); var at = setup.Data.Sites[sq].Position;
        List<int> Guards()
        {
            var l = new List<int>();
            for (int i = 0; i < w.Characters.HighWater; i++)
                if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: false } c && c.NpcClass is FundamentalType.Military or FundamentalType.LawEnforcement
                    && Vector3.Distance(w.Characters.Next[i].Position, at) < 4000 && c.SquadId >= 0 && c.Inventory is not null && c.Stats is not null) l.Add(i);
            return l;
        }
        int Bare() => Guards().Count(i => !w.Characters.Cold(i)!.Inventory!.Items.Any(x => x.Section != "main"));
        void Strip(int i, bool skill)
        {
            var c = w.Characters.Cold(i)!; c.Inventory!.Items.RemoveAll(x => x.Section != "main");
            if (skill) foreach (var st in Enum.GetValues<StatsEnumerated>().Distinct()) try { c.Stats![st] = 1; } catch (ArgumentOutOfRangeException) { } catch (IndexOutOfRangeException) { }
        }
        var away = at + new Vector3(60000, 0, 0);
        Go(at); Go(away); Go(at);
        int whole = Guards().Count, r0 = Remade();
        Line(whole > 5 && Bare() == 0 && r0 == 0, $"Squin left and seen again: {whole} soldiers, none bare, none made afresh");
        foreach (int i in Guards().Take(3)) Strip(i, skill: false);
        Go(away); Go(at);
        Line(Remade() == 0, $"three guards robbed (their skill left): not made afresh ({Bare()} bare)");
        Set("RepairGuards", false);
        foreach (int i in Guards().Take(4)) Strip(i, skill: true);
        Go(away); Go(at);
        int bare = Bare(); Line(bare >= 3 && Remade() == 0, $"setting off, four with neither gear nor skill: they stay so ({bare} bare)");
        Set("RepairGuards", true);
        Go(away); Go(at);
        Line(Remade() > 0 && Guards().Count(i => w.Characters.Cold(i)!.Stats![StatsEnumerated.MeleeAttack] <= 2) == 0, $"on: {Remade()} squad(s) made afresh; {Guards().Count} soldiers, {Bare()} bare (robbed ones apart), none at 1");

        }
        // 4. an old weapon's maker
        if (Part("makers"))
        {
        var merged = FactsFile.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(kuo)!, "kuo-world.json"))).MergedMakers;
        var weapon = setup.Db.OfType(Meitou.Data.Fcs.FcsRecordType.Weapon).First().StringId;
        var itemOf = HarmonyLib.AccessTools.Method("Meitou.Simulation.Saving.SavedKit:ItemOf");
        var factory = setup.Data.Items;
        int right = merged.Count(m => itemOf.Invoke(null, [new SaveItem { BaseId = weapon, CompanyId = m.Key, Section = "main" }, factory]) is ItemInstance x && x.CompanyId == m.Value
            && setup.Db.Find(m.Value) is not null && setup.Db.Find(m.Key) is null);
        Line(merged.Count > 0 && right == merged.Count, $"{right} of {merged.Count} old makers' weapons load with the maker that stayed");
        }
        Console.WriteLine($"house: {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}
