using System.Numerics;
using System.Reflection;
using System.Text.Json;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.Save;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace KuoLivingWorldCheck;

static class RecruiterRun
{
    internal static int Run(string[] args)
    {
        if (args.Length is < 2 or > 3 || (args.Length == 3 && args[2] != "--core"))
            throw new ArgumentException("recruiters <order.json> <save folder|--fresh> [--core]");
        bool core = args.Length == 3;
        using var json = JsonDocument.Parse(File.ReadAllText(args[0]));
        var order = json.RootElement;
        var kuo = order.GetProperty("kuo");
        var path = kuo.GetProperty("path").GetString()!;
        var folder = Path.GetDirectoryName(path)!;
        var roster = JsonSerializer.Deserialize<RecruiterRoster>(File.ReadAllText(Path.Combine(folder, Recruiters.FileName)))!;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var load = LoadOrder.BaseGame(install);
        load.Entries.AddRange(order.GetProperty("mods").EnumerateArray()
            .Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        load.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, path));
        var setup = Determinism.LoadSetup(install, load);
        World? world = null;
        var host = ModHost.Load(new ModHostOptions([new ModInfo(Path.GetFileName(folder), path, ModSource.Local)],
            setup.Db, setup.Data, () => world));
        foreach (var notice in host.Notices) Console.WriteLine(notice);
        var save = args[1] == "--fresh" ? null : SaveGame.Load(SaveFolder.Open(Path.GetFullPath(args[1])));
        int passes = 0;

