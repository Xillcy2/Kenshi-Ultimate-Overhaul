using KuoLivingWorld;

namespace KuoLivingWorldCheck;

/// <summary>(KUO Standalone) The fate check (<see cref="FateCheck"/>) on fake facts: replacement towns another mod adds to our town records are
/// named once per mod, with the towns; ours (the table's rows, the placed record, the restored copy) never are.</summary>
static class FateCheckRun
{
    static int passes, failures;

    static void Check(bool ok, string what)
    {
        if (ok) { passes++; Console.WriteLine($"pass  {what}"); }
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    internal static int Run()
    {
        var facts = Facts.From(new FactsFile
        {
            Towns =
            [
                new() { Town = "1-KUO.mod", Name = "Squin", Restored = "2-KUO.mod", Rows = [new() { Record = "3-KUO.mod" }, new() { Record = "4-Base.mod" }] },
                new() { Town = "5-KUO.mod", Name = "Stack", Rows = [new() { Record = "6-KUO.mod" }] },
                new() { Town = "7-KUO.mod", Name = "Admag", Rows = [new() { Record = "8-KUO.mod" }] },
            ],
        });
        Func<string, IEnumerable<string>> Listed(Dictionary<string, string[]> extra) => town =>
            facts.Holdings[town].Keys.Concat(extra.GetValueOrDefault(town, []));

        var none = FateCheck.Line(facts, Listed(new()));
        Check(none is null, $"fates: no rows but ours (the table's rows, the placed record, the restored copy): no line{(none is null ? "" : ": " + none)}");
        Check(FateCheck.Line(facts, _ => []) is null, "  a town record with no replacement towns at all: no line");

        var two = FateCheck.Line(facts, Listed(new() { ["1-KUO.mod"] = ["100-Other Mod.mod"], ["5-KUO.mod"] = ["101-Other Mod.mod"] }));
        Check(two is not null && two.Split("Other Mod.mod").Length == 2 && two.Contains("Other Mod.mod (Squin, Stack)") && !two.Contains("Admag") && !two.Contains(';'),
            $"fates: two extra rows in two towns from one mod: one line that names the mod once and both towns: {two}");

        var hyphen = FateCheck.Line(facts, Listed(new() { ["7-KUO.mod"] = ["300-5-Kenshi Aftermath - Base.mod"] }));
        Check(hyphen is not null && hyphen.Contains("5-Kenshi Aftermath - Base.mod (Admag)"), $"fates: a mod name with a hyphen is shown in full: {hyphen}");

        var many = FateCheck.Line(facts, Listed(new() { ["1-KUO.mod"] = ["9-Zed.mod", "10-Abe.mod"] }));
        Check(many is not null && many.IndexOf("Abe.mod (Squin)", StringComparison.Ordinal) is >= 0 and var a && many.IndexOf("Zed.mod (Squin)", StringComparison.Ordinal) > a
              && many.Contains("; "), $"fates: two mods: one part each, in order: {many}");

        Console.WriteLine($"fates: {passes} pass, {failures} fail");
        return failures == 0 ? 0 : 1;
    }
}
