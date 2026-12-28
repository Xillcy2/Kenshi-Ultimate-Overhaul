using System.Text.Json;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
namespace KuoLivingWorldCheck;
/// <summary>places &lt;order.json&gt;: every town record of the real map, how often it stands there and where (to choose the places the player can take).</summary>
static class PlacesRun
{
    internal static int Run(string[] args)
    {
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        if (order.TryGetProperty("mods", out var mods)) foreach (var m in mods.EnumerateArray())       // what the edition needs (UWE and the rest)
            lo.Entries.Add(new(m.GetProperty("name").GetString()!, Path.GetFullPath(m.GetProperty("path").GetString()!)));
        var k = order.GetProperty("kuo");
        lo.Entries.Add(new(k.GetProperty("name").GetString()!, Path.GetFullPath(k.GetProperty("path").GetString()!)));
        var db = GameDatabase.Load(lo);
        var setup = Determinism.SetupFrom(install, lo, db);
        foreach (var g in setup.Data.Sites.GroupBy(s => s.Record.Id).OrderBy(g => g.First().Record.Name))
            Console.WriteLine($"{g.Count()} | {g.Key} | {g.First().Record.Name} | {string.Join(" ", g.Take(4).Select(s => $"({s.Position.X:0},{s.Position.Z:0}) r{s.Town.Radius:0} b{s.Buildings.Count}"))}");
        return 0;
    }
}
