using KuoRaces.Gestures;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;

/// <summary>The gestures' offline rules (plan kuo-races-R2-plan.md T4): the context tests and every exclusion, the catalog over the
/// overhaul's real kuo-gestures.json, and the scheduler on fake crowds: the cap per place, cooldowns, early ends, deterministic rolls,
/// settings, hours, bows.</summary>
static class GestureChecks
{
    const float Tick = 1f / 30;
    const float Moving = 0.5f;

    static CharacterView V(int slot, byte task = Contexts.Idle, TaskType? row = null, FundamentalType cls = FundamentalType.Civilian,
        float x = 0, float z = 0, int gen = 1, bool player = false, bool holds = true, bool combat = false, bool blocked = false,
        bool jailed = false, bool carrying = false, bool race = true, float speed = 0, bool seat = false, int? rawRow = null) =>
        new(slot, gen, player, holds, combat, blocked, jailed, carrying, race, speed, task, rawRow ?? (row is { } r ? (int)r : -1), cls, seat, x, z);

    /// <summary>A deterministic roll from (seed, slot, generation, counter), standing in for Rng.Hash.</summary>
    static Func<int, int, ulong, ulong> Roller(ulong seed) => (slot, gen, n) =>
        Meitou.Simulation.Rng.Hash(seed, (uint)slot | ((ulong)(uint)gen << 32), (Meitou.Simulation.RngPurpose)0x8000_1234u, n);

