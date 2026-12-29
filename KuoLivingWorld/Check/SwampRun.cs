using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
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
/// swamp &lt;order.json&gt; [--towns a,b] [--nofall] [--nopeace] [--hours 2] [--seed 1] (3.24.0): a new game; Big Grim dies, the Swampers' war with the gangs
/// starts on the next political day, and the player then walks into towns where both peoples live. Prints the war, the peoples' standing, and for each
/// town who stood, was down or dead and who was fighting after some hours. --nofall: Grim lives. --nopeace: the control, their coexistence cleared.
/// </summary>
static partial class JailRun
{
    internal static int Swamp(string[] args)
    {
        string Arg(string name, string or) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : or;
        string[] towns = Arg("--towns", "Shark").Replace((char)95, (char)32).Split(',');
        double hours = double.Parse(Arg("--hours", "2"), System.Globalization.CultureInfo.InvariantCulture);
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        LoadOrderEntry Entry(JsonElement m) => new(m.GetProperty("name").GetString()!, Path.GetFullPath(m.GetProperty("path").GetString()!));
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Append(order.GetProperty("kuo")).Select(Entry));
        string kuo = Path.GetFullPath(order.GetProperty("kuo").GetProperty("path").GetString()!);
        var mod = new ModInfo(Path.GetFileName(Path.GetDirectoryName(kuo)!), kuo, ModSource.Local);
        ModHost? host = null;
        var db = GameDatabase.Load(lo, d => { host = ModHost.Prepare([mod]); host.EditData(d, new HashSet<string>(StringComparer.Ordinal) { mod.Name }); });
        var setup = Determinism.SetupFrom(install, lo, db);
        host!.Start(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        if (host.Mods.Count == 0) { Console.WriteLine("FAIL      the code mod did not load"); return 1; }
        World Make(float tick)
        {
            var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
            { SynchronousPaths = true, Extensions = host!.Simulation, Population = new PopulationSettings { Background = false } }).Systems;
            var made = new World(new WorldSettings { Seed = ulong.Parse(Arg("--seed", "1")), Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = tick }, setup.Walk, systems);
            s_current = made;
            setup.Data.Relations.Reset();
            return made;
        }
        const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const string Swampers = "41162-Dialogue.mod", Grim = "48447-Dialogue.mod";
        string[] gangs = ["48814-Dialogue.mod", "48743-Dialogue.mod", "48760-Dialogue.mod", "48791-Dialogue.mod", "48753-Dialogue.mod"];
        var far = new Vector3(87500, 0, -70000);
        var w = Make(0.25f);
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();
        var ctx = new Ctx(setup, host, null!, Grim, 0, 0, setup.Data.FactionIndex(gangs[0]));
        Go(ctx, w, Player(w), far);
        if (!args.Contains("--nofall")) w.Uniques.Died(Grim, true);
        Until(w, 30, () => false);
        int fails = 0;
        void Line(bool ok, string what) { if (!ok) fails++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }
        var rel = setup.Data.Relations;
        void State(string when)
        {
            var war = w.Systems.First(x => x.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
            var wf = war.GetType().GetProperty("War", Hidden)?.GetValue(war) ?? war.GetType().GetField("War", Hidden)!.GetValue(war)!;
            var unrisen = ((System.Collections.IEnumerable)wf.GetType().GetMethod("Unrisen", Hidden)!.Invoke(wf, null)!).Cast<string>().ToList();
            int s = setup.Data.FactionIndex(Swampers);
            bool at = gangs.All(g => rel.IsHostile(s, setup.Data.FactionIndex(g)) && rel.IsHostile(setup.Data.FactionIndex(g), s)), fell = !args.Contains("--nofall");
            Line(at == fell && unrisen.Contains("swampers") != fell && unrisen.Contains("swamp-gangs") != fell, $"{when}: Big Grim {(fell ? "dead" : "alive")}: hostile both ways {at}; not yet risen: {string.Join(", ", unrisen)}");
            Line(gangs.All(g => rel.Coexists(s, setup.Data.FactionIndex(g)) && rel.Coexists(setup.Data.FactionIndex(g), s)), $"{when}: the Swampers and the five gangs coexist");
        }
        State("30 hours on");
        // the envoys' parting gifts: every line of the overhaul that gives an item, made by the game's own item maker
        var gifts = setup.Db.OfType(Meitou.Data.Fcs.FcsRecordType.DialogueLine).SelectMany(l => l.GetReferences("give item").Select(g => (Line: l, Item: g.TargetStringId, Count: g.Values.Value0)))
            .Where(g => g.Line.StringId.EndsWith("-" + Path.GetFileName(kuo), StringComparison.Ordinal)).ToList();
        var made = gifts.Select(g => setup.Data.Items.Create(g.Item, g.Count < 2 ? 1 : g.Count) is { } it ? $"{it.ShownName()} x{it.Quantity}" : "nothing: " + g.Item).GroupBy(x => x).ToList();
        Line(gifts.Count > 0 && made.All(m => !m.Key.StartsWith("nothing")), $"{gifts.Count} lines give an item the game can make: {string.Join(", ", made.Select(m => $"{m.Key} ({m.Count()} lines)"))}");
        var saved = SaveCapture.Capture(w, setup.Data, new SaveClock((int)(w.GameHours / 24), (int)(w.GameHours % 24), 0), null);
        host.CaptureSaveData(w, saved.ModData);
        foreach (var town in towns)
        {
            w.Dispose();
            w = Make(1f / 30);
            SaveLoader.Load(w, saved, setup.Data, new SaveLoadOptions { Appearances = setup.Data.Appearances });
            host.RestoreSaveData(w, saved.ModData);
            for (int i = 0; i < 5; i++) w.RunTick();
            if (args.Contains("--nopeace")) Array.Clear((bool[])rel.GetType().GetField("_coexist", Hidden)!.GetValue(rel)!);
            else State($"{town}, after a save and a load");
            int site = setup.Data.Sites.First(s => s.Record.Name == town).Index;
            var at = setup.Data.Sites[site].Position;
            var spot = at + new Vector3(400, 0, 400); spot = new Vector3(spot.X, setup.Walk.GroundHeight(spot.X, spot.Z), spot.Z);
            var ever = new HashSet<CharacterId>(); var folk = new Dictionary<CharacterId, int>(); var gone = new HashSet<CharacterId>();
            var two = gangs.Append(Swampers).Select(setup.Data.FactionIndex).ToHashSet();
            for (int k = 0; k < 10; k++) { Go(ctx, w, Player(w), spot); Until(w, 0.01, () => false); }
            double end = w.GameHours + hours;
            while (w.GameHours < end)
            {
                Until(w, 0.05, () => false);
                w.Commands.Enqueue(new DebugHeal(Player(w)) { Tick = w.Tick });
                var table = w.Characters;
                for (int i = 0; i < table.HighWater; i++)
                {
                    if (table.Cold(i) is not { IsPlayer: false } c || !two.Contains(c.Faction) || Vector2.Distance(new(table.Next[i].Position.X, table.Next[i].Position.Z), new(at.X, at.Z)) > 4000) continue;
                    var id = table.IdOf(i); folk[id] = c.Faction;
                    if (!gone.Contains(id) && c.Medical?.Incapacitated == true) Console.WriteLine($"      {w.GameHours % 24:00.0} h: {c.Name} of {setup.Data.FactionRecord(c.Faction).Name} is down, template {Name(setup, w.Squads.Find(c.SquadId)?.TemplateId ?? "")}, slave {c.SlaveState}, bounties {c.Bounties is not null}");
                    if (c.Medical?.Dead == true || !table.Next[i].Alive || c.Medical?.Incapacitated == true) gone.Add(id);
                    if (w.SystemOf<Meitou.Simulation.Combat.CombatSystem>()?.StateOf(id).TargetSlot is { } t && t >= 0 && table.Cold(t) is { } o && two.Contains(o.Faction) && o.Faction != c.Faction) ever.Add(id);
                }
            }
            string holder = setup.Data.FactionRecord(setup.Data.FactionOfSite(site)).Name;
            string Of(IEnumerable<CharacterId> ids) => string.Join(", ", ids.GroupBy(i => folk[i]).Select(g => $"{setup.Data.FactionRecord(g.Key).Name} {g.Count()}"));
            Console.WriteLine($"info  {town} ({holder}), {hours} h: people of the two sides: {Of(folk.Keys)}");
            Line(folk.Count > 0 && gone.Count == 0 && ever.Count == 0, $"{town}: people of the war live here and no one fell or fought: down or dead {Of(gone)}; fighting each other {Of(ever)}");
        }
        Console.WriteLine($"swamp: {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}
