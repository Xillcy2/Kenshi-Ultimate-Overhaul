using Meitou.Simulation.Factions;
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
        if (args.Length is < 2 or > 3 || (args.Length == 3 && args[2] is not ("--core" or "--wear")))
            throw new ArgumentException("recruiters <order.json> <save folder|--fresh> [--core]");
        bool core = args.Length == 3 && args[2]=="--core"; bool wear = args.Length == 3 && args[2]=="--wear";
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
            var part = Environment.GetEnvironmentVariable("PART");
            if (wear && part == "reload")
            {
                var r0 = roster.Recruiters[0];
                void Say(string t) { for (int i = 0; i < w.Characters.HighWater; i++) if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { } c && c.RecordId == r0.Character)
                    { Console.WriteLine($"{t}: {c.Name} [" + string.Join(", ", c.Inventory?.Items.Select(x => setup.Db.Find(x.Record)?.Name + "@" + x.Section) ?? []) + "]"); return; } Console.WriteLine(t + ": not loaded, platoons " + string.Join(",", w.Platoons.All.Where(p => p.TemplateId == r0.Squad).Select(p => p.State))); }
                void To(float dx) { var pl = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).First(id => Cold(w, id)?.IsPlayer == true);
                    var q = w.Platoons.All.First(p => p.TemplateId == r0.Squad).Position; var v = new Vector3(q.X + dx, setup.Walk.GroundHeight(q.X + dx, q.Y), q.Y);
                    w.Commands.Enqueue(new StopCommand([pl]) { Tick = w.Tick }); w.Commands.Enqueue(new DebugTeleport([pl], v) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(v) { Tick = w.Tick }); w.RunTick(); }
                void Reload() { var cap = SaveCapture.Capture(w, setup.Data, new SaveClock((int)(w.GameHours / 24), (int)(w.GameHours % 24), 0), loaded); host.CaptureSaveData(w, cap.ModData); w.Dispose(); loaded = Open(cap); w = world!; w.RunTick(); }
                w.RunTick(); w.RunTick(); To(300); Until(w, 0.4, () => false); Say("fresh, near");
                Reload(); Until(w, 0.4, () => false); Say("saved while near, reloaded");
                To(30000); Until(w, 0.8, () => false); Say("away"); Reload(); Until(w, 0.2, () => false); To(300); Until(w, 0.5, () => false); Say("saved while away, reloaded, near");
                return 0;
            }
            if (wear && part!.StartsWith("round"))
            {
                var def0 = roster.Recruiters[0]; w.RunTick(); w.RunTick();
                var ends = def0.Circuit.Select(id => setup.Data.Sites.First(x => x.Record.Id == id)).ToArray();
                var pl = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).First(id => Cold(w, id)?.IsPlayer == true);
                var home = part == "roundhub" ? ends[0].Position : part == "roundsquin" ? ends[1].Position : ends[0].Position + new Vector3(60000, 0, 0);
                var v = new Vector3(home.X, setup.Walk.GroundHeight(home.X, home.Z), home.Z);
                w.Commands.Enqueue(new DebugTeleport([pl], v) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(v) { Tick = w.Tick });
                var clock = System.Diagnostics.Stopwatch.StartNew(); double t0 = w.GameHours, mark = 0; int legs = -1; string lastEnd = ""; int seen = 0, n = 0;
                Console.WriteLine($"radius {string.Join(", ", ends.Select(e => $"{e.Town.Name} {e.Town.Radius}"))}");
                bool moved = false;
                while (clock.Elapsed.TotalSeconds < 175 && w.GameHours - t0 < (part == "roundnear" ? 13 : 40)) { w.RunTick(); n++;
                    if (part == "roundsave" && n == 1) { var hb = ends[0].Position; var sq2 = ends[1].Position; var dir = Vector2.Normalize(new Vector2(hb.X - sq2.X, hb.Z - sq2.Z));
                        var mp = w.Platoons.All.First(p => p.TemplateId == def0.Squad); mp.Position = new Vector2(sq2.X, sq2.Z) + dir * 3300; mp.RouteGoal = null; Console.WriteLine($"player now unchanged, recruiter 3,300 from Squin ({mp.State})"); }
                    if (part == "roundsave" && n > 1 && n % 900 == 0) { var mp = w.Platoons.All.First(p => p.TemplateId == def0.Squad); var sq2 = ends[1].Position; Console.WriteLine($"player now {w.GameHours - t0:F2}h {mp.State} from Squin {Vector2.Distance(mp.Position, new Vector2(sq2.X, sq2.Z)):F0}"); }
                    if (part == "roundnear" && !moved && w.GameHours - t0 >= 8.5) { moved = true; var hb = ends[0].Position; var sq2 = ends[1].Position; var dir = Vector2.Normalize(new Vector2(sq2.X - hb.X, sq2.Z - hb.Z));
                        var mp = w.Platoons.All.First(p => p.TemplateId == def0.Squad); mp.Position = new Vector2(hb.X, hb.Z) + dir * 3600; mp.RouteGoal = null; Console.WriteLine($"player now at the Hub, recruiter 3,600 out ({mp.State})");
                        w.Commands.Enqueue(new DebugTeleport([pl], hb) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(hb) { Tick = w.Tick }); }
                    if (part == "roundback" && !moved && w.GameHours - t0 >= 10) { moved = true; var hb = ends[0].Position; w.Commands.Enqueue(new DebugTeleport([pl], hb) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(hb) { Tick = w.Tick }); Console.WriteLine("player now at the Hub"); }
                    var p = w.Platoons.All.FirstOrDefault(p => p.TemplateId == def0.Squad); if (p is null) continue;
                    var where = p.State.ToString() == "Loaded" && w.Squads.Find(p.SquadId) is { } sq && w.Characters.TryResolveNext(sq.Leader, out int sl) ? new Vector2(w.Characters.Next[sl].Position.X, w.Characters.Next[sl].Position.Z) : p.Position;
                    if (p.State.ToString() == "Loaded") seen++;
                    foreach (var e in ends) if (Vector2.Distance(where, new(e.Position.X, e.Position.Z)) < MathF.Max(e.Town.Radius, 500) + 170 && lastEnd != e.Town.Name && (p.State.ToString() != "Loaded" || Vector2.Distance(where, new(e.Position.X, e.Position.Z)) < 800))
                        { lastEnd = e.Town.Name; legs++; Console.WriteLine($"ARRIVED {e.Town.Name} hour {w.GameHours - t0:F1} {p.State}"); }
                    if (w.GameHours - t0 >= mark) { mark += 2; Console.WriteLine($"h {w.GameHours - t0:F0} {p.State} at {where}"); } }
                Console.WriteLine($"ROUND {part}: {legs} leg(s) in {w.GameHours - t0:F1} h, loaded {100.0 * seen / n:F0}% of the time");
                return 0;
            }
            if (wear && part == "dead")
            {
                var r0 = roster.Recruiters[1]; w.RunTick(); w.RunTick();
                foreach (var p in w.Platoons.All.Where(p => p.TemplateId == r0.Squad).ToList()) w.Platoons.Remove(p.Id, PlatoonGone.LostFight);
                w.Uniques.Died(r0.Character, false); for (int i = 0; i < 5; i++) w.RunTick();
                var pl = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).First(id => Cold(w, id)?.IsPlayer == true);
                var q = w.Platoons.All.First(p => p.TemplateId == r0.Squad).Position; var v = new Vector3(q.X + 300, setup.Walk.GroundHeight(q.X + 300, q.Y), q.Y);
                w.Commands.Enqueue(new DebugTeleport([pl], v) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(v) { Tick = w.Tick }); Until(w, 0.6, () => false);
                Console.WriteLine($"dead in the save: unique {w.Uniques.Find(r0.Character)?.State}, visible beside the player: " + Enumerable.Range(0, w.Characters.HighWater).Any(i => w.Characters.Next[i].Alive && w.Characters.Cold(i)?.RecordId == r0.Character));
                return 0;
            }
            if (wear && part == "fight")
            {
                w.RunTick(); w.RunTick(); var r0 = roster.Recruiters[1]; var rel = setup.Data.Relations; int th = rel.IndexOf(r0.Faction);
                var foes = Enumerable.Range(0, setup.Data.Factions.Count).Where(f => Meitou.Simulation.Aggro.AggroSystem.IsEnemy(rel, th, f) || Meitou.Simulation.Aggro.AggroSystem.IsEnemy(rel, f, th)).ToList();
                Console.WriteLine($"FOES of Tech Hunters: {string.Join(", ", foes.Select(f => setup.Data.FactionRecord(f).Name))}");
                var pl = w.Platoons.All.First(p => p.TemplateId == r0.Squad); int id0 = pl.Id;
                var foe = w.Platoons.All.Where(p => !p.Pinned && p.State.ToString() == "Unloaded" && foes.Contains(p.Faction)).OrderByDescending(p => p.Size).FirstOrDefault();
                Console.WriteLine($"foe {foe?.TemplateId} size {foe?.Size}; recruiter {pl.Id} {pl.State}");
                // once made, so the unique is claimed, then stored
                var me = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).First(id => Cold(w, id)?.IsPlayer == true);
                void At(Vector2 v) { var q = new Vector3(v.X, setup.Walk.GroundHeight(v.X, v.Y), v.Y); w.Commands.Enqueue(new DebugTeleport([me], q) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(q) { Tick = w.Tick }); w.RunTick(); }
                At(pl.Position + new Vector2(300, 0)); Until(w, 0.3, () => false); Console.WriteLine($"near: {pl.State}"); At(pl.Position + new Vector2(30000, 0)); Until(w, 0.8, () => false); Console.WriteLine($"far: {pl.State}");
                var some = setup.Db.OfType(Meitou.Data.Fcs.FcsRecordType.SquadTemplate).First(q => q.StringId != r0.Squad && q.GetReferences("squad").Any());
                var enemy = new Platoon { Id = w.Platoons.NextId(), Origin = pl.Origin, TemplateId = some.StringId, Faction = foes[0], Key = 77, Size = 20, Position = pl.Position, Persistent = true };
                w.Platoons.Add(enemy); Console.WriteLine($"staged {setup.Data.FactionRecord(foes[0]).Name} x20 beside the recruiter ({pl.State})");
                for (int k = 0; k < 200 && w.Platoons.Find(id0) is not null; k++) { if (enemy.State.ToString() == "Unloaded") enemy.Position = pl.Position; w.RunTick(); }
                w.Platoons.Remove(enemy.Id, PlatoonGone.Despawned); Until(w, 0.1, () => false);
                var now = w.Platoons.All.FirstOrDefault(p => p.TemplateId == r0.Squad);
                Console.WriteLine($"after meeting: first platoon {(w.Platoons.Find(id0) is null ? "GONE" : "still there")}, now {now?.Id}, unique {w.Uniques.Find(r0.Character)?.State}");
                if (now is not null) { At(now.Position + new Vector2(300, 0)); Until(w, 0.5, () => false); }
                Console.WriteLine("visible beside the player: " + Enumerable.Range(0, w.Characters.HighWater).Any(i => w.Characters.Next[i].Alive && w.Characters.Cold(i)?.RecordId == r0.Character));
                return 0;
            }
            if (wear && part == "nude")
            {
                foreach (var c in setup.Db.OfType(Meitou.Data.Fcs.FcsRecordType.Character).Where(c => c.StringId.Contains("KUO") || c.StringId.Contains("Kuo")))
                {
                    var slots = c.GetReferences("clothing").Where(x => x.Values.Value0 > 0 && x.Values.Value1 > 0).Select(x => setup.Db.Find(x.TargetStringId)?.GetInt("slot", 5) ?? -1).ToHashSet();
                    if (!slots.Contains(5) || !slots.Contains(6)) Console.WriteLine($"NUDE {c.Name} | {c.StringId} | body {slots.Contains(5)} legs {slots.Contains(6)} missing {slots.Contains(-1)} | race {string.Join("/", c.GetReferences("race").Select(x => setup.Db.Find(x.TargetStringId)?.Name))} | {c.GetPath("body")}");
                }
                return 0;
            }
            if (wear) { Wear(w, roster, setup); return 0; }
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
            if (Cold(w, player)?.Medical?.Incapacitated == true) { w.Commands.Enqueue(new DebugWake([player]) { Tick = w.Tick }); Until(w, 0.1, () => Cold(w, player)?.Medical?.Incapacitated == false); }
            w.Player.Selection.Clear();
            w.Player.Selection.Add(player);
            var money = w.Player.Money;
            var startTime = w.GameHours;
            Call(w, system);
            Call(w, system);
            foreach (var q in w.Platoons.All.Where(p => roster.Recruiters.Any(r => r.Squad == p.TemplateId))) Console.WriteLine($"BEFORE {q.TemplateId} {q.State} {q.Position} target {q.Target} dead {q.Dead} prison {q.Imprisoned}");
            Console.WriteLine($"BEFORE player {Cold(w, player)?.Name} at {w.Characters.Next[player.Slot].Position} spot {spot} walkable {setup.Walk.IsWalkable(spot.X, spot.Z)} down {Cold(w, player)?.Medical?.Incapacitated} carried {Cold(w, player)?.CarriedBy} status '{Status(system)}'");
            bool chosen = Until(w, 0.5, () => Status(system)?.Contains("is coming") == true);
            Console.WriteLine($"AFTER status '{Status(system)}' player at {w.Characters.Next[player.Slot].Position}");
            Check(chosen, "call chooses a recruiter and coalesces duplicate clicks");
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
                int tr = 0; Check(Until(w, 2.2, () => { var ap = w.Platoons.All.First(p => p.TemplateId == route.Squad); if (tr++ % 500 == 0) { var lp = w.Squads.Find(ap.SquadId) is { } sq && w.Characters.TryResolveNext(sq.Leader, out int ls) ? w.Characters.Next[ls].Position : default; Console.WriteLine($"TRACE {w.GameHours - started:F2}h {Status(system)} {ap.State} pos {ap.Position} body {lp} held {ap.Held} goal {ap.ModGoal} point {ap.Point} me {w.Characters.Next[player.Slot].Position} talk {dialogue.PublishConversation() is not null} go {w.Characters.Cold(player.Slot)?.Name}"); } return Status(system)?.Contains("is waiting") == true; }),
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

    static void Wear(World w, RecruiterRoster roster, Determinism.Setup setup)
    {
        var player = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).First(id => Cold(w, id)?.IsPlayer == true);
        CharacterId Npc(string rec) => Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.IdOf).Where(id => Cold(w, id)?.RecordId == rec).DefaultIfEmpty(CharacterId.None).First();
        void Go(Vector3 to) {
            w.Commands.Enqueue(new StopCommand([player]) { Tick = w.Tick });
            w.Commands.Enqueue(new DebugTeleport([player], to) { Tick = w.Tick });
            w.Commands.Enqueue(new FocusCommand(to) { Tick = w.Tick }); w.RunTick(); }
        Vector3 G(float x, float z) => new(x, setup.Walk.GroundHeight(x, z), z);
        w.RunTick(); w.RunTick();
        foreach (var r in roster.Recruiters)
            foreach (var kind in new[] { "clothing" })
                foreach (var c in setup.Db.Find(r.Character)!.GetReferences(kind))
                { var it = setup.Db.Find(c.TargetStringId); Console.WriteLine($"DATA {r.Name}: {c.TargetStringId} {it?.Name ?? "MISSING"} type {it?.Type} slot {it?.GetInt("slot", -1)} v {c.Values.Value0}/{c.Values.Value1}/{c.Values.Value2} races {string.Join(",", it?.GetReferences("races").Select(x=>x.TargetStringId) ?? [])} excl {string.Join(",", it?.GetReferences("races exclude").Select(x=>x.TargetStringId) ?? [])}"); }
        void Show(string tag, RecruiterDefinition r) {
            var id = Npc(r.Character); var c = Cold(w, id);
            Console.WriteLine($"WEAR {tag} {r.Name}: " + (c is null ? "NOT LOADED" : $"'{c.Name}' female {c.Appearance?.Female} race {c.Appearance?.Race?.Name} body {c.Appearance?.BodyFile} items [" + string.Join(", ", c.Inventory?.Items.Select(i => $"{setup.Db.Find(i.Record)?.Name}@{i.Section}") ?? []) + "]")); }
        string part = Environment.GetEnvironmentVariable("PART") ?? "visits";
        if (part == "visits") foreach (var r in roster.Recruiters)
            for (int round = 0; round < 2; round++)
            {
                var p = w.Platoons.All.Single(p => p.TemplateId == r.Squad);
                Go(G(p.Position.X + 300, p.Position.Y));
                Until(w, 0.5, () => Cold(w, Npc(r.Character)) is not null);
                Show($"visit{round}", r);
                Go(G(p.Position.X + 30000, p.Position.Y + 10000));
                Until(w, 1, () => false);
                p = w.Platoons.All.Single(p => p.TemplateId == r.Squad);
                Console.WriteLine($"  away: {p.State}");
            }
        var hubSite = roster.Recruiters[0].Circuit;
        var mara = roster.Recruiters[0];
        var hub = setup.Data.Sites.First(s => s.Record.Id == hubSite[0]).Position; var squin = setup.Data.Sites.First(s => s.Record.Id == hubSite[1]).Position;
        Console.WriteLine($"SITES {setup.Data.Sites.First(s => s.Record.Id == hubSite[0]).Town.Name} {hub}; {setup.Data.Sites.First(s => s.Record.Id == hubSite[1]).Town.Name} {squin}");
        if (part != "visits") foreach (var home in new[] { part == "hub" ? hub : squin }) {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Go(G(home.X, home.Z));
            var other = home == hub ? squin : hub; var mp = w.Platoons.All.First(p => p.TemplateId == mara.Squad);
            float f = float.Parse(Environment.GetEnvironmentVariable("FROM") ?? "0.3", System.Globalization.CultureInfo.InvariantCulture);
            if (mp.State.ToString() == "Unloaded") mp.Position = new(home.X + (other.X - home.X) * f, home.Z + (other.Z - home.Z) * f);
            mp.Target = Enumerable.Range(0, setup.Data.Sites.Count).First(i => setup.Data.Sites[i].Position == home);
            Console.WriteLine($"START home {home} mara {mp.State} at {mp.Position}");
            double t0 = w.GameHours; int last = -99; int changes = 0;
            while (w.GameHours < t0 + 48 && clock.Elapsed.TotalSeconds < 75) {
                double e = w.GameHours + 1;
                float near = float.MaxValue; int loadedTicks = 0, n = 0; Vector2 at = default; string items = "";
                while (w.GameHours < e) { w.RunTick(); n++;
                    var p = w.Platoons.All.FirstOrDefault(p => p.TemplateId == mara.Squad); if (p is null) continue;
                    var c = Cold(w, Npc(mara.Character));
                    if (p.Target != last && changes++ < 14) { Console.WriteLine($"  tick {w.Tick} {p.State} target {last} -> {p.Target} ({(p.Target < 0 ? "none" : setup.Data.Sites[p.Target].Town.Name)}) at {p.Position}"); } last = p.Target;
                    at = c is not null ? new(w.Characters.Next[Npc(mara.Character).Slot].Position.X, w.Characters.Next[Npc(mara.Character).Slot].Position.Z) : p.Position;
                    near = Math.Min(near, Vector2.Distance(at, new(home.X, home.Z)));
                    if (c is not null) { loadedTicks++; items = string.Join(",", c.Inventory?.Items.Select(i => setup.Db.Find(i.Record)?.Name) ?? []) + $" tgt {(p.Target < 0 ? "none" : setup.Data.Sites[p.Target].Town.Name)} point {p.Point} job {p.Job} state {c.SlaveState} prison {c.IsImprisoned}"; } }
                Console.WriteLine($"HOUR {w.GameHours - t0:F0} at {at} nearest {near:F0} loaded {100.0 * loadedTicks / n:F0}% items {items}");
            } }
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
