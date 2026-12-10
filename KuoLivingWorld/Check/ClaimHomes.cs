using System.Security.Cryptography;
using System.Text.Json;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

static partial class ClaimHomes
{
    static int passes, failures;

    static void Check(bool ok, string what)
    {
        if (ok) { passes++; Console.WriteLine($"pass  {what}"); }
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    /// <summary>The planted faults of the pure parts: every rule of <see cref="Judge"/>, the keep exception of <see cref="LostHomes"/>, how a squad's
    /// people are counted and the order's hashes.</summary>
    static int SelfTest()
    {
        // rule 1: no claim rows tests nothing
        Check(NothingToTest(0, false) is not null, "rule 1: no claim rows and no --allow-none: refused");
        Check(NothingToTest(0, true) is null, "rule 1: no claim rows with --allow-none: allowed (loudly)");
        Check(NothingToTest(2, false) is null, "rule 1: claim rows: nothing to refuse");

        Check(Judge("Heft", 1, 1, [], 20, 30).Count == 0, "a good town: no problem");
        var r2 = Judge("Guard Outpost", 1, 2, [], 20, 30);
        Check(r2.Count == 1 && r2[0].Contains("1 of its 2 placements"), $"rule 2: one of two placements: {string.Join("; ", r2)}");
        var r2b = Judge("Gone", 0, 1, [], 0, 0);
        Check(r2b.Any(x => x.Contains("isn't in the world")), $"rule 2: not in the world: {string.Join("; ", r2b)}");
        var r3 = Judge("Heft", 1, 1, ["#3 Heft Guards"], 20, 30);
        Check(r3.Count == 1 && r3[0].Contains("Heft Guards"), $"rule 3: a squad without a building: {string.Join("; ", r3)}");
        var r4 = Judge("Heft", 1, 1, [], 7, 30);
        Check(r4.Count == 1 && r4[0].Contains("7 people"), $"rule 4: 7 people where the town has 30: {string.Join("; ", r4)}");
        Check(Judge("Heft", 1, 1, [], 8, 30).Count == 0, "rule 4: 8 people where it has 30: enough");
        Check(Judge("Hamlet", 1, 1, [], 3, 6).Count == 0 && Judge("Hamlet", 1, 1, [], 2, 6).Count == 1, "rule 4: half of 6 is 3 (3 enough, 2 not)");
        var r5 = Judge("Heft", 1, 1, [], 0, 0);
        Check(r5.Count == 1 && r5[0].Contains("nobody lives"), $"rule 5: nobody, where nobody lived before either: {string.Join("; ", r5)}");

        // the keep exception
        var keep = LostHomes("keep", [("Drifters", false), ("Guards", true)]);
        Check(keep.Count == 1 && keep[0] == "Guards", $"keep: a squad that never had a home is fine, one that loses its home is listed: {string.Join(", ", keep)}");
        var from = LostHomes("from", [("Farmers", false), ("Gate guards", true)]);
        Check(from.Count == 2, $"from: every squad without a home is listed: {string.Join(", ", from)}");
        Check(LostHomes("squads", [("Smiths", false)]).Count == 1, "squads: a squad without a home is listed");

        // a squad's people: the leader, and squad and squad2 at v0 (v1 is the top of the range)
        var t = new SquadTemplate
        {
            Id = "1-t", Name = "t", Leader = new RecordLink("2-c", 1, 0, 0),
            Squad = [new RecordLink("3-c", 3, 5, 0), new RecordLink("4-c", 0, 0, 0)], Squad2 = [new RecordLink("5-c", 2, 4, 0)],
        };
        Check(PeopleOf(t) == 6, $"a squad's people: 1 leader + 3 + 2 = 6 ({PeopleOf(t)})");
        Check(PeopleOf(new SquadTemplate { Id = "6-t", Name = "u", Squad = [new RecordLink("3-c", 4, 4, 0)] }) == 4, "a squad with no leader: 4");
        // a bar entry: v0 squads (v1 is the chance)
        Check(BarPeople(t, new RecordLink("1-t", 2, 50, 0)) == 12, $"a bar entry of 2 squads at 50%: 12 people ({BarPeople(t, new RecordLink("1-t", 2, 50, 0))})");

        // the order: the staged .mod and facts must be the ones the order names
        Check(StaleOrder("aa", "aa", "ff", "ff", "aa").Count == 0, "order: the staged .mod and facts match");
        Check(StaleOrder("aa", "bb", "ff", "ff", "aa").Count == 1, "order: a wrong .mod hash stops it");
        Check(StaleOrder("aa", "aa", "ff", "ee", "aa").Count == 1, "order: an old facts file staged stops it");
        Check(StaleOrder("aa", "aa", "ff", "ff", "cc").Count == 1, "order: facts made for another build stop it");
        Check(StaleOrder("aa", null, "ff", null, "aa").Count == 2, "order: missing files stop it");

        Console.WriteLine($"claims self-test: {passes} pass, {failures} fail");
        return failures == 0 ? 0 : 1;
    }
}

/// <summary>
/// (KUO Standalone, Task 3.5, plan F10) Do the people of each claimed town really get homes? For every table row with a <c>claim</c> in the facts,
/// and every placement of its town, the engine's own housing (<see cref="ResidentHomes.Entries"/>, <see cref="ResidentHomes.Assign"/>,
/// <see cref="PopulationSystem.BarEntries"/>, <see cref="ResidentHomes.DefaultResident"/>) over the buildings really placed there, with the claim's
/// record and with the town's own record (the town as it is without the claim). Fails when there are no claim rows (unless --allow-none), a
/// placement is missing, a resident squad gets no building (a <c>keep</c> claim only for squads that had one before: the base game doesn't house
/// all its residents, F20), fewer than min(8, half the placed town's) people live there, or nobody does. The order (claims.sh) names the staged
/// .mod's and facts' sha256, and the check stops when the staged files aren't those, so it can't test an old build.
/// </summary>
static partial class ClaimHomes
{
    internal static int Run(string[] args)
    {
        if (args.Contains("--self-test")) return SelfTest();
        if (args.Length < 1 || args[0].StartsWith("--")) { Console.Error.WriteLine("claims <order.json> [--allow-none] | claims --self-test"); return 2; }
        bool allowNone = args.Contains("--allow-none");
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var kuo = order.GetProperty("kuo");
        string modPath = kuo.GetProperty("path").GetString()!, factsPath = order.GetProperty("facts").GetString()!;
        string factsText = File.Exists(factsPath) ? File.ReadAllText(factsPath) : "";
        var file = FactsFile.Parse(factsText.Length > 0 ? factsText : "{}");
        var stale = StaleOrder(order.GetProperty("build").GetString()!, Sha(modPath), order.GetProperty("facts_sha256").GetString()!, Sha(factsPath), file.Build);
        foreach (var s in stale) Line(false, $"claims: {s}");
        if (stale.Count > 0) { Console.WriteLine("FAIL  claims: the staged files aren't the order's: nothing was checked (run claims.sh again)"); return 1; }

        var claims = file.Towns.SelectMany(t => t.Rows.Where(r => r.Claim is not null).Select(r => (Town: t, Row: r))).ToList();
        if (NothingToTest(claims.Count, allowNone) is { } none) { Line(false, $"claims: {none}"); return 1; }
        if (claims.Count == 0)
        {
            Console.WriteLine("!!!!  claims: --allow-none: THE FACTS HAVE NO CLAIM ROWS, SO NOTHING WAS TESTED (the staged .mod and facts match the order)");
            Console.WriteLine("PASS  claims: 0 claim rows, nothing tested (--allow-none)");
            return 0;
        }

        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, modPath));
        var setup = Determinism.LoadSetup(install, lo);
        var db = setup.Db;
        string? player = db.Find(FactionData.PlayerId) is not null ? FactionData.PlayerId : null;
        var placed = order.GetProperty("placed");

