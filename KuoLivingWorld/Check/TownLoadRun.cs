using System.Numerics;
using System.Text.Json;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Save;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace KuoLivingWorldCheck;

/// <summary>
/// (2.1.2, a Discord report of 2026-11-26: "quite a few missing shopkeepers in Squin") A town's own people across a save and a load, headless,
/// with the overhaul's code mod from the folder the order names: a save loaded, the player taken to the town (a few game hours), the town's people
/// counted by squad template; that world saved, the save loaded again with the player still there, the people counted again. Every template the
/// town had before the save must still be there after the load (the engine keeps a town's saved squads; only a change of holder sends any away).
/// Nothing is written but the console.
/// </summary>
static class TownLoadRun
{
    static World? s_current;

    internal static int Run(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("townload <order.json> <save folder> [--town <name>] [--hours h]"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        string save = Path.GetFullPath(args[1]);
        string townName = "Squin";
        double hours = 3;
        for (int i = 2; i + 1 < args.Length; i++)
        {
            if (args[i] == "--town") townName = args[++i];
            else if (args[i] == "--hours") hours = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
        }
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        string kuoPath = kuo.GetProperty("path").GetString()!;
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuoPath));
        var setup = Determinism.LoadSetup(install, lo);
        var folder = Path.GetDirectoryName(kuoPath)!;
        var mod = new ModInfo(Path.GetFileName(folder), kuoPath, ModSource.Local);
        var mods = ModHost.Load(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        foreach (var notice in mods.Notices) Console.WriteLine($"mods      {notice}");
        if (mods.Mods.Count == 0) { Console.Error.WriteLine("the code mod did not load"); return 1; }
        var site = setup.Data.Sites.FirstOrDefault(s => string.Equals(s.Record.Name, townName, StringComparison.OrdinalIgnoreCase));
        if (site is null) { Console.Error.WriteLine($"no placed town {townName}"); return 2; }
        Console.WriteLine($"case      {site.Record.Name} ({site.Record.Id}), code mod from {folder}");

        var (w1, loaded1) = Open(setup, mods, SaveGame.Load(SaveFolder.Open(save)), "world 1");
        Go(setup, w1, site.Position);
        Until(w1, hours);
        var before = Count(setup, w1, site, "world 1, town visited");
        var s1 = SaveCapture.Capture(w1, setup.Data, new SaveClock((int)(w1.GameHours / 24), (int)(w1.GameHours % 24), 0), loaded1);
        mods.CaptureSaveData(w1, s1.ModData);
        w1.Dispose();

        var (w2, _) = Open(setup, mods, s1, "world 2");
        Go(setup, w2, site.Position);
        Until(w2, hours);
        var after = Count(setup, w2, site, "world 2, the save of world 1 loaded, town visited");
        w2.Dispose();

        int fails = 0;
        foreach (var (t, n) in before.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            int m = after.GetValueOrDefault(t);
            bool ok = m > 0;
            if (!ok) fails++;
            Console.WriteLine($"{(ok ? "ok  " : "GONE")}      {t}: {n} before the save, {m} after the load");
        }
        foreach (var (t, n) in after.Where(x => !before.ContainsKey(x.Key))) Console.WriteLine($"new       {t}: {n} after the load");
        Console.WriteLine(fails == 0 ? $"PASS      every squad template of {site.Record.Name} is still there after a save and load ({before.Count})"
                                     : $"FAIL      {fails} of {before.Count} squad templates of {site.Record.Name} are gone after a save and load");
        return fails == 0 ? 0 : 1;
    }

    static (World World, LoadedSave Loaded) Open(Determinism.Setup setup, ModHost mods, SaveGame save, string label)
    {
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = mods.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        var settings = new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 };
        var world = new World(settings, setup.Walk, systems);
        s_current = world;
        setup.Data.Relations.Reset();
        var loaded = SaveLoader.Load(world, save, setup.Data, new SaveLoadOptions { Appearances = setup.Data.Appearances });
        mods.RestoreSaveData(world, save.ModData);
        Console.WriteLine($"{label,-9} loaded at day {Math.Floor(world.GameHours / 24)} {world.GameHours % 24:0.0} h, {world.Characters.Count} characters");
        return (world, loaded);
    }

    static void Go(Determinism.Setup setup, World w, Vector3 to)
    {
        var people = new List<CharacterId>();
        for (int i = 0; i < w.Characters.HighWater; i++)
            if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: true }) people.Add(w.Characters.IdOf(i));
        var spot = new Vector3(to.X, setup.Walk.GroundHeight(to.X, to.Z), to.Z);
        w.Commands.Enqueue(new DebugTeleport(people, spot) { Tick = w.Tick });
        w.Commands.Enqueue(new FocusCommand(spot) { Tick = w.Tick });
    }

    static void Until(World w, double hours)
    {
        double end = w.GameHours + hours;
        int faults = 0;
        while (w.GameHours < end)
        {
            try { w.RunTick(); }
            catch (Exception e)
            {
                var inner = e is AggregateException ae ? ae.Flatten().InnerExceptions[0] : e.InnerException ?? e;
                if (++faults <= 3) Console.WriteLine($"fault     {inner.GetType().Name}: {inner.Message}");
                if (faults > 50) return;
            }
        }
    }

    /// <summary>The town's own people (a squad of the town, or of a platoon whose home it is) alive and not jailed, by squad template name.</summary>
    static Dictionary<string, int> Count(Determinism.Setup setup, World w, TownSite site, string when)
    {
        var by = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < w.Characters.HighWater; i++)
        {
            if (!w.Characters.Next[i].Alive || w.Characters.Cold(i) is not { IsPlayer: false } c || c.IsImprisoned) continue;
            var sq = w.Squads.Find(c.SquadId);
            int origin = sq is null ? -1 : sq.Town >= 0 ? sq.Town : w.Platoons.Find(sq.PlatoonId)?.Origin ?? -1;
            if (origin != site.Index || sq is null) continue;
            string name = setup.Db.Find(sq.TemplateId)?.Name is { Length: > 0 } n ? n : sq.TemplateId;
            by[name] = by.GetValueOrDefault(name) + 1;
        }
        Console.WriteLine($"at        day {Math.Floor(w.GameHours / 24)} {w.GameHours % 24:00.0} h: {when}: record {site.Replacement?.Id ?? "(its own)"}, " +
                          $"{by.Values.Sum()} people in {by.Count} squad templates");
        return by;
    }
}
