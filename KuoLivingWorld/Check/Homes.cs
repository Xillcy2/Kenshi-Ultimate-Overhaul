using System.Reflection;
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

/// <summary>
/// (2.1.2, a Discord report of 2026-11-26: "quite a few missing shopkeepers in Squin, and a bar run by the Northern Nobles, empty") Who lives in
/// which building of every town the overhaul touches, with the engine's own housing (<see cref="ResidentHomes.Assign"/>) over the real level
/// buildings (<see cref="TownBuildings"/>), and who the code layer would send away on a load (<c>TownHands</c>).
/// <list type="number">
/// <item>Homes: for every placed town and every record it can take, the housing with the overhaul's own people (its squad templates in the
/// record's <c>residents</c>) and without them. A town's own squad that the overhaul's people leave without a building is displaced (a shop or
/// bar without its keeper); a building an overhaul person takes from a shop or bar is listed.</item>
/// <item>Load: for every record of an overhaul town, the squads the engine makes there (its residents, bar squads and default resident, with
/// the faction's when the record has no <c>residents override</c>, and their housemates) that the code layer's town rule counts as another
/// record's people, so it despawns them when a save's squad comes in.</item>
/// </list>
/// Fails on any displaced squad or any squad the load rule would take from its own town.
/// </summary>
static class Homes
{
    /// <summary>(KUO Standalone) The suffix of our record ids: "-" and the file name of the order's <c>kuo</c> entry (either edition).</summary>
    static string KuoSuffix = "-Kenshi Ultimate Overhaul.mod";

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("homes <order.json> [--town <name>] [--verbose]"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        string? only = null;
        bool verbose = args.Contains("--verbose");
        for (int i = 1; i + 1 < args.Length; i++) if (args[i] == "--town") only = args[++i];
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        KuoSuffix = "-" + Path.GetFileName(kuo.GetProperty("name").GetString()!);
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var setup = Determinism.LoadSetup(install, lo);
        var db = setup.Db;
        var data = setup.Data;
        string? player = db.Find(FactionData.PlayerId) is not null ? FactionData.PlayerId : null;

        int failures = 0;
        failures += HomesPart(db, data, player, only, verbose);
        if (order.TryGetProperty("facts", out var factsPath))
        {
            var file = FactsFile.Parse(File.ReadAllText(factsPath.GetString()!));
            KuoLivingWorldMod.Facts = Facts.From(file, id => db.Find(id) is not null);
            TownHands.Data = data;
            failures += LoadPart(db, data, only, verbose);
        }
        else Console.WriteLine("info  no facts in the order: the load part is skipped");
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}  homes: {failures} problem(s)");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Every record a placed town can take: its own and every <c>override town</c> reachable from it.</summary>
    static List<string> RecordsOf(GameDatabase db, string placed)
    {
        var seen = new List<string> { placed };
        var set = new HashSet<string>(StringComparer.Ordinal) { placed };
        for (int i = 0; i < seen.Count; i++)
            if (db.Find(seen[i]) is { } r)
                foreach (var o in r.GetReferences("override town"))
                    if (set.Add(o.TargetStringId)) seen.Add(o.TargetStringId);
        return seen;
    }

    /// <summary>The record as the town (the engine's <c>TownSite.TakenOver</c>: no faction of its own keeps the placed town's).</summary>
    internal static (TownData Town, FactionData? Faction) AsTown(GameDatabase db, TownSite site, string record)
    {
        var town = TownData.From(db.Find(record)!);
        if (record != site.Record.Id) town = town with { Faction = town.Faction ?? site.Record.Faction };
        var faction = town.Faction is { } fid && db.Find(fid) is { Type: FcsRecordType.Faction } fr ? FactionData.From(fr) : null;
        return (town, faction);
    }

    static bool Ours(string id) => id.EndsWith(KuoSuffix, StringComparison.Ordinal);