        int failures = 0;
        foreach (var (town, row) in claims)
        {
            var c = row.Claim!;
            var expected = placed.TryGetProperty(town.Town, out var ids) ? ids.EnumerateArray().Select(x => x.GetString()!).Distinct().ToList() : [];
            var sites = setup.Data.Sites.Where(s => s.Record.Id == town.Town && expected.Contains(s.InstanceId) && s.Buildings.Count > 0).ToList();
            foreach (var s in setup.Data.Sites.Where(s => s.Record.Id == town.Town && !sites.Contains(s)))
                Console.WriteLine($"info  {town.Name}: placement {s.InstanceId} not counted ({(s.Buildings.Count == 0 ? "no buildings" : "not one the order lists")})");
            var problems = new List<string>();
            if (c.People is not ("keep" or "from" or "squads")) problems.Add($"{town.Name}: the claim's people are {c.People}, not keep, from or squads");
            if (db.Find(row.Record) is not { Type: FcsRecordType.Town }) problems.Add($"{town.Name}: the claim's record {row.Record} isn't a town in the built mod");
            var lost = new List<string>();
            (int People, int Placed)? worst = null;
            foreach (var site in sites)
            {
                if (problems.Count > 0) break;
                var (now, nowFaction) = Homes.AsTown(db, site, row.Record);
                var (before, beforeFaction) = Homes.AsTown(db, site, town.Town);
                var housed = ResidentHomes.Assign(db, now, nowFaction, site.Buildings, player);
                var housedBefore = ResidentHomes.Assign(db, before, beforeFaction, site.Buildings, player);
                var notHoused = new List<(string Squad, bool HadHome)>();
                var why = new List<string>();
                foreach (var e in ResidentHomes.Entries(now, nowFaction))
                {
                    if (housed.Any(x => x.Template.Id == e.Id)) continue;
                    string source = c.Copies.GetValueOrDefault(e.Id, e.Id);
                    bool had = housedBefore.Any(x => x.Template.Id == source || x.Template.Id == e.Id);
                    notHoused.Add(($"{Homes.Name(db, e.Id)} ({e.Id})", had));
                    why.Add($"{Homes.Name(db, e.Id)}: {WhyNot(db, e.Id, site.Buildings)}{(had ? "" : "; had no home before either")}");
                }
                foreach (var x in LostHomes(c.People, notHoused)) lost.Add($"{site.InstanceId} {x}");
                int people = People(db, housed, PopulationSystem.BarEntries(now, nowFaction));
                int placedPeople = People(db, housedBefore, PopulationSystem.BarEntries(before, beforeFaction));
                var used = new HashSet<TownBuilding>(housed.Select(x => x.Building), ReferenceEqualityComparer.Instance);
                int empty = site.Buildings.Count(b => b.CanHouse && (player is null || b.OwnerFactionId != player) && !used.Contains(b));
                string? dflt = ResidentHomes.DefaultResident(now, nowFaction)?.Id;
                Console.WriteLine($"claim {town.Name} {site.InstanceId} ({row.Name}, {c.Power}, {c.People}): {housed.Count} squads housed " +
                                  $"[{string.Join(", ", housed.GroupBy(x => x.Template.Id).Select(g => $"{Homes.Name(db, g.Key)}{(g.Key == dflt ? " (default)" : "")} x{g.Count()}"))}]; " +
                                  $"not housed: {(why.Count == 0 ? "none" : string.Join("; ", why))}; people {people} (as placed {placedPeople}); empty buildings {empty}");
                double need = Math.Min(8, placedPeople / 2.0);
                if (worst is null || people - need < worst.Value.People - Math.Min(8, worst.Value.Placed / 2.0)) worst = (people, placedPeople);
            }
            problems.AddRange(Judge(town.Name, sites.Count, expected.Count, lost, worst?.People ?? 0, worst?.Placed ?? 0));
            Line(problems.Count == 0, $"claims: {town.Name} ({c.Power}, {c.People}, {sites.Count} of {expected.Count} placements){(problems.Count == 0 ? "" : ": " + string.Join("; ", problems))}");
            if (problems.Count > 0) failures++;
        }
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}  claims: {claims.Count} claim rows, {failures} with problems");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Rule 1: a run with no claim rows tests nothing, so it fails unless --allow-none says so (Task 3.6 only).</summary>
    internal static string? NothingToTest(int claimRows, bool allowNone) =>
        claimRows == 0 && !allowNone ? "the facts have no claim rows, so nothing would be tested (--allow-none to allow it)" : null;

    /// <summary>Rules 2 to 5 for one claimed town: its placements, the squads that lost a home (<see cref="LostHomes"/>), and the people of its
    /// worst placement against the people that placement has as placed. Empty: the town passes.</summary>
    internal static List<string> Judge(string town, int placements, int expected, IReadOnlyList<string> lostHomes, int people, int placedPeople)
    {
        var problems = new List<string>();
        if (placements == 0) problems.Add($"{town} isn't in the world (0 of its {expected} placements)");
        else if (placements < expected) problems.Add($"{town}: only {placements} of its {expected} placements are in the world");
        if (lostHomes.Count > 0) problems.Add($"{town}: {lostHomes.Count} resident squad(s) get no building: {string.Join(", ", lostHomes)}");
        if (people == 0) problems.Add($"{town}: nobody lives there");
        else if (people < Math.Min(8, placedPeople / 2.0)) problems.Add($"{town}: {people} people live there, fewer than min(8, half of its {placedPeople} as placed)");
        return problems;
    }

    /// <summary>Rule 3: the resident squads without a building that count. A <c>keep</c> claim's squad counts only when it (or the squad it was
    /// copied from) had a home in the same placement of the unclaimed town (F20); every other kind needs a home for every squad.</summary>
    internal static List<string> LostHomes(string people, IReadOnlyList<(string Squad, bool HadHome)> notHoused) =>
        [.. notHoused.Where(x => people != "keep" || x.HadHome).Select(x => x.Squad)];

    /// <summary>A squad's people: its leader, and every <c>squad</c> and <c>squad2</c> entry at v0 (SquadTemplate: v0, v1 are the count's range,
    /// so v0 is the fewest the factory makes).</summary>
    internal static int PeopleOf(SquadTemplate t) =>
        (t.Leader is not null ? 1 : 0) + t.Squad.Concat(t.Squad2).Sum(e => Math.Max(0, e.V0));

    /// <summary>A bar entry's people: v0 squads (v1 is the chance of each, PopulationSystem.BarCount) of the template's people.</summary>
    internal static int BarPeople(SquadTemplate t, RecordLink bar) => Math.Max(0, bar.V0) * PeopleOf(t);

    static int People(GameDatabase db, List<(TownBuilding Building, SquadTemplate Template)> housed, List<RecordLink> bars) =>
        housed.Sum(x => PeopleOf(x.Template))
        + bars.Sum(b => db.Find(b.Id) is { } r && ResidentHomes.IsTemplate(r) ? BarPeople(SquadTemplate.From(r), b) : 0);

    /// <summary>Why a resident entry got no building, as far as the buildings show it.</summary>
    static string WhyNot(GameDatabase db, string id, IReadOnlyList<TownBuilding> buildings)
    {
        if (db.Find(id) is not { } r || !ResidentHomes.IsTemplate(r)) return "not a squad template";
        var t = SquadTemplate.From(r);
        if (t.LayoutInterior.Length > 0 && !buildings.Any(b => b.InteriorLayouts.Contains(t.LayoutInterior))) return $"no building here takes its interior {t.LayoutInterior}";
        if (t.LayoutInterior.Length == 0 && t.Buildings.Count > 0 && !buildings.Any(b => t.Buildings.Any(x => x.Id == b.BuildingId))) return "none of its named buildings is here";
        return "the buildings it can use went to other squads first";
    }

    /// <summary>The order against the staged files: the .mod's sha256 must be the order's build, the facts' sha256 the order's, and the facts
    /// must be made for that build. Empty: they match.</summary>
    internal static List<string> StaleOrder(string orderBuild, string? stagedMod, string orderFacts, string? stagedFacts, string factsBuild)
    {
        var problems = new List<string>();
        if (stagedMod != orderBuild) problems.Add(stagedMod is null ? "the staged .mod is missing" : $"the staged .mod is {stagedMod}, not the order's build {orderBuild}");
        if (stagedFacts != orderFacts) problems.Add(stagedFacts is null ? "the staged facts are missing" : $"the staged facts are {stagedFacts}, not the order's {orderFacts}");
        else if (factsBuild != orderBuild) problems.Add($"the facts were made for build {factsBuild}, not {orderBuild}");
        return problems;
    }

    static string? Sha(string path) => File.Exists(path) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : null;

    static void Line(bool ok, string what) => Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
}
