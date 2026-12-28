using System.Diagnostics;
using System.Text.Json;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Save;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace KuoLivingWorldCheck;

/// <summary>
/// The roadmap's Phase 9 milestone, "mod-check deterministic": MeitouClient's own <c>meitou-tools mod-check</c> (tools/Meitou.Tools/ModCheck.cs,
/// 0.17.2-nightly.20261109, ported here line for line) with one change: the data is the overhaul's load order (the base game, UWE, Kaizo, the
/// patch, Kenshi Ultimate Overhaul.mod from its folder) instead of the install's mods.cfg (the owner's 737 mods, without the overhaul), and the
/// code mod is the overhaul's folder (KuoCode, which starts KuoLookalikes and KuoLivingWorld). It loads a save headless and runs it three times,
/// twice on one thread and once on several, comparing the world's state hash after every tick, and names the hashed systems that differ.
/// --day also moves every run's game clock to just before a midnight, so the political day runs inside the window.
/// </summary>
static class Determinism
{
    sealed record Trace(List<ulong> World, List<Dictionary<string, ulong>> Systems)
    {
        public int Characters { get; set; }
    }

    internal sealed record Setup(GameDatabase Db, PopulationData Data, IWalkability Walk);

    static World? s_current;
    static bool day;

    internal static int Run(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("determinism <order.json> <save folder> [--ticks n] [--threads n] [--day]"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        string save = Path.GetFullPath(args[1]);
        int ticks = 600, threads = 4;
        day = args.Contains("--day");
        for (int i = 2; i + 1 < args.Length; i++)
        {
            if (args[i] == "--ticks") ticks = int.Parse(args[++i]);
            else if (args[i] == "--threads") threads = int.Parse(args[++i]);
        }
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        string kuoPath = kuo.GetProperty("path").GetString()!;
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuoPath));
        var setup = LoadSetup(install, lo);
        var folder = Path.GetDirectoryName(kuoPath)!;
        var mod = new ModInfo(Path.GetFileName(folder), kuoPath, ModSource.Local);
        if (!mod.HasCode) { Console.Error.WriteLine($"{folder} has no {ModList.CodeManifestFile}"); return 2; }
        Console.WriteLine($"mods      running the code of {mod.Name}");
        var mods = ModHost.Load(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        foreach (var notice in mods.Notices) Console.Error.WriteLine($"mods      {notice}");
        if (mods.Mods.Count == 0) { Console.Error.WriteLine("the code mod did not load"); return 1; }
        var first = Play(save, ticks, setup, mods, 1);
        var again = Play(save, ticks, setup, mods, 1);
        var parallel = Play(save, ticks, setup, mods, threads);
        Console.WriteLine($"world     {first.Characters} characters at the end of a run");
        if (first.Characters < 64) Console.WriteLine("warning   under 64 characters the parallel phases run as one partition: thread mistakes cannot show");
        bool repeats = Report("one thread, twice", first, again);
        bool par = Report($"1 against {threads} threads", first, parallel);
        int kuoSystems = first.Systems[0].Keys.Count(k => k.Contains("mod KuoCode"));
        Console.WriteLine($"info      hashed systems of the overhaul's code mod: {kuoSystems} ({string.Join(", ", first.Systems[0].Keys.Where(k => k.Contains("mod KuoCode")))})");
        if (repeats && par)
        {
            Console.WriteLine($"PASS      {ticks} ticks agree run to run and across thread counts");
            return 0;
        }
        var b1 = Play(save, ticks, setup, null, 1);
        var b2 = Play(save, ticks, setup, null, repeats ? threads : 1);
        int t = FirstDifference(b1.World, b2.World);
        Console.WriteLine($"baseline  {(t < 0 ? "the game alone agrees: the difference comes with the mods" : $"the game alone differs too, from tick {t + 1}")}");
        return 1;
    }

    internal static bool WithSight;
    internal static Setup LoadSetup(GameInstall install, LoadOrder lo) => SetupFrom(install, lo, GameDatabase.Load(lo));