    public static void Run(Action<bool, string> check, string realFile)
    {
        Console.WriteLine("-- gestures: contexts");
        Context? C(CharacterView v) => Contexts.Classify(v, Moving);
        check(C(V(1, row: TaskType.StandAtShopkeeperNode, cls: FundamentalType.Trader)) == Context.Shop, "a shopkeeper at his node: shop");
        check(C(V(1, row: TaskType.StandAtGuardNodeHomebuilding, cls: FundamentalType.Military)) == Context.Guard, "a soldier at a guard node: guard");
        check(C(V(1, row: TaskType.ManTheGate, cls: FundamentalType.LawEnforcement)) == Context.Guard, "police manning a gate: guard");
        check(C(V(1, row: TaskType.StandAtGuardNodeHomebuilding, cls: FundamentalType.Slaver)) == Context.Post, "a boss at a guard node: post");
        check(C(V(1, row: TaskType.AutoLabouringMines, cls: FundamentalType.Slave)) == Context.Labour, "a slave between mining jobs: labour (before slave)");
        check(C(V(1, row: TaskType.StayInHome, cls: FundamentalType.Slave)) == Context.Slave, "a slave standing about: slave");
        check(C(V(1, row: TaskType.RelaxInTownPackage)) == Context.Bar, "standing in a bar: bar");
        check(C(V(1, task: Contexts.Rest, row: TaskType.RelaxInTownPackage, seat: true)) == Context.BarSeated, "seated on a chair in a bar: bar_seated");
        check(C(V(1, task: Contexts.Rest, row: TaskType.RelaxInTownPackage, seat: false)) is null, "sitting on the floor of a bar (not a seat pose): none");
        check(C(V(1, task: Contexts.Rest, row: TaskType.StayInHome, seat: true)) is null, "resting at home: none");
        check(C(V(1, row: TaskType.StayInHome)) == Context.Street && C(V(1)) == Context.Street && C(V(1, row: TaskType.PatrolTown)) == Context.Street,
            "standing at home, with no task, pausing on a town patrol: street");
        check(C(V(1, task: 2, row: TaskType.PatrolTown)) is null, "walking (GoTo): none");

        Console.WriteLine("-- gestures: never");
        var shop = V(1, row: TaskType.StandAtShopkeeperNode, cls: FundamentalType.Trader);
        foreach (var (v, why) in new (CharacterView, string)[]
                 {
                     (shop with { Player = true }, "a player character"),
                     (shop with { AiHolds = false }, "one the AI does not hold (an order, a trade, a carry)"),
                     (shop with { InCombat = true }, "one in a fight"),
                     (shop with { Blocked = true }, "one the game plays its own move on"),
                     (shop with { Imprisoned = true }, "a prisoner"),
                     (shop with { Carrying = true }, "one carrying someone"),
                     (shop with { RaceEligible = false }, "a body not on the human skeletons (an animal, the Hive Queen)"),
                     (shop with { Speed = 0.6f }, "one moving"),
                     (shop with { Row = 1000 }, "one on a mod's task or goal (row 1000 up)"),
                     (shop with { Row = (int)TaskType.PlayerTalkTo }, "one talking to the player"),
                     (shop with { Row = (int)TaskType.JobMedic }, "a medic at work"),
                 })
            check(C(v) is null, $"never {why}");

        Console.WriteLine("-- gestures: hours");
        check(Contexts.InHours(22, [20, 3]) && Contexts.InHours(2, [20, 3]) && !Contexts.InHours(3, [20, 3]) && !Contexts.InHours(12, [20, 3]),
            "20 to 3 wraps over midnight");
        check(Contexts.InHours(5, [4, 6]) && !Contexts.InHours(6, [4, 6]) && Contexts.InHours(7, null), "a plain range, and no hours: always");

        Console.WriteLine("-- gestures: the overhaul's file");
        if (!File.Exists(realFile))
        {
            check(false, $"the overhaul's {GestureFile.FileName} next to the check ({realFile})");
            return;
        }
        var file = GestureFile.Read(File.ReadAllText(realFile));
        check(file.Format == GestureFile.ExpectedFormat && file.Test is null, $"{GestureFile.FileName}: format {file.Format}, no test block");
        check((file.Contexts ?? []).Select(x => x.Key).SequenceEqual(Contexts.Order.Select(Contexts.Key)),
            "its contexts are the code's, in the code's order (gestures.py CONTEXTS)");
        var all = GestureCatalog.Build(file, _ => true);
        check(all.Problems.Count == 0 && all.Contexts.Count == Contexts.Order.Count && all.Clips.Count == file.Clips!.Count && all.Dropped.Count == 0,
            $"every clip loaded: {all.Clips.Count} clips, {all.Contexts.Count} contexts, no problem");
        var none = GestureCatalog.Build(file, _ => false);
        check(none.Empty && none.Dropped.Count == (file.Clips?.Count ?? -1), "nothing loaded (no Kenshi Races): an empty catalog");
        var noDance = GestureCatalog.Build(file, s => s.Anim != "kr_all_night_dance");
        check(noDance.Dropped.SequenceEqual(["AllNightDance"]) && noDance.Contexts[Context.Bar].Clips.All(w => w.Clip.Name != "AllNightDance"),
            "a clip Kenshi Races no longer has is dropped, its context keeps the others");
        check(all.Clips.All(c => c.PlaySeconds >= all.Rules.MinPlaySeconds - 1e-3 && c.PlaySeconds <= all.Rules.CooldownSeconds),
            "every play lasts at least the minimum and less than the cooldown");
        check(all.FrequencyOf("Off") == 0 && all.FrequencyOf("Lively") > all.FrequencyOf("Normal") && all.FrequencyOf("Rare") < all.FrequencyOf("Normal")
              && all.FrequencyOf("nonsense") == all.FrequencyOf("Normal"), "the frequency settings: Off 0, Rare < Normal < Lively, unknown = Normal");
        check(all.Contexts[Context.Shop].Bow?.Name == "GentlemansBow", "the shop's bow is the gentleman's bow");
        check(all.Rules.SeatPoses?.Contains("sitting chair") == true, "the seat pose is the game's \"sitting chair\" (patrons on the floor keep theirs)");

        Scheduler New(float? chance = null)
        {
            var f = chance is { } c ? file with { Contexts = file.Contexts!.Select(x => x with { Chance = c }).ToList() } : file;
            return new Scheduler(GestureCatalog.Build(f, _ => true), Tick);
        }
        var on = new GestureSettings();
        var roll = Roller(42);

        Console.WriteLine("-- gestures: the schedule");
        var s = New(chance: 1);
        long beat = s.BeatTicks;
        var crowd = Enumerable.Range(0, 20).Select(i => V(i, x: i, z: 0)).ToList();
        s.Beat(beat, 12, crowd, on, 1, roll);
        check(s.Plays.Count == 4, $"20 townsfolk within 2 m, every roll a start: at most 20 % play at once ({s.Plays.Count})");
        s.Beat(beat * 2, 12, crowd, on, 1, roll);
        check(s.Plays.Count == 4, "  the next beat while they play: still 4");
        var small = New(chance: 1);
        small.Beat(beat, 12, crowd.Take(3).ToList(), on, 1, roll);
        check(small.Plays.Count == 1, "3 in one place: one at a time");
        var two = New(chance: 1);
        two.Beat(beat, 12, [.. crowd.Take(3), .. crowd.Take(3).Select(v => v with { Slot = v.Slot + 100, X = 1000 })], on, 1, roll);
        check(two.Plays.Count == 2, "two places: each its own cap");
        var mixed = New(chance: 1);
        mixed.Beat(beat, 12, [V(1), V(2, row: TaskType.StandAtShopkeeperNode, cls: FundamentalType.Trader)], on, 1, roll);
        check(mixed.Plays.Count == 2, "two contexts in one place: each its own cap");

        var c1 = New(chance: 1);
        c1.Beat(beat, 12, [V(7)], on, 1, roll);
        var p = c1.Plays[7];
        check(p.Ticks == (long)MathF.Round(c1.Catalog.Clips[p.Clip].PlaySeconds / Tick), $"a play lasts its clip's play length ({c1.Catalog.Clips[p.Clip].Name}, {p.Ticks} ticks)");
        c1.EndPlays(p.End, _ => V(7));
        check(c1.Plays.Count == 0 && c1.Stats.Finished == 1, "  it ends on its last tick");
        long nextBeat = (p.End / beat + 1) * beat;
        c1.Beat(nextBeat, 12, [V(7)], on, 1, roll);
        check(c1.Plays.Count == 0, "  no new gesture while it cools down");
        long after = ((p.End + c1.CooldownTicks) / beat + 1) * beat;
        c1.Beat(after, 12, [V(7)], on, 1, roll);
        check(c1.Plays.Count == 1, "  one again after the cooldown");

        foreach (var (moved, why) in new (CharacterView, string)[]
                 {
                     (V(7, speed: 1), "starts to walk"), (V(7, combat: true), "a fight starts"), (V(7, blocked: true), "the game plays its own move"),
                     (V(7, holds: false), "the AI lets go (an order, a trade)"), (V(7, row: TaskType.PlayerTalkTo), "the player talks to it"),
                     (V(7, task: Contexts.Rest), "it sits down"), (V(7, row: TaskType.StayInHome), "its task row changes"),
                     (V(7, gen: 2), "the slot is another character now"),
                 })
        {
            var e = New(chance: 1);
            e.Beat(beat, 12, [V(7)], on, 1, roll);
            e.EndPlays(beat + 1, _ => moved);
            check(e.Plays.Count == 0 && e.Stats.EndedEarly == 1, $"a gesture ends at once when the character {why}");
        }
        var gone = New(chance: 1);
        gone.Beat(beat, 12, [V(7)], on, 1, roll);
        gone.EndPlays(beat + 1, _ => null);
        check(gone.Plays.Count == 0, "  or dies, or its zone unloads");
        var seated = New(chance: 1);
        var sitter = V(9, task: Contexts.Rest, row: TaskType.RelaxInTownPackage, seat: true);
        seated.Beat(beat, 12, [sitter], on, 1, roll);
        seated.EndPlays(beat + 1, _ => sitter with { OnSeat = false });
        check(seated.Plays.Count == 1, "a seated patron's clip replaces his seat pose: the play goes on");

        Console.WriteLine("-- gestures: rolls");
        var crowd2 = Enumerable.Range(0, 40).Select(i => V(i, x: (i % 8) * 700, z: (i / 8) * 700)).ToList();
        string Run1(ulong seed)
        {
            var r = New();
            var sb = new System.Text.StringBuilder();
            for (int b = 1; b <= 30; b++)
            {
                long t = b * beat;
                r.EndPlays(t, slot => crowd2[slot]);
                r.Beat(t, 12, crowd2, on, 1, Roller(seed));
                foreach (var (slot, pl) in r.Plays.OrderBy(k => k.Key)) sb.Append($"{t}:{slot}:{pl.Clip}:{pl.Start};");
            }
            return sb.ToString();
        }
        string a = Run1(7), b2 = Run1(7), c = Run1(8);
        check(a == b2 && a.Length > 0, "the same world and seed: the same gestures, tick for tick");
        check(a != c, "another seed: other gestures");
        var normal = New();
        var lively = New();
        var rare = New();
        long nNormal = 0, nLively = 0, nRare = 0;
        for (int b = 1; b <= 60; b++)
        {
            long t = b * beat;
            normal.EndPlays(t, slot => crowd2[slot]); lively.EndPlays(t, slot => crowd2[slot]); rare.EndPlays(t, slot => crowd2[slot]);
            normal.Beat(t, 12, crowd2, on, 1, roll);
            lively.Beat(t, 12, crowd2, new GestureSettings { Frequency = "Lively" }, 1, roll);
            rare.Beat(t, 12, crowd2, new GestureSettings { Frequency = "Rare" }, 1, roll);
        }
        nNormal = normal.Stats.Started; nLively = lively.Stats.Started; nRare = rare.Stats.Started;
        check(nRare < nNormal && nNormal < nLively, $"20 min of 40 townsfolk: Rare {nRare} < Normal {nNormal} < Lively {nLively} gestures");
        var off = New(chance: 1);
        off.Beat(beat, 12, crowd, new GestureSettings { Frequency = "Off" }, 1, roll);
        check(off.Plays.Count == 0, "Off: no gesture");

        Console.WriteLine("-- gestures: settings and hours");
        var barCrowd = Enumerable.Range(0, 200).Select(i => V(i, row: TaskType.RelaxInTownPackage, x: i * 700)).ToList();
        int Dances(int hour, GestureSettings st)
        {
            var d = New(chance: 1);
            d.Beat(beat, hour, barCrowd, st, 1, roll);
            return d.Plays.Values.Count(pl => d.Catalog.Clips[pl.Clip].Name == "AllNightDance");
        }
        check(Dances(22, on) > 0 && Dances(12, on) == 0, $"bar dancing only at night ({Dances(22, on)} of 200 at 22:00, none at noon)");
        check(Dances(22, new GestureSettings { Dancing = false }) == 0, "  and never with the setting off");
        var sit = New(chance: 1);
        sit.Beat(beat, 12, [sitter], new GestureSettings { Seated = false }, 1, roll);
        check(sit.Plays.Count == 0, "seated patrons off: the seated keep their pose");

        Console.WriteLine("-- gestures: bows");
        var keeper = V(3, row: TaskType.StandAtShopkeeperNode, cls: FundamentalType.Trader, x: 1000, z: 1000);
        var bs = New(chance: 0);
        bs.Beat(beat, 12, [keeper], on, 1, roll);
        check(bs.ShopSlots.SequenceEqual([3]), "a beat finds the shopkeepers");
        bs.Bows(beat + 30, [keeper], [(1100, 1000)], on);
        check(bs.Plays.Count == 0, "a player 10 m (100 units) away: no bow");
        bs.Bows(beat + 60, [keeper], [(1040, 1000)], on);
        check(bs.Plays.TryGetValue(3, out var bow) && bow.Bow && bs.Catalog.Clips[bow.Clip].Name == "GentlemansBow", "a player 4 m (40 units) away: he bows");
        bs.EndPlays(bow.End, _ => keeper);
        bs.Bows(bow.End + 30, [keeper], [(1040, 1000)], on);
        check(bs.Plays.Count == 0, "  once: not again while the player stays");
        bs.Bows(bow.Start + bs.BowCooldownTicks + 30, [keeper], [(1040, 1000)], on);
        check(bs.Plays.Count == 1, "  again after the bow's cooldown");
        var nb = New(chance: 0);
        nb.Beat(beat, 12, [keeper], on, 1, roll);
        nb.Bows(beat + 30, [keeper], [(1040, 1000)], new GestureSettings { Bow = false });
        check(nb.Plays.Count == 0, "with the setting off: no bow");
        var pb = New(chance: 0);
        pb.Beat(beat, 12, [keeper], on, 1, roll);
        pb.Bows(beat + 30, [keeper with { Player = true }], [(1040, 1000)], on);
        check(pb.Plays.Count == 0, "a player's own shopkeeper never");

        R6Checks.Run(check, file);     // plan kuo-races-R6-plan.md: drill, events, orders, flavour
    }
}
