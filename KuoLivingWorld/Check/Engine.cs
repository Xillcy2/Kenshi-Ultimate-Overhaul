using System.Text.Json;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// The code layer over the real data with MeitouClient's own loader and world-state code (toolchain/meitou-check/code-layer.sh writes the
/// order): (1) the facts name only records the game has; (2) in every scenario of the succession core's expectations the code layer's reading
/// of every placed town is the designed town, from the placed record and from every outcome in place; (3) recovery clocks: a ruin waits, its
/// marker dies after the days, the table answers resettled, and without the code layer (marker alive) the ruin stays; (4) the chronicle over
/// real data: news of a death and a fall, a save and load that hashes the same, two runs alike.
/// </summary>
static class Engine
{
    static int fails, passes;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("engine <order.json>"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var entries = order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)).ToList();
        var kuo = order.GetProperty("kuo");
        entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(entries);
        var db = GameDatabase.Load(lo);
        var levels = WorldLevelData.Load(Path.Combine(install.DataDirectory, WorldLevelData.RelativeDirectory), lo.Entries);
        var data = PopulationData.Create(db, levels.Towns().ToList());
        Console.WriteLine($"info  data {db.Records.Count:N0} records, {data.Sites.Count} placed towns, loaded in {clock.ElapsedMilliseconds} ms");

        var file = FactsFile.Parse(File.ReadAllText(order.GetProperty("facts").GetString()!));
        Line(file.Build == order.GetProperty("build").GetString(), $"the facts file belongs to this build ({file.Build[..12]})");
        var facts = Facts.From(file, id => db.Find(id) is not null);
        Line(facts.Problems.Count == 0, $"every record the facts name is in the game's data ({string.Join("; ", facts.Problems)})");
        var placedIds = data.Sites.Select(s => s.Record.Id).ToHashSet(StringComparer.Ordinal);
        int placedTables = file.Towns.Count(t => placedIds.Contains(t.Town));
        Info($"{placedTables} of {file.Towns.Count} tables are on a placed town ({file.Towns.Count - placedTables} reached only through other records)");

        if (order.TryGetProperty("serviceCheck", out var service))
        {
            var o = new Options();
            var world = NewWorld();
            var game = new WorldGame(data);
            game.Use(world);
            var journal = new Chronicle(facts, [.. data.Sites.Select(site => site.Record.Id)], () => o);
            journal.Step(game);
            var career = new Career(facts, journal, () => o);
            career.Serve(game, service.GetString()!);
            Line(career.Served == service.GetString(), $"Joined {career.Served} on a fresh world");
            Line(journal.Published.Sites.Count > 0, $"Chronicle lists {journal.Published.Sites.Count} sites");
            ChronicleOnRealData(db, data, facts);
            return fails == 0 ? 0 : 1;
        }
        Scenarios(order, db, data, facts);
        Recovery(db, data, facts);
        Conquests(db, data, facts);
        Reinforced(db, data, facts);
        Balance(data, facts);
        ChronicleOnRealData(db, data, facts);
        Fight(db, data, facts);

        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  engine: {passes} checks passed, {fails} failed, in {clock.Elapsed.TotalSeconds:F0} s");
        return fails == 0 ? 0 : 1;
    }

    static void Info(string s) => Console.WriteLine($"info  {s}");

    static World NewWorld() => new(new WorldSettings { Seed = 1 }, new OpenGroundWalkability((_, _) => 0));

    static void Apply(World w, string id, int state)
    {
        switch (state)
        {
            case 0: w.Uniques.Died(id, false); break;
            case 2: w.Uniques.Captured(id, false); break;
            default: w.Uniques.Freed(id); break;
        }
    }

    static string Reading(WorldGame g, int site) => g.SiteNext(site) ?? g.SiteCurrent(site);

    static void Scenarios(JsonElement order, GameDatabase db, PopulationData data, Facts facts)
    {
        int scen = 0, skipped = 0, towns = 0, wrong = 0, inPlace = 0, wrongInPlace = 0;
        var firstWrong = new List<string>();
        var siteOf = data.Sites.GroupBy(s => s.Record.Id).ToDictionary(g => g.Key, g => g.First().Index, StringComparer.Ordinal);
        var tableOfRecord = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (town, map) in facts.Holdings) foreach (var r in map.Keys) tableOfRecord.TryAdd(r, town);
        foreach (var s in order.GetProperty("scenarios").EnumerateArray())
        {
            if (s.GetProperty("relations").EnumerateObject().Any()) { skipped++; continue; }
            scen++;
            var w = NewWorld();
            foreach (var u in s.GetProperty("uniques").EnumerateObject()) Apply(w, u.Name, u.Value.GetInt32());
            data.ClearReplacements();
            var g = new WorldGame(data);
            g.Use(w);
            var want = s.GetProperty("towns").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal);
            foreach (var p in order.GetProperty("placed").EnumerateArray())
            {
                string town = p.GetString()!;
                if (!siteOf.TryGetValue(town, out int site) || !facts.Holdings.ContainsKey(town)) continue;
                towns++;
                string expect = want.GetValueOrDefault(town, town), got = Reading(g, site);
                if (got != expect && !(want.ContainsKey(town) is false && facts.Holdings[town].TryGetValue(got, out var h) && h.Condition == "restored"))
                {
                    wrong++;
                    if (firstWrong.Count < 5) firstWrong.Add($"{s.GetProperty("name").GetString()}: {data.Sites[site].Record.Name} gives {got}, designed {expect}");
                }
            }
            foreach (var pair in s.GetProperty("in_place").EnumerateArray())
            {
                string rec = pair[0].GetString()!, expect = pair[1].GetString()!;
                if (!tableOfRecord.TryGetValue(rec, out var town) || !siteOf.TryGetValue(town, out int site) || db.Find(rec) is not { } r) continue;
                data.SetReplacement(site, TownData.From(r));
                inPlace++;
                string got = Reading(g, site);
                if (got != expect)
                {
                    wrongInPlace++;
                    if (firstWrong.Count < 10) firstWrong.Add($"{s.GetProperty("name").GetString()}: with {r.Name} in place it gives {got}, designed {expect}");
                }
                data.SetReplacement(site, null);
            }
        }
        data.ClearReplacements();
        foreach (var f in firstWrong) Info(f);
        Line(wrong == 0, $"{scen} scenarios ({skipped} with player relations left out): the code layer reads every placed town as designed ({towns - wrong} of {towns})");
        Line(wrongInPlace == 0, $"from every outcome in place the code layer reads the designed town ({inPlace - wrongInPlace} of {inPlace})");
    }

    static void Recovery(GameDatabase db, PopulationData data, Facts facts)
    {
        if (facts.Clocks.Count == 0) { Info("no recovery clocks in the facts: the recovery checks are skipped"); return; }
        int ok = 0, tried = 0, resettled = 0, noOne = 0;
        var problems = new List<string>();
        foreach (var (town, clock) in facts.Clocks)
        {
            int site = data.Sites.FirstOrDefault(s => s.Record.Id == town)?.Index ?? -1;
            if (site < 0) continue;
            // Every leader the ruin's gate reads dead, the town's own last, until the table answers the ruin.
            var ruin = db.Find(clock.Ruined[0]);
            var reads = ruin is null ? [] : TownData.From(ruin).WorldState.Select(ws => db.Find(ws.Id)).Where(r => r is not null)
                .SelectMany(r => r!.GetReferences("NPC is").Concat(r.GetReferences("NPC is NOT"))).Select(x => x.TargetStringId).Distinct()
                .Where(id => id != clock.Marker).OrderBy(id => clock.Own.Contains(id)).ThenBy(id => id, StringComparer.Ordinal).ToList();
            var w = NewWorld();
            data.ClearReplacements();
            var g = new WorldGame(data);
            g.Use(w);
            var killed = new List<string>();
            foreach (var l in reads) { if (clock.Ruined.Contains(Reading(g, site))) break; w.Uniques.Died(l, false); killed.Add(l); }
            if (!clock.Ruined.Contains(Reading(g, site))) continue;
            tried++;
            string ruined = Reading(g, site);
            bool someone = clock.Own.Any(l => w.Uniques.StateOf(l) == UniqueState.Alive);
            var chronicle = new Chronicle(facts, [.. data.Sites.Select(s => s.Record.Id)], () => new Options());
            w.GameHours = 30;
            chronicle.Step(g);
            // Before the days: the ruin stays (the data layer alone never gets further).
            for (int h = 0; h < 24 * (clock.Days - 2); h++) { w.GameHours += 1; chronicle.Step(g); }
            bool waited = Reading(g, site) == ruined && w.Uniques.StateOf(clock.Marker) != UniqueState.Dead;
            for (int h = 0; h < 24 * 6; h++) { w.GameHours += 1; chronicle.Step(g); }
            bool dead = w.Uniques.StateOf(clock.Marker) == UniqueState.Dead;
            string after = Reading(g, site);
            bool good = someone ? waited && dead && clock.Resettled.Contains(after) : !dead && after == ruined;
            if (good && someone && killed.Count == 1)
                Info($"live candidate: kill {db.Find(killed[0])?.Name} ({killed[0]}): {clock.Name} falls to ruin, then is resettled");
            if (good) { ok++; if (someone) resettled++; else noOne++; }
            else if (problems.Count < 5) problems.Add($"{clock.Name}: ruin {ruined}, own alive {someone}, waited {waited}, marker dead {dead}, then {after}");
            data.ClearReplacements();
        }
        foreach (var p in problems) Info(p);
        Line(tried > 0 && ok == tried, $"recovery: of {tried} ruins reached ({facts.Clocks.Count} clocks), {resettled} stay ruins for their days and are then " +
             $"resettled, {noOne} with none of their own people left stay ruins; {tried - ok} wrong");
    }

    /// <summary>(Phase 10) Every conquest row, read by MeitouClient's own world-state code over our tables: with its marker dead it wins from the placed
    /// record and from every other row in place, in the start world and with each of the town's leaders dead; with every marker alive no conquest row
    /// holds and the town reads as without the war layer; a town with two markers dead (never made by the code layer) still reads one row.</summary>
    static void Conquests(GameDatabase db, PopulationData data, Facts facts)
    {
        if (facts.File.Conquests.Count == 0) { Info("no conquests in the facts: the conquest checks are skipped"); return; }
        int checks = 0, wrong = 0, inPlace = 0, wrongInPlace = 0, alive = 0, wrongAlive = 0;
        var problems = new List<string>();
        foreach (var (town, list) in facts.ConquestsOfTown.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            int site = data.Sites.FirstOrDefault(x => x.Record.Id == town)?.Index ?? -1;
            if (site < 0 || !facts.Holdings.TryGetValue(town, out var rows)) continue;
            // the worlds: the start, and each registry leader whose death alone changes the town dead
            var w0 = NewWorld();
            data.ClearReplacements();
            var g0 = new WorldGame(data);
            g0.Use(w0);
            string start = Reading(g0, site);
            var worlds = new List<string?> { null };
            foreach (var l in facts.LeaderIds)
            {
                var wl = NewWorld();
                var gl = new WorldGame(data);
                gl.Use(wl);
                wl.Uniques.Died(l, false);
                if (Reading(gl, site) != start) worlds.Add(l);
                if (worlds.Count > 4) break;
            }
            foreach (var killed in worlds)
            {
                foreach (var c in list)
                {
                    data.ClearReplacements();
                    var w = NewWorld();
                    var g = new WorldGame(data);
                    g.Use(w);
                    if (killed is not null) w.Uniques.Died(killed, false);
                    string before = Reading(g, site);
                    alive++;
                    if (list.Any(x => x.Record == before)) { wrongAlive++; if (problems.Count < 6) problems.Add($"{c.Name}: a conquest row holds with every marker alive"); }
                    w.Uniques.Died(c.Marker, false);
                    checks++;
                    string after = Reading(g, site);
                    if (after != c.Record) { wrong++; if (problems.Count < 6) problems.Add($"{c.Name} by {c.Nation}: reads {after}, not {c.Record}"); }
                    // from every row of the table in place
                    foreach (var rec in rows.Keys.Where(r => r != c.Record && r != town))
                    {
                        if (db.Find(rec) is not { } r) continue;
                        data.SetReplacement(site, TownData.From(r));
                        inPlace++;
                        if (Reading(g, site) != c.Record) { wrongInPlace++; if (problems.Count < 6) problems.Add($"{c.Name} by {c.Nation}: from {rec} reads {Reading(g, site)}"); }
                        data.SetReplacement(site, null);
                    }
                    // given its life back: the town reads as before
                    w.Uniques.Freed(c.Marker);
                    if (Reading(g, site) != before) { wrong++; if (problems.Count < 6) problems.Add($"{c.Name}: marker alive again reads {Reading(g, site)}, not {before}"); }
                }
            }
            if (list.Count > 1)
            {
                data.ClearReplacements();
                var w2 = NewWorld();
                var g2 = new WorldGame(data);
                g2.Use(w2);
                foreach (var c in list) w2.Uniques.Died(c.Marker, false);
                checks++;
                if (Reading(g2, site) != list[0].Record) { wrong++; if (problems.Count < 6) problems.Add($"{list[0].Name}: every marker dead reads {Reading(g2, site)}"); }
            }
        }
        data.ClearReplacements();
        foreach (var p in problems) Info(p);
        Line(wrong == 0 && checks > 0, $"conquests: {checks - wrong} of {checks} marker deaths read the conquest row and its way back ({facts.File.Conquests.Count} markers, " +
             $"{facts.ConquestsOfTown.Count} towns, start and leader-death worlds)");
        Line(wrongInPlace == 0 && inPlace > 0, $"conquests: from every other row in place the conquest row wins ({inPlace - wrongInPlace} of {inPlace})");
        Line(wrongAlive == 0, $"conquests: with every marker alive no conquest row holds ({alive - wrongAlive} of {alive})");
    }

    /// <summary>(1.2.0) Every reinforced row, read by MeitouClient's own world-state code over our tables: with its marker dead it wins from the placed
    /// record and from every other row in place in the start world; where a leader's fate changes the town it changes nothing; a conquest row wins over
    /// it; with its marker alive again the town reads as before.</summary>
    static void Reinforced(GameDatabase db, PopulationData data, Facts facts)
    {
        if (facts.File.Reinforced.Count == 0) { Info("no reinforced towns in the facts: the reinforced checks are skipped"); return; }
        int checks = 0, wrong = 0, inPlace = 0, wrongInPlace = 0;
        var problems = new List<string>();
        foreach (var r in facts.File.Reinforced)
        {
            int site = data.Sites.FirstOrDefault(x => x.Record.Id == r.Town)?.Index ?? -1;
            if (site < 0 || !facts.Holdings.TryGetValue(r.Town, out var rows)) { wrong++; problems.Add($"{r.Name}: not a placed town with a table"); continue; }
            data.ClearReplacements();
            var w = NewWorld();
            var g = new WorldGame(data);
            g.Use(w);
            string before = Reading(g, site);
            checks++;
            if (before == r.Record) { wrong++; problems.Add($"{r.Name}: reinforced with its marker alive"); }
            w.Uniques.Died(r.Marker, false);
            checks++;
            if (Reading(g, site) != r.Record) { wrong++; problems.Add($"{r.Name}: marker dead reads {Reading(g, site)}, not {r.Record}"); }
            foreach (var rec in rows.Keys.Where(x => x != r.Record && x != r.Town))
            {
                if (db.Find(rec) is not { } tr) continue;
                data.SetReplacement(site, TownData.From(tr));
                inPlace++;
                if (Reading(g, site) != r.Record) { wrongInPlace++; if (problems.Count < 8) problems.Add($"{r.Name}: from {rec} reads {Reading(g, site)}"); }
                data.SetReplacement(site, null);
            }
            // a conquest row of the town wins over it
            foreach (var c in facts.ConquestsOfTown.GetValueOrDefault(r.Town, []))
            {
                w.Uniques.Died(c.Marker, false);
                checks++;
                if (Reading(g, site) != c.Record) { wrong++; if (problems.Count < 8) problems.Add($"{r.Name}: with {c.Nation}'s conquest marker dead reads {Reading(g, site)}"); }
                w.Uniques.Freed(c.Marker);
            }
            // a leader whose death alone changes the town: the marker changes nothing there
            foreach (var l in facts.LeaderIds)
            {
                var wl = NewWorld();
                var gl = new WorldGame(data);
                gl.Use(wl);
                string start = Reading(gl, site);
                wl.Uniques.Died(l, false);
                string fallen = Reading(gl, site);
                if (fallen == start) continue;
                wl.Uniques.Died(r.Marker, false);
                checks++;
                if (Reading(gl, site) != fallen) { wrong++; if (problems.Count < 8) problems.Add($"{r.Name}: with {facts.Leaders[l].Name} dead the marker moves it to {Reading(gl, site)}"); }
                break;
            }
            w.Uniques.Freed(r.Marker);
            checks++;
            if (Reading(g, site) == r.Record) { wrong++; problems.Add($"{r.Name}: marker alive again still reads reinforced"); }
        }
        data.ClearReplacements();
        foreach (var p in problems) Info(p);
        Line(wrong == 0 && checks > 0, $"reinforced towns: {checks - wrong} of {checks} readings as designed ({facts.File.Reinforced.Count} main towns: " +
             $"{string.Join(", ", facts.File.Reinforced.Select(r => r.Name))})");
        Line(wrongInPlace == 0 && inPlace > 0, $"reinforced towns: from every other row in place the reinforced row wins when its marker is dead ({inPlace - wrongInPlace} of {inPlace})");
    }

    /// <summary>(1.2.0) The balance cap of alliances at a new game: with every alliance the design allows formed, no member of a coalition reaches the
    /// offensive against its common enemy (each ally counts ally_share of the other's strength). Prints every nation's strength and posture.</summary>
    static void Balance(PopulationData data, Facts facts)
    {
        data.ClearReplacements();
        var w = NewWorld();
        var g = new WorldGame(data);
        g.Use(w);
        var o = new Options();
        var c = new Chronicle(facts, [.. data.Sites.Select(s => s.Record.Id)], () => o);
        var (war, _) = PoliticsSystem.Wire(facts, c, () => o);
        w.GameHours = 8;
        c.Step(g);
        var strength = facts.File.Nations.ToDictionary(n => n.Key, n => war.Strength(g, n.Key, o), StringComparer.Ordinal);
        foreach (var wf in facts.File.Wars)
            foreach (var (n, e) in new[] { (wf.A, wf.B), (wf.B, wf.A) })
                Info($"new game: {facts.NationsByKey[n].Name} {strength[n]:0} against {facts.NationsByKey[e].Name} {strength[e]:0}: ratio {strength[n] / Math.Max(1, strength[e]):0.00}, " +
                     $"{war.PostureOf(g, n, e, o)}, army {war.Army(g, n, o)}");
        bool AtWar(string a, string b) => facts.File.Wars.Any(x => (x.A == a && x.B == b) || (x.A == b && x.B == a));
        double share = facts.File.Influence.AllyShare, cut = facts.File.Skirmish.OffensiveRatio;
        int members = 0, over = 0;
        foreach (var n in facts.File.Nations.Select(n => n.Key))
        {
            var allies = facts.File.AllianceOptions.Where(a => a.A == n || a.B == n).Select(a => a.A == n ? a.B : a.A).ToList();
            foreach (var e in facts.File.Nations.Select(x => x.Key).Where(e => AtWar(n, e)))
            {
                var with = allies.Where(a => AtWar(a, e)).ToList();
                if (with.Count == 0) continue;
                members++;
                double eff = strength[n] + share * with.Sum(a => strength[a]), ratio = eff / Math.Max(1, strength[e]);
                if (ratio >= cut) over++;
                Info($"every alliance formed: {facts.NationsByKey[n].Name} with {string.Join(" and ", with.Select(a => facts.NationsByKey[a].Name))} against " +
                     $"{facts.NationsByKey[e].Name}: {strength[n]:0} + {share:0.##} x {with.Sum(a => strength[a]):0} = {eff:0}, ratio {ratio:0.000} ({(ratio >= cut ? "OFFENSIVE" : ratio >= facts.File.Skirmish.RaidingRatio ? "raiding" : "guerrilla")})");
            }
        }
        Line(members > 0 && over == 0, $"alliances at a new game: no member of a coalition reaches the offensive against its common enemy ({members} sides, ally share {share:0.##})");
    }

    static void ChronicleOnRealData(GameDatabase db, PopulationData data, Facts facts)
    {
        // The first leader whose death alone changes a placed town.
        data.ClearReplacements();
        string? leader = null;
        int site = -1;
        foreach (var l in facts.LeaderIds)
        {
            var w0 = NewWorld();
            var g0 = new WorldGame(data);
            g0.Use(w0);
            var before = data.Sites.Where(s => facts.Holdings.ContainsKey(s.Record.Id)).ToDictionary(s => s.Index, s => Reading(g0, s.Index));
            w0.Uniques.Died(l, false);
            var changed = before.Where(kv => Reading(g0, kv.Key) != kv.Value).Select(kv => kv.Key).ToList();
            if (changed.Count > 0) { leader = l; site = changed[0]; break; }
        }
        Line(leader is not null, $"a leader whose death changes a town: {(leader is null ? "none" : $"{facts.Leaders[leader].Name} -> {data.Sites[site].Record.Name}")}");
        if (leader is null) return;

        (Chronicle C, World W, WorldGame G) Play(Options o)
        {
            var w = NewWorld();
            var g = new WorldGame(data);
            g.Use(w);
            var c = new Chronicle(facts, [.. data.Sites.Select(s => s.Record.Id)], () => o);
            w.GameHours = 8;
            c.Step(g);
            for (int h = 0; h < 30; h++) { w.GameHours += 1; c.Step(g); }
            w.Uniques.Died(leader, true);
            for (int h = 0; h < 30; h++) { w.GameHours += 1; c.Step(g); }
            return (c, w, g);
        }
        var o = new Options();
        var (c1, w1, g1) = Play(o);
        Line(c1.News.Any(n => n.Kind == NewsKind.Death), $"the death is in the chronicle: {c1.News.FirstOrDefault(n => n.Kind == NewsKind.Death)?.Text}");
        Line(c1.News.Any(n => n.Kind == NewsKind.Town && n.Site == site), $"the town's fall is in the chronicle: {c1.News.FirstOrDefault(n => n.Kind == NewsKind.Town)?.Text}");
        var view = c1.Published.Sites.First(s => s.Site == site);
        Line(view.Condition != view.SeenCondition || view.Faction != view.SeenFaction, "the map view knows the player has not seen the town since");
        var (c2, _, _) = Play(o);
        Line(Hash(c1) == Hash(c2), "two runs of the same days hash alike");
        var ms = new MemoryStream();
        c1.Write(ms);
        ms.Position = 0;
        var c3 = new Chronicle(facts, [.. data.Sites.Select(s => s.Record.Id)], () => o);
        Line(c3.Read(ms) is null && Hash(c3) == Hash(c1), $"the chronicle saves and loads to the same hash ({ms.Length:N0} bytes for {c1.News.Count} news)");
        data.ClearReplacements();
    }

    static ulong Hash(Chronicle c)
    {
        var h = new StateHasher();
        c.Hash(ref h);
        return h.Value;
    }

    // ---------------------------------------------------------------- (1.3.0) the player's fight, on the engine's own code

    /// <summary>A world with the population system over the real data (nothing loaded: no zone is active), its sandbox spawns as the characters.</summary>
    static (World World, PopulationSystem Pop) FightWorld(PopulationData data)
    {
        var pop = new PopulationSystem(data);
        var w = new World(new WorldSettings { Seed = 1, PublishSnapshots = false }, new OpenGroundWalkability((_, _) => 0), [pop]);
        return (w, pop);
    }

    static void Fight(GameDatabase db, PopulationData data, Facts facts)
    {
        var nation = facts.File.Nations.FirstOrDefault(n => n.Factions.Any(x => data.Relations.IndexOf(x) >= 0));
        if (nation is null) { Line(false, "a nation of the facts whose faction the game knows"); return; }
        string fid = nation.Factions.First(x => data.Relations.IndexOf(x) >= 0);
        int f = data.Relations.IndexOf(fid);
        var rec = db.Records.Values.Where(r => r.Type == Meitou.Data.Fcs.FcsRecordType.Character && !string.IsNullOrEmpty(r.Name))
            .OrderBy(r => r.StringId, StringComparer.Ordinal).FirstOrDefault();
        if (rec is null) { Line(false, "a CHARACTER record to spawn"); return; }
        Blows(data, facts, nation, fid, f, rec.StringId);
        Offscreen(data, f, rec.StringId);
    }

    /// <summary>Part B: the postfix on the real <c>FactionDeeds.Blow</c> sees the player's knock-outs and kills, and nothing else.</summary>
    static void Blows(PopulationData data, Facts facts, NationFact nation, string fid, int f, string rec)
    {
        Line(BlowHook.Blow is not null, "the engine's FactionDeeds.Blow(World, int, int, bool, bool, bool, bool) is found by name");
        if (BlowHook.Blow is null) return;
        var harmony = new HarmonyLib.Harmony("kuo.check.blows");
        string installed;
        try { installed = BlowHook.Install(harmony); }
        catch (Exception e) { installed = $"{e.GetType().Name}: {e.Message}"; }
        Line(installed == "on", $"the blow postfix installs on it ({installed})");
        if (installed != "on") return;
        var (w, pop) = FightWorld(data);
        try
        {
            var me = pop.SpawnSandbox(w, rec, new System.Numerics.Vector2(0, 0), player: true);
            var me2 = pop.SpawnSandbox(w, rec, new System.Numerics.Vector2(20, 0), player: true);
            var foe = pop.SpawnSandbox(w, rec, new System.Numerics.Vector2(40, 0), player: false, faction: f);
            var foe2 = pop.SpawnSandbox(w, rec, new System.Numerics.Vector2(60, 0), player: false, faction: f);
            var t = w.Characters;
            var fc = t.Cold(foe.Slot)!;
            Info($"blows: player characters {me.Slot}, {me2.Slot} (player {t.Cold(me.Slot)!.IsPlayer}); soldiers of {nation.Name} {foe.Slot}, {foe2.Slot} (faction {fc.Faction} = {fid})");
            var deeds = new FactionDeeds(data.Relations, data);
            BlowHook.On = true;
            deeds.Blow(w, me.Slot, foe.Slot, true, false);
            deeds.Blow(w, me.Slot, foe.Slot, true, true, bolt: true);
            var got = BlowHook.Take(w);
            Line(got.Count == 2 && got.All(b => b.Faction == f && b.Key == WorldGame.KeyOf(fc) && b.March == -1) && !got[0].Dead && got[1].Dead,
                $"a player character's knock-out and killing bolt on a soldier are seen, keyed by the soldier ({got.Count} seen)");
            deeds.Blow(w, me.Slot, foe.Slot, false, false);
            deeds.Blow(w, foe2.Slot, foe.Slot, true, true);
            deeds.Blow(w, me.Slot, me2.Slot, true, false);
            Line(BlowHook.Take(w).Count == 0, "a blow that downs no one, a soldier's blow and a blow on a player character are not");
            var held = fc.InSomething;
            fc.InSomething = Meitou.Simulation.Locks.HeldState.Imprisoned;
            deeds.Blow(w, me.Slot, foe.Slot, true, false);
            fc.InSomething = held;
            byte slave = fc.SlaveState;
            fc.SlaveState = 1;
            deeds.Blow(w, me.Slot, foe.Slot, true, false);
            fc.SlaveState = slave;
            Line(BlowHook.Take(w).Count == 0, "a prisoner and a slave are not");
            w.Uniques.Bind(rec, foe2);
            deeds.Blow(w, me.Slot, foe2.Slot, true, true);
            Line(BlowHook.Take(w).Count == 0, "a unique is not (its death is the succession's and the leader merit's)");
            BlowHook.On = false;
            deeds.Blow(w, me.Slot, foe.Slot, true, true);
            Line(BlowHook.Take(w).Count == 0, "with the setting off nothing is seen");
            BlowHook.On = true;
            // the march a soldier walks in: his squad's platoon's campaign
            var inst = new CampaignInstance { Faction = f, Id = 7, CampaignId = "kuo check" };
            var p = new Platoon { Id = w.Platoons.NextId(), Origin = -1, TemplateId = "kuo check", Faction = f, Key = 7, Size = 1, Campaign = inst };
            w.Platoons.Add(p);
            var squad = new Squad { Id = w.Squads.NextId(), TemplateId = "kuo check", Faction = f, PlatoonId = p.Id };
            w.Squads.Add(squad);
            int was = fc.SquadId;
            fc.SquadId = squad.Id;
            deeds.Blow(w, me.Slot, foe.Slot, true, true);
            fc.SquadId = was;
            var game = new WorldGame(data);
            game.Use(w);
            var pb = game.TakePlayerBlows();
            Line(pb.Count == 1 && pb[0].Faction == fid && facts.NationOf(pb[0].Faction)?.Key == nation.Key && pb[0].MarchFaction == fid && pb[0].March == 7 && pb[0].Dead,
                $"the war layer gets the soldier's faction ({(pb.Count > 0 ? pb[0].Faction : "none")}) and the march he walks in ({(pb.Count > 0 ? pb[0].March : -1)})");
        }
        finally
        {
            BlowHook.On = false;
            harmony.UnpatchAll("kuo.check.blows");
            w.Dispose();
        }
    }

    /// <summary>(Meitou 0.27.0) A sandbox spawn has no body: PopulationSystem.SpawnSandbox no longer attaches one (only a town member's spawn and a
    /// loaded save do, CharacterAssembly.Attach), so its MedicalState is null and nothing in it can die. Part C needs soldiers who can, so each one
    /// without a body gets the one Meitou's own BodyFactory (PopulationData.Bodies) makes for the record and its race (the record's first race, or
    /// the Greenlander as the game's default). A Meitou that gives sandbox spawns a body keeps its own.</summary>
    static void GiveBody(World w, PopulationData data, CharacterId id, string rec)
    {
        var c = w.Characters.Cold(id.Slot);
        if (c is null || c.Medical is not null) return;
        var db = data.Bodies.Db;
        if (db.Find(rec) is not { } record) return;
        var race = record.GetReferences("race").Select(x => db.Find(x.TargetStringId)).FirstOrDefault(x => x is not null) ?? db.Find("17-gamedata.quack");
        if (race is null) return;
        c.Medical = data.Bodies.Create(race, record, 1, (ulong)id.Slot, 30f).Item3;
    }

    /// <summary>Part C: the engine's own unload of a squad (the private <c>PopulationSystem.StepLoaded</c>, its unload branch) leaves
    /// <see cref="Platoon.Size"/> as it was; the war layer counts the living.</summary>
    static void Offscreen(PopulationData data, int f, string rec)
    {
        var step = HarmonyLib.AccessTools.Method(typeof(PopulationSystem), "StepLoaded");
        Line(step is not null, "the engine's StepLoaded (a loaded squad's tick and unload) is found by name");
        if (step is null) return;
        var (w, pop) = FightWorld(data);
        try
        {
            // A squad of n soldiers in the world, in a campaign, the first `dead` of them dead; its tick runs with no zone active and its grace over.
            Platoon Unloaded(int n, int dead)
            {
                var ids = Enumerable.Range(0, n).Select(i => pop.SpawnSandbox(w, rec, new System.Numerics.Vector2(100 + i * 10, 300), player: false, faction: f)).ToList();
                var inst = new CampaignInstance { Faction = f, Id = 100 + n, CampaignId = "kuo check" };
                var p = new Platoon { Id = w.Platoons.NextId(), Origin = -1, TemplateId = "kuo check", Faction = f, Key = (ulong)(100 + n), Size = n, Campaign = inst,
                    State = PlatoonState.Loaded, Stored = new StoredSquad { Name = "kuo check" }, UnloadAtTick = 0 };
                w.Platoons.Add(p);
                var squad = new Squad { Id = w.Squads.NextId(), TemplateId = "kuo check", Faction = f, PlatoonId = p.Id, Leader = ids[0] };
                foreach (var id in ids)
                {
                    var c = w.Characters.Cold(id.Slot)!;
                    if (c.SquadId >= 0) w.Squads.Remove(c.SquadId);
                    c.SquadId = squad.Id;
                    squad.Members.Add(id);
                }
                w.Squads.Add(squad);
                p.SquadId = squad.Id;
                foreach (var id in ids) GiveBody(w, data, id, rec);
                int bodiless = ids.Count(id => w.Characters.Cold(id.Slot)!.Medical is null);
                Line(bodiless == 0, $"each of the {n} soldiers has a body to die in ({bodiless} without)");
                if (bodiless > 0) return p;
                foreach (var id in ids.Take(dead)) w.Characters.Cold(id.Slot)!.Medical.Kill();
                step.Invoke(pop, [w, p, 0.1f]);
                return p;
            }
            var some = Unloaded(4, 2);
            Line(some.State == PlatoonState.Unloaded && some.Size == 4 && !some.Dead,
                $"the engine unloads a squad of 4 with 2 dead and keeps its size at 4 (state {some.State}, size {some.Size}): 1.2.0 counted 4");
            Line(WorldGame.OffscreenMen(some) == 2, $"the war layer counts its 2 living ({WorldGame.OffscreenMen(some)})");
            var all = Unloaded(3, 3);
            Line(all.Dead && all.Size == 3, $"a squad of 3 all dead: the engine marks it dead and keeps its size (dead {all.Dead}, size {all.Size}, state {all.State})");
            Line(WorldGame.OffscreenMen(all) == 0, $"the war layer counts none of it ({WorldGame.OffscreenMen(all)})");
            var fresh = new Platoon { Id = w.Platoons.NextId(), Origin = -1, TemplateId = "kuo check", Faction = f, Key = 999, Size = 5 };
            Line(WorldGame.OffscreenMen(fresh) == 5, "a squad never in the world counts at its size");
        }
        finally { w.Dispose(); }
    }
}
