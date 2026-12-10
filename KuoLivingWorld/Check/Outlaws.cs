using System.Text.Json;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;

namespace KuoLivingWorldCheck;

/// <summary>(3.7.0) Over the real data (an engine order file): every leader the facts name whom a faction of her own nation has a bounty on, read as
/// the mod reads it at load (<see cref="FactsFile.WithWantedBy"/>). These are the leaders whose capture earns merit with their nation instead of a
/// betrayal. Usage: outlaws &lt;order.json&gt; &lt;kuo-world.json&gt;.</summary>
static class Outlaws
{
    internal static int Run(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("outlaws <order.json> <kuo-world.json>"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var db = GameDatabase.Load(lo);
        var file = FactsFile.Parse(File.ReadAllText(args[1]))
            .WithWantedBy(id => db.Find(id) is { } r ? [.. r.GetReferences("bounty factions").Select(x => x.TargetStringId)] : null, out int outlaws);
        var facts = Facts.From(file);
        Console.WriteLine($"info  {file.Leaders.Count} leaders, {file.Leaders.Count(l => l.WantedBy.Count > 0)} with a bounty, {outlaws} wanted by their own nation");
        foreach (var l in file.Leaders.Where(facts.OutlawOfOwnNation).OrderBy(l => l.Id, StringComparer.Ordinal))
            Console.WriteLine($"outlaw  {l.Name} ({l.Id}) of {facts.NationOf(l.Faction)?.Name}, wanted by {string.Join(", ", facts.NationsWanting(l).Select(n => n.Name))}");
        return 0;
    }
}
