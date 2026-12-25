using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// skeletons &lt;order.json&gt; (3.17.0, "Only thing I'm missing are some skellies in that mix"): a new game with the mods as they ship; the player walks
/// into each town the six new skeleton Lookalikes live in, and each must be there, alive, of a skeleton race, a Drifter, and protected by KuoLookalikes.
/// </summary>
static class SkeletonRun
{
    static World? s_current;
    static int fails, passes;
    static void Line(bool ok, string what) { if (ok) passes++; else fails++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    internal static int Run(string[] args)
    {
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        LoadOrderEntry Entry(JsonElement m) => new(m.GetProperty("name").GetString()!, Path.GetFullPath(m.GetProperty("path").GetString()!));
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Append(order.GetProperty("kuo")).Select(Entry));
        if (order.TryGetProperty("after", out var after)) lo.Entries.AddRange(after.EnumerateArray().Select(Entry));
        string kuo = Path.GetFullPath(order.GetProperty("kuo").GetProperty("path").GetString()!);
        var mod = new ModInfo(Path.GetFileName(Path.GetDirectoryName(kuo)!), kuo, ModSource.Local);
        ModHost? host = null;
        var db = GameDatabase.Load(lo, d => { host = ModHost.Prepare([mod]); host.EditData(d, new HashSet<string>(StringComparer.Ordinal) { mod.Name }); });
        var setup = Determinism.SetupFrom(install, lo, db);
        host!.Start(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        if (host.Mods.Count == 0) { Console.WriteLine("FAIL      the code mod did not load"); return 1; }

        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = host.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        using var w = new World(new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        s_current = w;
        setup.Data.Relations.Reset();
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();

        var you = JailRun.Player(w);
        var keeper = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("KuoLookalikes.Keeper")).First(t => t is not null)!;
        int drifters = setup.Data.Relations.IndexOf("51707-rebirth.mod");
        string[] want = ["Black Desert City:Thos of the Cold Engine", "Black Desert City:Orlk-91", "Black Desert City:Ullk-15", "Flats Lagoon:Salk-95", "Black Scratch:Vas-48", "Mongrel:Kolk Ninebolt"];
        foreach (var town in want.GroupBy(x => x.Split(':')[0]))
        {
            int s = Enumerable.Range(0, setup.Data.Sites.Count).First(i => setup.Data.Sites[i].Record?.Name == town.Key);
            var at = setup.Data.Sites[s].Position;
            var spot = new Vector3(at.X, setup.Walk.GroundHeight(at.X, at.Z), at.Z);
            w.Commands.Enqueue(new DebugTeleport(you, spot) { Tick = w.Tick });
            w.Commands.Enqueue(new FocusCommand(spot) { Tick = w.Tick });
            var names = town.Select(x => x.Split(':')[1]).ToList();
            List<(CharacterCold C, Vector3 P)> Here()
            {
                var l = new List<(CharacterCold, Vector3)>();
                for (int i = 0; i < w.Characters.HighWater; i++)
                    if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { } c && names.Contains(setup.Db.Find(c.RecordId)?.Name ?? "")) l.Add((c, w.Characters.Next[i].Position));
                return l;
            }
            JailRun.Until(w, 0.6, () => Here().Count == names.Count);
            for (int i = 0; i < 3; i++) w.RunTick();
            foreach (var n in names)
            {
                var hit = Here().Where(x => setup.Db.Find(x.C.RecordId)!.Name == n).ToList();
                if (hit.Count != 1) { Line(false, $"{town.Key}: {n} is there {hit.Count} times"); continue; }
                var (c, p) = hit[0];
                var race = string.Join(",", setup.Db.Find(c.RecordId)!.GetReferences("race").Select(r => setup.Db.Find(r.TargetStringId)?.Name));
                bool kept = c.Medical is { Dead: false } && (bool)keeper.GetMethod("Protects", Any)!.Invoke(keeper.GetField("Current", Any)!.GetValue(null), [c.Medical])!;
                int squad = 0; for (int i = 0; i < w.Characters.HighWater; i++) if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { } o && o.SquadId.Equals(c.SquadId)) squad++;
                Line(c.Faction == drifters && kept, $"{town.Key}: {n} ({race}) is there, {Vector2.Distance(new(p.X, p.Z), new(at.X, at.Z)) / 10:0} m from the middle, squad of {squad}, a Drifter {c.Faction == drifters}, protected {kept}");
            }
        }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}      skeletons: {passes} checks passed, {fails} failed");
        s_current = null;
        return fails == 0 ? 0 : 1;
    }
}
