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

/// <summary>naked &lt;order.json&gt; &lt;Town_Name|Town_Name...&gt; [--nocode] (3.20.0, "gate guards spawning naked with 1 stats"): walks into each town in the real
/// simulation and lists everyone of its people who wears nothing, or whose fighting stats are 1, by squad template and character record.</summary>
static class NakedRun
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
        int bad = 0;
        foreach (var name in args[1].Replace('_', ' ').Split('|'))
            foreach (int s in Enumerable.Range(0, setup.Data.Sites.Count).Where(s => setup.Data.Sites[s].Record.Name == name))
            {
                var site = setup.Data.Sites[s];
                var spot = new Vector3(site.Position.X, setup.Walk.GroundHeight(site.Position.X, site.Position.Z), site.Position.Z);
                w.Commands.Enqueue(new DebugTeleport(you, spot) { Tick = w.Tick });
                w.Commands.Enqueue(new FocusCommand(spot) { Tick = w.Tick });
                JailRun.Until(w, 0.4, () => false);
                if (args.Contains("--return"))
                {   // away until the town unloads, then back: its people come out of the store
                    foreach (var to in new[] { spot + new Vector3(60000, 0, 0), spot })
                    {
                        var g = new Vector3(to.X, setup.Walk.GroundHeight(to.X, to.Z), to.Z);
                        w.Commands.Enqueue(new DebugTeleport(you, g) { Tick = w.Tick });
                        w.Commands.Enqueue(new FocusCommand(g) { Tick = w.Tick });
                        JailRun.Until(w, 0.5, () => false);
                    }
                }
                if (args.Contains("--kill"))
                {   // every fighter of the town down for good, then long enough for the game to replace them
                    int killed = 0;
                    for (int i = 0; i < w.Characters.HighWater; i++)
                    {
                        if (!w.Characters.Next[i].Alive || w.Characters.Cold(i) is not { IsPlayer: false } k || k.Fighter?.IsAnimal == true) continue;
                        if (k.NpcClass is not (FundamentalType.Military or FundamentalType.LawEnforcement)) continue;
                        w.Commands.Enqueue(new DebugKill([w.Characters.IdOf(i)]) { Tick = w.Tick }); killed++;
                    }
                    var sw = System.Diagnostics.Stopwatch.StartNew(); double h0 = w.GameHours;
                    JailRun.Until(w, 30, () => sw.Elapsed.TotalSeconds > 75);
                    Console.WriteLine($"   killed {killed}; {w.GameHours - h0:0.0} game hours in {sw.Elapsed.TotalSeconds:0} s");
                }
                int all = 0;
                var rows = new Dictionary<string, (int Naked, int Weak, int All, string Ex)>();
                for (int i = 0; i < w.Characters.HighWater; i++)
                {
                    if (!w.Characters.Next[i].Alive || w.Characters.Cold(i) is not { IsPlayer: false } c || c.Fighter?.IsAnimal == true) continue;
                    var at = w.Characters.Next[i].Position;
                    if (Vector2.Distance(new(at.X, at.Z), new(site.Position.X, site.Position.Z)) > Math.Max(4000, site.Town.Radius * 1.5f)) continue;
                    all++;
                    int worn = c.Inventory?.Items.Count(x => x.Section != "main") ?? 0;
                    float atk = c.Stats?[StatsEnumerated.MeleeAttack] ?? 0, str = c.Stats?[StatsEnumerated.Strength] ?? 0, tgh = c.Stats?[StatsEnumerated.Toughness] ?? 0;
                    var p = c.SquadId >= 0 && w.Squads.Find(c.SquadId) is { } q ? q.TemplateId : null;
                    string key = $"{db.Find(p ?? "")?.Name ?? "?"} [{p}] / {db.Find(c.RecordId)?.Name ?? "?"} [{c.RecordId}]";
                    var r = rows.GetValueOrDefault(key);
                    bool weak = atk <= 1.5f && str <= 1.5f && tgh <= 1.5f;
                    rows[key] = (r.Naked + (worn == 0 ? 1 : 0), r.Weak + (weak ? 1 : 0), r.All + 1, r.Ex ?? $"{c.Name} {setup.Data.Factions.ElementAtOrDefault(c.Faction)?.Name} {c.Race?.Name} atk {atk:0} str {str:0} tgh {tgh:0} worn {worn}");
                }
                Console.WriteLine($"=== {name} site {s} [{site.Record.Id}] now {site.Replacement?.Id ?? "as placed"}: {all} people");
                foreach (var (k, v) in rows.Where(x => x.Value.Naked > 0 || x.Value.Weak > 0 || args.Contains("--all")).OrderByDescending(x => x.Value.Weak))
                { if (v.Naked > 0 && v.Weak > 0) bad++; Console.WriteLine($"   naked {v.Naked} weak {v.Weak} of {v.All}: {k}; {v.Ex}"); }
            }
        Console.WriteLine($"{(bad == 0 ? "PASS" : "FAIL")}  {bad} kinds of people both naked and at 1");
        return bad == 0 ? 0 : 1;
    }
}