        void Check(bool ok, string label)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {label}");
            if (!ok) throw new InvalidOperationException(label);
            passes++;
        }
        LoadedSave? Open(SaveGame? source)
        {
            var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
            {
                SynchronousPaths = true, Extensions = host.Simulation, Population = new PopulationSettings { Background = false }
            }).Systems;
            world = new World(new WorldSettings { Seed = 1, Threads = 2, PublishSnapshots = false }, setup.Walk, systems);
            setup.Data.Relations.Reset();
            if (source is null)
            {
                NewGame.Begin(world, setup.Db);
                return null;
            }
            var loaded = SaveLoader.Load(world, source, setup.Data, new SaveLoadOptions { Appearances = setup.Data.Appearances });
            host.RestoreSaveData(world, source.ModData);
            return loaded;
        }

        var destination = new Vector3(1000, 0, 0);
        var routes = new List<Recruiters.Candidate>
        {
            new("nearest-blocked", new(950, 0, 0), destination, "gate", 0),
            new("b", new(500, 0, 0), destination, "road", 0),
            new("a", new(500, 0, 0), destination, "road", 0),
            new("rally", new(990, 0, 0), destination, "rally", 1, new(950, 0, 0))
        };
        var navigation = new BlockedGate();
        Check(Recruiters.Choose(routes, navigation)?.Candidate.Squad == "a",
            "reachable route wins over the closer blocked route, with stable ties");
        Check(Recruiters.Choose([routes[0], routes[3]], navigation) is null,
            "a rally is rejected if the caller cannot reach it");
        Check(Recruiters.Choose([routes[2], new("faster", new(0, 0, 0), destination, "road", 0, Speed: 65)],
            navigation)?.Candidate.Squad == "faster", "estimated journey time outranks straight-line closeness");

        var loaded = Open(save);
        try
        {
            var w = world!;
            var system = w.Systems.Single(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
            string? Status(object owner) => (string?)owner.GetType().GetProperty("RecruiterStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner);
            void Call(World target, object owner, bool cancel = false)
            {
                var command = (SimCommand)Activator.CreateInstance(owner.GetType().Assembly.GetType("KuoLivingWorld.CallRecruiterCommand")!, new object[] { cancel })!;
                target.Commands.Enqueue(command with { Tick = target.Tick });
            }
            var player = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).First(id => Cold(w, id)?.IsPlayer == true);
            var def = roster.Recruiters[0];
            w.RunTick();
            w.RunTick();
            Check(Status(system) == "", "candidate registered recruiter runtime");
            Check(roster.Recruiters.All(r => w.Platoons.All.Count(p => p.TemplateId == r.Squad) == 1), "three sole roster platoons");
            var platoon = w.Platoons.All.Single(p => p.TemplateId == def.Squad);
            var at = platoon.Position;
            var spot = new Vector3(at.X + 650, setup.Walk.GroundHeight(at.X + 650, at.Y), at.Y);
            w.Commands.Enqueue(new StopCommand([player]) { Tick = w.Tick });
            w.Commands.Enqueue(new DebugTeleport([player], spot) { Tick = w.Tick });
            w.Commands.Enqueue(new FocusCommand(spot) { Tick = w.Tick });
            w.RunTick();
            w.Player.Selection.Clear();
            w.Player.Selection.Add(player);
            var money = w.Player.Money;
            var startTime = w.GameHours;
            Call(w, system);
            Call(w, system);
            Check(Until(w, 0.5, () => Status(system)?.Contains("is coming") == true), "call chooses a recruiter and coalesces duplicate clicks");
            Check(w.Player.Money == money, "calling is free");

            var beforeReload = w.GameHours - startTime;
            var captured = SaveCapture.Capture(w, setup.Data, new SaveClock((int)(w.GameHours / 24), (int)(w.GameHours % 24), 0), loaded);
            host.CaptureSaveData(w, captured.ModData);
            w.Dispose();
            loaded = Open(captured);
            w = world!;
            system = w.Systems.Single(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
            Check(Status(system)?.Contains("is coming") == true, "appointment restored in transit");
            player = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).First(id => Cold(w, id)?.IsPlayer == true);
            w.Commands.Enqueue(new StopCommand([player]) { Tick = w.Tick });
            w.Commands.Enqueue(new FocusCommand(w.Characters.Next[player.Slot].Position) { Tick = w.Tick });
            double afterReload = w.GameHours;
            var until = w.GameHours + 2;
            for (int step = 0; w.GameHours < until && Status(system)?.Contains("is waiting") != true; step++)
            {
                w.RunTick();
                if (step % 800 == 0)
                {
                    Console.WriteLine($"Transit {step}: {Status(system)}");
                    foreach (var p in w.Platoons.All.Where(p => roster.Recruiters.Any(r => r.Squad == p.TemplateId)))
                        Console.WriteLine($"  {p.Id} {p.State} {p.Position} target {p.Point}, wait {p.WaitLeft}, job {p.Job}, pinned {p.Pinned}");
                }
            }
            Check(Status(system)?.Contains("is waiting") == true, "recruiter arrives after reload");
            Console.WriteLine($"Route near The Hub, including a reload: {(beforeReload + w.GameHours - afterReload) * World.SecondsPerGameHour:F1} simulation seconds");
            Check(roster.Recruiters.All(r => w.Platoons.All.Count(p => p.TemplateId == r.Squad) == 1), "reload preserves one platoon per recruiter");

            var npc = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf)
                .First(id => roster.Recruiters.Any(r => r.Character == Cold(w, id)?.RecordId));
            player = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).First(id => Cold(w, id)?.IsPlayer == true);
            w.Commands.Enqueue(new DebugKnockOut([npc, player], 10) { Tick = w.Tick });
            w.RunTick();
            Check(Cold(w, npc)?.Medical?.Incapacitated == false && Cold(w, player)?.Medical?.Incapacitated == true,
                "recruiter immune to knockout with ordinary character as control");
            w.Commands.Enqueue(new DebugWake([player]) { Tick = w.Tick });
            w.RunTick();
            // From the 0.22.2 nightlies a woken character first gets up (CharacterCold.GettingUpUntil, Task_GetUp) and the order giver drops every
            // order given to it meanwhile (OrderGiver.SkipGettingUp): the orders below were dropped unseen and the talk never started (2026-11-23).
            // Wait for the get-up, as a player would; older games have no such wait.
            if (typeof(CharacterCold).GetProperty("GettingUpUntil") is { } upUntil)
                Until(w, 0.1, () => Cold(w, player) is not { } pc || upUntil.GetValue(pc) is not long until || until <= w.Tick);
            var position = w.Characters.Next[npc.Slot].Position + new Vector3(2, 0, 0);
            w.Commands.Enqueue(new DebugTeleport([player], position) { Tick = w.Tick });
            w.RunTick();
            w.Commands.Enqueue(new AttackOrder([player], npc) { Tick = w.Tick, Picked = true });
            w.Commands.Enqueue(new StealthKoOrder([player], npc) { Tick = w.Tick });
            w.Commands.Enqueue(new PickUpOrder([player], npc) { Tick = w.Tick, Kidnap = true });
            w.RunTick();
            Check(Cold(w, npc) is { Medical.Incapacitated: false, IsImprisoned: false, InCombat: false } protectedNpc &&
                protectedNpc.CarriedBy.IsNone && Cold(w, player)?.InCombat == false,
                "native attack, stealth knockout and kidnapping orders leave the recruiter available");
            w.Commands.Enqueue(new TalkOrder(player, npc) { Tick = w.Tick });
            var dialogue = w.Systems.OfType<IDialogueSource>().Single();
            Check(Until(w, 0.25, () => dialogue.PublishConversation()?.Npc == npc), "native interaction opens recruitment dialogue");
            string[] Items(CharacterId id) => Cold(w, id)?.Inventory?.Items
                .Select(item => $"{item.Record}|{item.Section}|{item.Quantity}")
                .Order(StringComparer.Ordinal).ToArray() ?? [];
            var playerItems = Items(player);
            var recruiterItems = Items(npc);
            var choices = dialogue.PublishConversation()!.Choices;
            int ask = choices.ToList().FindIndex(c => c.StartsWith("Tell me about serving", StringComparison.Ordinal));
            Check(ask >= 0, "dialogue lists eligible service");
            w.Commands.Enqueue(new DialogueChoice(ask) { Tick = w.Tick });
            w.RunTick();
            Check(dialogue.PublishConversation()?.Choices.Any(c => c.Contains("terms of enlistment", StringComparison.Ordinal)) == true &&
                dialogue.PublishConversation()!.Text.Length >= 80, "recruiter gives a faction briefing");
            w.Commands.Enqueue(new DialogueChoice(0) { Tick = w.Tick });
            w.RunTick();
            Check(dialogue.PublishConversation()?.Text.Contains("Do you confirm?", StringComparison.Ordinal) == true, "confirmation explains the terms");
            w.Commands.Enqueue(new DialogueChoice(0) { Tick = w.Tick });
            w.RunTick();
            var career = system.GetType().GetField("Career", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(system)!;
            var served = career.GetType().GetProperty("Served", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(career) as string;
            Check(!string.IsNullOrEmpty(served), "native confirmation enlists through Career");
            Check(w.Player.Money == money, "enlisting has no fee");
            Check(playerItems.SequenceEqual(Items(player)) && recruiterItems.SequenceEqual(Items(npc)),
                "conversation leaves both inventories alone");
            Check(Status(system) == "", "confirmation releases the appointment");
            w.Commands.Enqueue(new TalkOrder(player, npc) { Tick = w.Tick });
            Check(Until(w, 0.25, () => dialogue.PublishConversation()?.Npc == npc), "talk works without a recruiter appointment");
            w.Commands.Enqueue(new EndConversation { Tick = w.Tick });
            w.RunTick();
            if (core)
            {
                Console.WriteLine($"PASS {passes} recruiter checks");
                return 0;
            }
            foreach (var route in roster.Recruiters)
            {
                var escort = w.Platoons.All.Single(p => p.TemplateId == route.Squad);
                var from = escort.Position;
                var rendezvous = new Vector3(from.X + 3700, setup.Walk.GroundHeight(from.X + 3700, from.Y), from.Y);
                w.Commands.Enqueue(new StopCommand([player]) { Tick = w.Tick });
                w.Commands.Enqueue(new DebugTeleport([player], rendezvous) { Tick = w.Tick });
                w.Commands.Enqueue(new FocusCommand(rendezvous) { Tick = w.Tick });
                w.RunTick();
                double started = w.GameHours;
                Call(w, system);
                Check(Until(w, 0.45, () => Status(system)?.StartsWith(route.Name, StringComparison.Ordinal) == true),
                    $"reachable recruiter chosen for {route.Name}'s circuit");
                Check(Until(w, 2, () => Status(system)?.Contains("is waiting") == true),
                    $"{route.Name} arrives on the route");
                double seconds = (w.GameHours - started) * World.SecondsPerGameHour;
                Console.WriteLine($"Route {route.Name}: {seconds:F1} simulation seconds");
                if (route == roster.Recruiters[^1])
                {
                    int day = (int)(w.GameHours / 24);
                    int hour = (int)(w.GameHours % 24);
                    int minute = (int)(w.GameHours % 1 * 60);
                    var arrived = SaveCapture.Capture(w, setup.Data, new SaveClock(day, hour, minute), loaded);
                    host.CaptureSaveData(w, arrived.ModData);
                    w.Dispose();
                    loaded = Open(arrived);
                    w = world!;
                    system = w.Systems.Single(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
                    w.RunTick();
                    Check(Status(system)?.Contains("is waiting") == true, "appointment remains available after saving on arrival");
                }
                Call(w, system, cancel: true);
                w.RunTick();
                Check(Status(system) == "", $"{route.Name}'s appointment can be cancelled");
            }
            Console.WriteLine($"PASS {passes} recruiter checks");
            return 0;
        }
        finally { world?.Dispose(); }
    }

    sealed class BlockedGate : IWalkability
    {
        public float GroundHeight(float x, float z) => 0;
        public bool IsWalkable(float x, float z) => true;
        public PathResult FindPath(Vector3 start, Vector3 destination) =>
            start.X == 950 ? new([]) : new([start, destination]);
    }

    static CharacterCold? Cold(World world, CharacterId id) =>
        world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot) : null;

    static bool Until(World world, double hours, Func<bool> done)
    {
        double end = world.GameHours + hours;
        while (world.GameHours < end)
        {
            world.RunTick();
            if (done()) return true;
        }
        return false;
    }
}