    /// <summary>(KUO 3.13.5) As <see cref="LoadSetup"/> on data already read (a check that runs a mod's data phase reads it itself).</summary>
    internal static Setup SetupFrom(GameInstall install, LoadOrder lo, GameDatabase db)
    {
        var watch = Stopwatch.StartNew();
        var levels = WorldLevelData.Load(Path.Combine(install.DataDirectory, WorldLevelData.RelativeDirectory), lo.Entries, includeInteriors: true);
        var map = TerrainHeightmap.Open(install);
        var gate = new Lock();
        Func<float, float, float> height = (x, z) => { lock (gate) return map.HeightAt(x, z); };
        var layouts = new BuildingLayouts(db, levels.Interiors);
        var buildings = TownBuildings.Build(db, levels, layouts, (x, z) => height((float)x, (float)z));
        var biomes = Meitou.Data.Gameplay.BiomeMap.Create(db, WeatherAreas.Load(install));
        var appearances = new GeneratedAppearances(db, install.Root);
        var data = PopulationData.Create(db, levels.Towns().ToList(), appearances, biomes: biomes, buildings: buildings,
            roads: levels.Roads(), townZones: levels.TownZones(), level: levels.Level);
        if (WithSight)      // the buildings' insides, as the game's host gives them (its class is internal)
        {
            var t = typeof(PopulationData).Assembly.GetType("Meitou.Simulation.Perception.BuildingSight")!;
            typeof(PopulationData).GetProperty("Sight", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(data, Activator.CreateInstance(t, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, [install, db, levels, layouts], null));
        }
        Console.WriteLine($"data      {db.Records.Count:N0} records, {data.Sites.Count} towns, loaded in {watch.ElapsedMilliseconds} ms");
        return new Setup(db, data, new OpenGroundWalkability(height));
    }

    static Trace Play(string saveFolder, int ticks, Setup setup, ModHost? mods, int threads)
    {
        var save = SaveGame.Load(SaveFolder.Open(saveFolder));
        var walk = setup.Walk;
        var systems = StandardSystems.Build(setup.Data, walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = mods?.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        var settings = new WorldSettings { Seed = 1, Threads = threads, MinPartitionSize = 32, PublishSnapshots = false };
        using var world = new World(settings, walk, systems);
        s_current = world;
        // A fresh game process starts from the FACTION records' relations; the data here is shared by every run, so they are set back first.
        setup.Data.Relations.Reset();
        SaveLoader.Load(world, save, setup.Data, new SaveLoadOptions { Appearances = setup.Data.Appearances });
        mods?.RestoreSaveData(world, save.ModData);
        if (day)
            world.GameHours = Math.Floor(world.GameHours / 24) * 24 + 24 - 0.5;   // half an hour before midnight: a political day in the window
        if (world.Squads.Find(world.Player.Squad) is { Leader.IsNone: false } squad)
            world.Commands.Enqueue(new FocusCommand(world.Characters.Previous[squad.Leader.Slot].Position) { Tick = world.Tick });
        try
        {
            var trace = new Trace([], []);
            for (int i = 0; i < ticks; i++)
            {
                world.RunTick();
                trace.World.Add(world.StateHash());
                trace.Systems.Add(SystemHashes(world, mods));
            }
            trace.Characters = world.Characters.Count;
            return trace;
        }
        finally { s_current = null; }
    }

    static Dictionary<string, ulong> SystemHashes(World world, ModHost? mods)
    {
        var hashes = new Dictionary<string, ulong>(StringComparer.Ordinal);
        for (int k = 0; k < world.Systems.Count; k++)
        {
            if (world.Systems[k] is not IStateHashed hashed) continue;
            var h = new StateHasher();
            hashed.Hash(ref h);
            hashes[$"{k}:{(mods?.OwnerOf(world.Systems[k]) is { } owner ? $"mod {owner.ModId} system '{owner.Name}'" : world.Systems[k].GetType().Name)}"] = h.Value;
        }
        return hashes;
    }

    static bool Report(string what, Trace a, Trace b)
    {
        int tick = FirstDifference(a.World, b.World);
        if (tick < 0) { Console.WriteLine($"ok        {what}: every tick agrees"); return true; }
        Console.WriteLine($"DIFFERS   {what}: from tick {tick + 1}");
        foreach (var s in a.Systems[tick].Where(p => b.Systems[tick].GetValueOrDefault(p.Key) != p.Value).Select(p => p.Key)) Console.WriteLine($"          {s}");
        return false;
    }

    static int FirstDifference(List<ulong> a, List<ulong> b)
    {
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
            if (a[i] != b[i]) return i;
        return -1;
    }
}
