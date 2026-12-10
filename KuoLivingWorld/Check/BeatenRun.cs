using System.Numerics;
using System.Text.Json;
using HarmonyLib;
using KuoLookalikes;
using Meitou.Content;
using Meitou.Data;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// (KUO 3.9.0, a player's report: "Some of the npcs that need to be beat to recruit can't be recruited even after I beat them several times. I've only
/// had success with one from deadcat.") Over the real data and the engine's own squad memory: a Lookalike's "beat me first" join line asks for the
/// "defeated my squad" memory of the player (tag 7, read as <c>DialogueSystem</c>'s DC_HAS_TAG reads it). The engine's rule (<c>SquadDefeat.After</c>,
/// called after a melee blow) writes it only when the whole squad is down: with his escorts on their feet, knocking the Lookalike out leaves nothing
/// (the report). With Kuo Lookalikes' blow hook (Beaten.cs) the player's people knocking the Lookalike himself out is remembered, also when he drops
/// after the blows (bleeding), but not when someone else struck him last, not long after the blow, and not for one who joined the player.
/// <c>beaten &lt;order.json&gt; [--nohook]</c>: --nohook shows the report's case without the fix.
/// </summary>
static class BeatenRun
{
    static int fails, passes;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("beaten <order.json> [--nohook]"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var setup = Determinism.LoadSetup(install, lo);
        bool hooked = !args.Contains("--nohook");

        var marked = setup.Db.OfType(Meitou.Data.Fcs.FcsRecordType.Character).Where(r => r.GetBool(Keeper.Marker)).ToList();
        var lookalike = marked.FirstOrDefault(r => r.Name == "Isric Fallow") ?? marked.OrderBy(r => r.StringId, StringComparer.Ordinal).FirstOrDefault();
        Line(lookalike is not null, $"the data has Lookalikes ({marked.Count} records marked; this check uses {lookalike?.Name})");
        if (lookalike is null) return 1;

        var harmony = new Harmony("kuo.check.beaten");
        if (hooked) Line(BlowHook.Install(harmony) == "on", "the blow hook installs on the engine (FactionDeeds.Blow)");
        var keeper = new Keeper(setup.Db, null);
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions { SynchronousPaths = true, Population = new PopulationSettings { Background = false } })
            .Systems.Append(keeper);
        var w = new World(new WorldSettings { Seed = 1, Threads = 1, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        setup.Data.Relations.Reset();
        try
        {
            var pop = w.Systems.OfType<PopulationSystem>().Single();
            var memory = w.SystemOf<DialogueSystem>()!.Memory;
            var deeds = w.Systems.OfType<CombatSystem>().Single().Deeds;
            Line(deeds is not null, "the engine books blows (FactionDeeds)");
            var defeat = typeof(CombatSystem).Assembly.GetType("Meitou.Simulation.Combat.SquadDefeat")!.GetMethod("After",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
            int n = 0;
            // open country, far from every town (the map's corner)
            CharacterId Put(string rec, bool player = false) => pop.SpawnSandbox(w, rec, new Vector2(-150000 + n++ * 2000, -150000), player: player);
            var me = Put("510-gamedata.base", player: true);
            var stranger = Put("510-gamedata.base");
            for (int i = 0; i < 3; i++) w.RunTick();

            // a Lookalike leading a squad of two escorts (as every Lookalike who joins by a beating does)
            (CharacterId Head, CharacterId[] Escorts, int Squad) Band()
            {
                var head = Put(lookalike.StringId);
                var squadId = w.Characters.Cold(head.Slot)!.SquadId;
                var squad = w.Squads.Find(squadId)!;
                var escorts = new CharacterId[2];
                for (int i = 0; i < 2; i++)
                {
                    escorts[i] = Put("510-gamedata.base");
                    var c = w.Characters.Cold(escorts[i].Slot)!;
                    if (c.SquadId >= 0) w.Squads.Remove(c.SquadId);
                    c.SquadId = squadId;
                    squad.Members.Add(escorts[i]);
                }
                return (head, escorts, squadId);
            }
            void Down(CharacterId c) => w.Characters.Cold(c.Slot)!.Medical!.KnockOut(600);
            bool Remembers(int squad) => (memory.Find(w, squad, me)?.Long >> MemoryTag.DefeatedMySquad & 1) == 1;
            void Tick() { w.RunTick(); }

            // 1. The engine's own rule: the head out cold, the escorts on their feet: the melee blow writes nothing; all three down: it does.
            var a = Band();
            Down(a.Head);
            defeat.Invoke(null, [w, memory, me.Slot, a.Head.Slot]);
            Line(!Remembers(a.Squad), "the game's own rule: knocking the Lookalike out while his escorts stand writes no \"defeated my squad\" memory (the report)");
            foreach (var e in a.Escorts) Down(e);
            defeat.Invoke(null, [w, memory, me.Slot, a.Head.Slot]);
            Line(Remembers(a.Squad), "the game's own rule: once all three are down a melee blow writes it");

            // 2. The player's people knock the Lookalike out, his escorts standing: remembered (with the hook).
            var b = Band();
            Down(b.Head);
            deeds!.Blow(w, me.Slot, b.Head.Slot, true, false);
            Tick();
            Line(hooked ? Remembers(b.Squad) : !Remembers(b.Squad), hooked
                ? "your blow knocks the Lookalike out, escorts standing: his squad remembers you beat it (the join line's condition holds)"
                : "without the hook: your blow knocks the Lookalike out, escorts standing: nothing is remembered (the report's case)");
            if (!hooked) goto done;

            // 3. Struck, then down a little later with no blow (bleeding): remembered.
            var c3 = Band();
            deeds.Blow(w, me.Slot, c3.Head.Slot, false, false);
            Tick();
            Line(!Remembers(c3.Squad), "a blow that leaves him standing is not a beating");
            w.GameHours += 0.5;
            Down(c3.Head);
            Tick();
            Line(Remembers(c3.Squad), "he drops half an hour after your blow (no blow of his own downing him): remembered");

            // 4. Someone else struck him last: not yours.
            var d4 = Band();
            deeds.Blow(w, me.Slot, d4.Head.Slot, false, false);
            Down(d4.Head);
            deeds.Blow(w, stranger.Slot, d4.Head.Slot, true, false);
            Tick();
            Line(!Remembers(d4.Squad), "the last blow was someone else's: not remembered as your beating");

            // 5. Too long after your blow.
            var e5 = Band();
            deeds.Blow(w, me.Slot, e5.Head.Slot, false, false);
            Tick();
            w.GameHours += Keeper.BeatenHours + 1;
            Down(e5.Head);
            Tick();
            Line(!Remembers(e5.Squad), $"down more than {Keeper.BeatenHours} game hours after your last blow: not remembered");

            // 6. One who joined you is not "beaten into joining" again (and the memory is not written for your own people).
            var f6 = Band();
            w.Characters.Cold(f6.Head.Slot)!.Faction = w.Player.Faction;
            Down(f6.Head);
            deeds.Blow(w, me.Slot, f6.Head.Slot, true, false);
            Tick();
            Line(!Remembers(f6.Squad), "a Lookalike in your faction: nothing written");
            Line(keeper.Status().Contains("beaten by your people this session", StringComparison.Ordinal), $"the status line counts them ({keeper.Status()})");
        done:;
        }
        finally
        {
            harmony.UnpatchAll("kuo.check.beaten");
            w.Dispose();
            setup.Data.Relations.Reset();
        }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  beaten: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}
