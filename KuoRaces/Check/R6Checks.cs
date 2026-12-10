using KuoRaces.Gestures;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;

/// <summary>R6's offline rules (plan kenshi-races/kuo-races-R6-plan.md §4): drill, events (a fight won, a town taken, a march, a recruit),
/// the player's ordered gestures and the peoples' flavour, on fake crowds over the overhaul's real kuo-gestures.json (format /2).</summary>
static class R6Checks
{
    const float Tick = 1f / 30;

    static CharacterView V(int slot, TaskType? row = null, FundamentalType cls = FundamentalType.Civilian, float x = 0, float z = 0, int gen = 1,
        bool player = false, bool holds = true, bool combat = false, float speed = 0, int faction = 1, int squad = -1) =>
        new(slot, gen, player, holds, combat, false, false, false, true, speed, Contexts.Idle, row is { } r ? (int)r : -1, cls, false, x, z, faction, squad);

    static Func<int, int, ulong, ulong> Roller(ulong seed) => (slot, gen, n) =>
        Meitou.Simulation.Rng.Hash(seed, (uint)slot | ((ulong)(uint)gen << 32), (Meitou.Simulation.RngPurpose)0x8000_1234u, n);

    public static void Run(Action<bool, string> check, GestureFile file)
    {
        var on = new GestureSettings();
        var roll = Roller(42);
        GestureFile Always(GestureFile f) => f with
        {
            Drill = f.Drill! with { Chance = 1 },
            Events = f.Events!.Select(e => e with { Share = 1 }).ToList(),
            Contexts = f.Contexts!.Select(c => c with { Chance = 1 }).ToList(),
        };
        Scheduler New(bool always = true) => new(GestureCatalog.Build(always ? Always(file) : file, _ => true), Tick);

        Console.WriteLine("-- gestures R6: the overhaul's file");
        var cat = GestureCatalog.Build(file, _ => true);
        check(cat.Drill is { MinSquad: 3, Hours: [6, 9] } && cat.Drill.Clips.Count >= 10, $"drill: 06:00-09:00, squads of 3 or more, {cat.Drill?.Clips.Count} clips");
        check(cat.Events.Count == 4 && Enum.GetValues<EventKind>().All(cat.Events.ContainsKey), "the four events, each with clips (gestures.py EVENTS = the code's)");
        check(cat.Flavours.Select(f => f.Key).SequenceEqual(["sunmane-pride", "rook-court", "tidebound"]), "the three peoples' flavour");
        check(cat.Verbs.Select(v => v.Key).SequenceEqual(["bow", "wave", "cheer", "chat", "shout", "stomp"]) && cat.Verbs.All(v => v.Caption.StartsWith("Gesture: ")),
            "six right-click rows, \"Gesture: ...\"");
        var none = GestureCatalog.Build(file, _ => false);
        check(none.Empty && none.Drill is null && none.Events.Count == 0 && none.Verbs.Count == 0 && none.Flavours.Count == 0,
            "without Kenshi Races: no drill, no event, no row, no flavour");

        Console.WriteLine("-- gestures R6: drill");
        var s = New();
        long beat = s.BeatTicks;
        long dawn = beat * 10;
        var squad = Enumerable.Range(0, 4).Select(i => V(i, TaskType.StandAtGuardNodeHomebuilding, FundamentalType.Military, x: i * 10, squad: 5)).ToList();
        s.Beat(dawn, 7, squad, on, 1, roll);
        var plays = squad.Select(v => s.Plays.GetValueOrDefault(v.Slot)).ToList();
        check(plays.All(p => p.Context == Context.Drill && p.Start == dawn) && plays.Select(p => p.Clip).Distinct().Count() == 1,
            $"4 soldiers of one squad at 07:00: all drill, one clip ({s.Catalog.Clips[plays[0].Clip].Name}), on one tick (no 20 % cap)");
        check(plays.All(p => p.Ticks * Tick >= s.Catalog.Drill!.PlaySeconds - 0.1f), $"  a session lasts at least {s.Catalog.Drill!.PlaySeconds} s ({plays[0].Ticks * Tick:0.0} s)");
        s.EndPlays(plays[0].End, slot => squad[slot]);
        long next = (plays[0].End / beat + 1) * beat;
        s.Beat(next, 7, squad, on, 1, roll);
        check(!s.Plays.Values.Any(p => p.Context == Context.Drill), "  not again within the squad's cooldown (4 game hours)");
        var late = New();
        late.Beat(dawn, 12, squad, on, 1, roll);
        check(!late.Plays.Values.Any(p => p.Context == Context.Drill), "at noon: no drill");
        var few = New();
        few.Beat(dawn, 7, squad.Take(2).ToList(), on, 1, roll);
        check(!few.Plays.Values.Any(p => p.Context == Context.Drill), "2 of a squad: no drill (min 3)");
        var civ = New();
        civ.Beat(dawn, 7, [.. squad.Select(v => v with { Class = FundamentalType.Civilian })], on, 1, roll);
        check(!civ.Plays.Values.Any(p => p.Context == Context.Drill), "townsfolk in a squad: no drill");
        var guards = New();
        guards.Beat(dawn, 7, [.. squad.Select(v => v with { Class = FundamentalType.LawEnforcement })], on, 1, roll);
        check(guards.Stats.Drills == 1 && guards.Plays.Values.All(p => p.Context == Context.Drill) && guards.Plays.Count == 4,
            "town guards (class Law Enforcement) in a squad drill too");
        check(guards.Stats.DrillCandidates == 4 && guards.Stats.DrillSquads == 1, "  the status line counts the drill beat: 4 soldiers, 1 squad");
        var inside = New();
        inside.Beat(dawn, 7, [.. squad.Select(v => v with { Indoors = true })], on, 1, roll);
        check(!inside.Plays.Values.Any(p => p.Context == Context.Drill), "soldiers indoors (a guardhouse, a bar): no drill");
        var lone = New();
        lone.Beat(dawn, 7, [.. squad.Select(v => v with { Squad = -1 })], on, 1, roll);
        check(!lone.Plays.Values.Any(p => p.Context == Context.Drill), "soldiers in no squad: no drill");
        var gate = New();
        gate.Beat(dawn, 7, [.. squad.Select(v => v with { Row = (int)TaskType.ManTheGate })], on, 1, roll);
        check(!gate.Plays.Values.Any(p => p.Context == Context.Drill), "soldiers manning a gate keep watch: no drill");
        var offD = New();
        offD.Beat(dawn, 7, squad, new GestureSettings { Drill = false }, 1, roll);
        check(!offD.Plays.Values.Any(p => p.Context == Context.Drill), "the drill setting off: none");
        var two = New();
        two.Beat(dawn, 7, [.. squad, .. squad.Select(v => v with { Slot = v.Slot + 10, Squad = 6 })], on, 1, roll);
        check(two.Stats.Drills == 2 && two.Plays.Count == 8, "two squads side by side: each drills, all 8");

        Console.WriteLine("-- gestures R6: events (KUO's war)");
        var e = New();
        long t = 3000;
        var town = Enumerable.Range(0, 10).Select(i => V(i, x: i * 30, faction: 7))
            .Concat([V(20, x: 100, faction: 8), V(21, x: 5000, faction: 7)]).ToList();
        check(e.Post(EventKind.TownTaken, 7, 0, 0, 50, t), "a town taken is posted (radius 50 m: the town's)");
        e.Second(t, town, [], on, roll);
        var cheer = e.Plays.Where(kv => kv.Value.Context == Context.Event).Select(kv => kv.Key).ToList();
        check(cheer.Count == 10 && cheer.All(slot => slot < 10), $"  the victors in the town play it ({cheer.Count}), not another faction, not one 500 m off");
        check(cheer.All(slot => new[] { "VictoryCheer", "Victory", "VictoryFistPump", "SwordShout" }.Contains(e.Catalog.Clips[e.Plays[slot].Clip].Name)),
            "  with the victory clips");
        e.EndPlays(cheer.Max(slot => e.Plays[slot].End), sl => town.First(v => v.Slot == sl));
        e.Second(t + 600, town, [], on, roll);
        check(!e.Plays.Values.Any(p => p.Context == Context.Event), "  each once in the window");
        e.Second(t + (long)(301 / Tick), town, [], on, roll);
        check(e.Windows.Count == 0, "  the window closes after its 300 s");
        var half = New(always: false);
        half.Post(EventKind.TownTaken, 7, 0, 0, 50, t);
        half.Second(t, town, [], on, roll);
        int started = half.Plays.Count;
        check(started == 5, $"with the design's share (0.5): at most half of them ({started} of 10)");
        var offE = New();
        offE.Post(EventKind.March, 7, 0, 0, 0, t);
        offE.Second(t, town, [], new GestureSettings { Events = false }, roll);
        check(offE.Plays.Count == 0, "the events setting off: none");
        var march = New();
        march.Post(EventKind.March, 7, 0, 0, 0, t);
        march.Second(t, town, [], on, roll);
        check(march.Plays.Count == 10 && march.Plays.Values.All(p => march.Catalog.Clips[p.Clip].Name is "SwordShout" or "AngryGroundStomp" or "AngryGroundStomp2"),
            "a march: its faction's people at the staging town shout and stomp (design radius 300 m)");
        check(!New().Post(EventKind.TownTaken, -1, 0, 0, 50, t), "an event for no faction is dropped");
        string Det(ulong seed)
        {
            var d = New(always: false);
            d.Post(EventKind.TownTaken, 7, 0, 0, 50, t);
            d.Second(t, town, [], on, Roller(seed));
            return string.Join(",", d.Plays.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value.Clip}"));
        }
        check(Det(3) == Det(3) && Det(3).Length > 0, "the same world and seed: the same players and clips");

        Console.WriteLine("-- gestures R6: a fight won");
        var f = New();
        var guard = V(1, faction: 3);
        f.Second(100, [guard with { InCombat = true }], [], on, roll);
        f.Second(130, [guard], [(50, 0, 4)], on, roll);
        check(f.Plays.TryGetValue(1, out var won) && won.Context == Context.Event, "out of a fight, a foe down 5 m away: he cheers");
        var g2 = New();
        g2.Second(100, [guard with { InCombat = true }], [], on, roll);
        g2.Second(130, [guard], [(50, 0, 3)], on, roll);
        check(g2.Plays.Count == 0, "  only his own side down: no cheer");
        var g3 = New();
        g3.Second(100, [guard with { InCombat = true }], [], on, roll);
        g3.Second(130, [guard], [(500, 0, 4)], on, roll);
        check(g3.Plays.Count == 0, "  the foe down 50 m off: no cheer");
        var g4 = New();
        g4.Second(100, [guard with { InCombat = true }], [], on, roll);
        g4.Second(100 + (long)(40 / Tick), [guard], [(50, 0, 4)], on, roll);
        check(g4.Plays.Count == 0, "  40 s after the fight: too late");
        var g5 = New();
        var mine = guard with { Player = true };
        g5.Second(100, [mine with { InCombat = true }], [], on, roll);
        g5.Second(130, [mine], [(50, 0, 4)], on, roll);
        check(g5.Plays.Count == 0, "  your own people never cheer by themselves");
        var g6 = New();
        g6.Second(100, [guard with { InCombat = true }], [], on, roll);
        g6.Second(130, [guard with { Speed = 3 }], [(50, 0, 4)], on, roll);
        g6.Second(160, [guard], [(50, 0, 4)], on, roll);
        check(g6.Plays.Count == 1, "  still running after the fight: he cheers once he stands");

        Console.WriteLine("-- gestures R6: a recruit");
        var rec = New();
        var man = V(5, faction: 9);
        rec.Second(100, [man], [], on, roll);
        rec.Second(130, [man with { Player = true, AiHolds = false, Faction = 0 }], [], on, roll);
        check(rec.Plays.TryGetValue(5, out var bow) && bow.Ordered && rec.Catalog.Clips[bow.Clip].Name == "GentlemansBow", "a man who has just joined you bows");
        rec.EndPlays(131, _ => man with { Player = true, Speed = 2, Faction = 0 });
        check(rec.Plays.Count == 0, "  and stops when he walks off");
        var born = New();
        born.Second(100, [man with { Player = true }], [], on, roll);
        born.Second(130, [man with { Player = true }], [], on, roll);
        check(born.Plays.Count == 0, "one already yours when first seen (a loaded game): no bow");

        Console.WriteLine("-- gestures R6: your people's gestures");
        var o = New();
        var me = V(2, player: true, holds: false);
        check(o.Order(50, "cheer", [me], on) && o.Plays[2].Ordered && o.Catalog.Clips[o.Plays[2].Clip].Name == "VictoryCheer", "\"Gesture: Cheer\": he cheers at once");
        o.EndPlays(51, _ => me);
        check(o.Plays.Count == 1, "  and goes on while he stands");
        o.EndPlays(52, _ => me with { Speed = 3 });
        check(o.Plays.Count == 0, "  a move ends it");
        check(!New().Order(50, "bow", [me with { Speed = 3 }], on), "one walking: nothing");
        check(!New().Order(50, "bow", [V(3)], on), "an NPC: nothing");
        check(!New().Order(50, "bow", [me with { InCombat = true }], on), "one in a fight: nothing");
        check(!New().Order(50, "dance", [me], on), "an unknown verb: nothing");
        check(!New().Order(50, "bow", [me], new GestureSettings { YourPeople = false }), "the setting off: nothing");
        var o2 = New();
        o2.Order(50, "wave", [me], on);
        o2.EndPlays(o2.Plays[2].End, _ => me);
        check(o2.Plays.Count == 0 && o2.Order(o2.Stats.Ordered + 200, "wave", [me], on), "  no cooldown: you may tell him again at once");

        // the right-click rows themselves (GestureMenu, on the host thread): a live run cannot hold the right button the game's menu needs
        var menu = new GestureMenu(cat.Verbs);
        var me1 = new Meitou.Simulation.CharacterId(2, 0);
        var other = new Meitou.Simulation.CharacterId(9, 0);
        var queued = new List<Meitou.Simulation.SimCommand>();
        Meitou.Game.Ui.UiMenuContext Ctx(Meitou.Simulation.CharacterId target, IReadOnlyList<Meitou.Simulation.CharacterId> selected)
        {
            var snap = (Meitou.Simulation.CharacterSnapshot)Activator.CreateInstance(typeof(Meitou.Simulation.CharacterSnapshot), nonPublic: true)!;
            typeof(Meitou.Simulation.CharacterSnapshot).GetProperty("Id")!.SetValue(snap, target);
            return new Meitou.Game.Ui.UiMenuContext(snap, selected, default, () => false, () => 1234, queued.Add);
        }
        GestureSettings.Live.YourPeople = true;
        var rows = menu.Rows(Ctx(me1, [me1, other])).ToList();
        check(rows.Select(r => r.Caption).SequenceEqual(cat.Verbs.Select(v => v.Caption)), $"right click on one of your selection: the six rows ({rows.Count})");
        rows[0].Choose();
        check(queued is [GestureOrder { Verb: "bow", Characters.Count: 2, Tick: 1234 }], "  a row queues the order for the whole selection, at the tick it was chosen");
        check(!menu.Rows(Ctx(other, [me1])).Any(), "right click on someone not selected: no rows (the game's menu stays as it was)");
        check(!menu.Rows(Ctx(me1, [])).Any(), "no selection: no rows");
        GestureSettings.Live.YourPeople = false;
        check(!menu.Rows(Ctx(me1, [me1])).Any(), "the setting \"Your people's gestures\" off: no rows");
        GestureSettings.Live.YourPeople = true;

        Console.WriteLine("-- gestures R6: the peoples' flavour");
        int Flavoured(int faction, GestureSettings st)
        {
            var fl = New();
            int tide = fl.Catalog.Flavours.First(x => x.Key == "tidebound").Index;
            fl.SetFlavourFactions(new Dictionary<int, int> { [7] = tide });
            var crowd = Enumerable.Range(0, 300).Select(i => V(i, x: i * 700, faction: faction)).ToList();
            fl.Beat(beat, 12, crowd, st, 1, roll);
            var tideClips = fl.Catalog.Flavours[tide].Clips.Select(w => w.Clip.Name).ToHashSet();
            return fl.Plays.Values.Count(p => tideClips.Contains(fl.Catalog.Clips[p.Clip].Name)
                                              && !fl.Catalog.Contexts[Context.Street].Clips.Any(w => w.Clip == fl.Catalog.Clips[p.Clip]));
        }
        int tidebound = Flavoured(7, on);
        check(tidebound > 0, $"300 Tidebound in the street: some play the people's own clips ({tidebound}: kung fu, sitting cross-legged)");
        check(Flavoured(8, on) == 0, "  others never");
        check(Flavoured(7, new GestureSettings { Flavour = false }) == 0, "  the flavour setting off: never");
    }
}