    internal static string Name(GameDatabase db, string id) => db.Find(id)?.Name is { Length: > 0 } n ? n : id;

    static bool Keeper(SquadTemplate t) => t.IsTrader || t.BuildingDesignation == 3;

    static int HomesPart(GameDatabase db, PopulationData data, string? player, string? only, bool verbose)
    {
        int townsWithOurs = 0, recordsWithOurs = 0, recordsDisplacing = 0, displacedSquads = 0, displacedKeepers = 0, takenShops = 0, ourHoused = 0, ourHomeless = 0;
        var byPerson = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var site in data.Sites)
        {
            if (only is not null && !string.Equals(site.Record.Name, only, StringComparison.OrdinalIgnoreCase)) continue;
            if (site.Buildings.Count == 0) continue;
            bool any = false;
            foreach (var record in RecordsOf(db, site.Record.Id))
            {
                if (db.Find(record) is not { Type: FcsRecordType.Town }) continue;
                var (town, faction) = AsTown(db, site, record);
                if (!town.Residents.Any(r => Ours(r.Id))) continue;
                any = true;
                recordsWithOurs++;
                var with = ResidentHomes.Assign(db, town, faction, site.Buildings, player);
                var without = ResidentHomes.Assign(db, town with { Residents = [.. town.Residents.Where(r => !Ours(r.Id))] }, faction, site.Buildings, player);
                var countWith = with.GroupBy(x => x.Template.Id).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                var countWithout = without.GroupBy(x => x.Template.Id).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                var homeWithout = without.ToDictionary(x => x.Building.Key, x => x.Template, StringComparer.Ordinal);
                string? defaultId = ResidentHomes.DefaultResident(town, faction)?.Id;
                var lost = new List<string>();
                foreach (var (id, n) in countWithout)
                {
                    if (Ours(id) || id == defaultId) continue;
                    int left = countWith.GetValueOrDefault(id);
                    if (left >= n) continue;
                    var t = without.First(x => x.Template.Id == id).Template;
                    displacedSquads += n - left;
                    if (Keeper(t)) displacedKeepers += n - left;
                    lost.Add($"{Name(db, id)} {n}->{left}{(Keeper(t) ? " (shop/bar)" : "")}");
                }
                var took = new List<string>();
                foreach (var r in town.Residents.Where(r => Ours(r.Id)))
                {
                    var homes = with.Where(x => x.Template.Id == r.Id).ToList();
                    if (homes.Count == 0) { ourHomeless++; took.Add($"{Name(db, r.Id)}: no building"); continue; }
                    ourHoused += homes.Count;
                    byPerson[Name(db, r.Id)] = byPerson.GetValueOrDefault(Name(db, r.Id)) + 1;
                    foreach (var (b, _) in homes)
                    {
                        var before = homeWithout.GetValueOrDefault(b.Key);
                        bool shop = before is not null && Keeper(before);
                        if (shop) takenShops++;
                        took.Add($"{Name(db, r.Id)} (prio {r.V1}) in {b.BuildingId} {(before is null ? "(empty before)" : $"(was {Name(db, before.Id)}{(shop ? ", shop/bar" : "")})")}");
                    }
                }
                if (lost.Count > 0) recordsDisplacing++;
                if (lost.Count > 0 || verbose)
                {
                    Console.WriteLine($"town  {site.Record.Name} / {Name(db, record)}: {(lost.Count > 0 ? "DISPLACED " + string.Join("; ", lost) : "nobody displaced")}");
                    foreach (var t in took) Console.WriteLine($"        {t}");
                }
            }
            if (any) townsWithOurs++;
        }
        Console.WriteLine($"info  homes: {townsWithOurs} placed towns, {recordsWithOurs} records list people of ours as residents; {ourHoused} of our squads housed, {ourHomeless} without a building");
        // (KUO Standalone) no squad of ours anywhere (a wrong suffix, the wrong .mod): the check below would pass on nothing
        if (only is null && ourHoused + ourHomeless == 0)
        {
            Line(false, $"homes: no town lists a squad of ours (ids ending in {KuoSuffix}): nothing was checked");
            return 1;
        }
        Console.WriteLine($"info  homes: {recordsDisplacing} records displace a town squad: {displacedSquads} squads without a building because of ours, {displacedKeepers} of them shop or bar keepers; {takenShops} shop/bar buildings taken by ours");
        Line(displacedSquads == 0, $"homes: none of the towns' own squads loses its building to the overhaul's people ({displacedSquads} do)");
        return displacedSquads == 0 ? 0 : 1;
    }

    static readonly MethodInfo PeopleOfTown = typeof(TownHands).GetMethod("PeopleOfTown", BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>What the engine makes in a town that has <paramref name="record"/>: its resident and bar entries and default resident (with the
    /// faction's, as <see cref="ResidentHomes.Entries"/>, <see cref="PopulationSystem.BarEntries"/> and <see cref="ResidentHomes.DefaultResident"/>
    /// read them), and their housemates.</summary>
    static HashSet<string> EngineMakes(GameDatabase db, TownSite site, string record)
    {
        var (town, faction) = AsTown(db, site, record);
        var ids = new List<string>();
        ids.AddRange(ResidentHomes.Entries(town, faction).Select(e => e.Id));
        ids.AddRange(PopulationSystem.BarEntries(town, faction).Select(e => e.Id));
        if (ResidentHomes.DefaultResident(town, faction) is { } d) ids.Add(d.Id);
        var set = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (var id in ids) if (set.Add(id)) queue.Enqueue(id);
        while (queue.Count > 0)
            if (db.Find(queue.Dequeue()) is { } t)
                foreach (var m in t.GetReferences("housemates")) if (set.Add(m.TargetStringId)) queue.Enqueue(m.TargetStringId);
        return set;
    }

    static int LoadPart(GameDatabase db, PopulationData data, string? only, bool verbose)
    {
        var facts = KuoLivingWorldMod.Facts!;
        int records = 0, recordsHit = 0, squads = 0;
        foreach (var site in data.Sites)
        {
            if (only is not null && !string.Equals(site.Record.Name, only, StringComparison.OrdinalIgnoreCase)) continue;
            if (!facts.TownsByRecord.TryGetValue(site.Record.Id, out var fact) || !facts.Holdings.TryGetValue(fact.Town, out var held)) continue;
            var town = PeopleOfTown.Invoke(null, [data, site.Record.Id]);
            if (town is null) continue;
            var all = (HashSet<string>)town.GetType().GetProperty("All")!.GetValue(town)!;
            foreach (var record in held.Keys.Append(site.Record.Id).Distinct())
            {
                if (db.Find(record) is not { Type: FcsRecordType.Town }) continue;
                records++;
                var listed = TownHands.PeopleOf(data, record, site.Record.Id);
                var made = EngineMakes(db, site, record);
                var hit = made.Where(id => !listed.Free.Contains(id) && !listed.Jailed.Contains(id) && all.Contains(id)).OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (hit.Count == 0) continue;
                recordsHit++;
                squads += hit.Count;
                Console.WriteLine($"load  {site.Record.Name} / {Name(db, record)}: {hit.Count} of its own squads sent away when a save's squad comes in: " +
                                  string.Join(", ", hit.Take(verbose ? 99 : 8).Select(id => Name(db, id))) + (hit.Count > 8 && !verbose ? ", ..." : ""));
            }
        }
        Console.WriteLine($"info  load: {records} records of overhaul towns; {recordsHit} make squads the town rule counts as another record's ({squads} templates)");
        Line(squads == 0, $"load: no town's own squad (its faction's shops, bar people and residents included) is sent away from it on a load ({squads} are)");
        return squads == 0 ? 0 : 1;
    }

    static void Line(bool ok, string what) => Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
}
