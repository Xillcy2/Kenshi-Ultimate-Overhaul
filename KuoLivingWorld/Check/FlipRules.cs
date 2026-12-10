using System.Numerics;
using KuoLivingWorld;

namespace KuoLivingWorldCheck;

/// <summary>
/// (KUO Standalone, Task 5.4, F11) The long run's own rules, without a game: <see cref="LongRun.Flips"/> (a town that goes back to a holder it lost
/// less than the window before), the run's arguments (<c>--fresh</c>, <c>--fall</c>, <c>--max-flips</c>), the fallen leaders set before the
/// starting holders are read, and the pass rule with a flip limit. A 30-day run passed before even if towns changed hands every day (F11).
/// </summary>
static class FlipRules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    static (double Hours, int Site, string Town, string From, string To) C(double day, int site, string town, string from, string to) =>
        (day * 24, site, town, from, to);

    static string? Refusal(Action a)
    {
        try { a(); return null; }
        catch (ArgumentException e) { return e.Message; }
    }

    /// <summary>Two sites: site 0 (town T) is held by "N1" while the leader L1 lives and by "N2" once L1 is dead; site 1 (town U) by "N3".</summary>
    sealed class FallGame : IPolitics
    {
        public readonly Dictionary<string, byte> States = new(StringComparer.Ordinal);
        public double GameHours => 7;
        public long UniquesVersion { get; private set; } = 1;
        public (byte State, bool Player) Unique(string id) => (States.TryGetValue(id, out var s) ? s : (byte)1, false);
        public bool Known(string id) => States.ContainsKey(id);
        public int SiteCount => 2;
        public string SiteRecord(int site) => site == 0 ? "T" : "U";
        public string SiteCurrent(int site) => SiteRecord(site);
        public string? SiteNext(int site) => site == 0 && Unique("L1").State == 0 ? "T.held" : null;
        public Vector3 SitePosition(int site) => new(site * 1000, 0, 0);
        public void SetMarker(string id, bool dead) { States[id] = dead ? (byte)0 : (byte)1; UniquesVersion++; }
        public string Holder(int site) => (SiteNext(site) ?? SiteCurrent(site)) switch { "T" => "N1", "T.held" => "N2", _ => "N3" };
    }

    internal static int Run()
    {
        failures = passes = 0;

        // 1. Flips: back to the holder it lost, within the window (8 game days, LongRun.FlipDays)
        Check(LongRun.FlipDays == 8, $"the run's flip window is 8 game days ({LongRun.FlipDays})");
        var back3 = LongRun.Flips([C(2, 5, "Stoat", "A", "B"), C(5, 5, "Stoat", "B", "A")], 8);
        Check(back3.Count == 1 && back3[0].Contains("Stoat", StringComparison.Ordinal) && back3[0].Contains("back to A", StringComparison.Ordinal)
              && back3[0].Contains("3.0 days", StringComparison.Ordinal), $"A to B to A in 3 days is a flip ({string.Join("; ", back3)})");
        Check(LongRun.Flips([C(2, 5, "Stoat", "A", "B"), C(11, 5, "Stoat", "B", "A")], 8).Count == 0, "A to B to A in 9 days is no flip (limit 8)");
        Check(LongRun.Flips([C(2, 5, "Stoat", "A", "B"), C(10, 5, "Stoat", "B", "A")], 8).Count == 0, "A to B to A in exactly 8 days is no flip");
        Check(LongRun.Flips([C(2, 5, "Stoat", "A", "B"), C(9.9, 5, "Stoat", "B", "A")], 8).Count == 1, "A to B to A in 7.9 days is a flip");
        Check(LongRun.Flips([C(2, 5, "Stoat", "A", "B"), C(3, 5, "Stoat", "B", "C")], 8).Count == 0, "A to B to C is no flip");
        Check(LongRun.Flips([C(2, 5, "Stoat", "A", "B"), C(3, 5, "Stoat", "B", "C"), C(4, 5, "Stoat", "C", "A")], 8).Count == 1,
              "A to B to C to A in 2 days is one flip (back to A)");
        Check(LongRun.Flips([C(2, 5, "Heft", "A", "B"), C(2, 9, "Heft", "A", "B")], 8).Count == 0, "two placements of one town changing together are no flip");
        Check(LongRun.Flips([C(2, 5, "Heft", "A", "B"), C(3, 9, "Heft", "B", "A")], 8).Count == 0,
              "one placement taken and another placement of the same town given back are no flip (each site its own history)");
        Check(LongRun.Flips([C(3, 5, "Stoat", "B", "A"), C(2, 5, "Stoat", "A", "B")], 8).Count == 1, "changes out of order are put in order first");
        Check(LongRun.Flips([C(1, 5, "Stoat", "A", "B"), C(2, 5, "Stoat", "B", "A"), C(3, 5, "Stoat", "A", "B")], 8).Count == 2,
              "A to B to A to B is two flips");
        Check(LongRun.Flips([C(2, 5, "Stoat", "A", "B"), C(5, 5, "Stoat", "B", "A")], 8).All(f => f.Contains("site 5", StringComparison.Ordinal)),
              "a flip names its site, so two placements of one town are told apart");
        Check(LongRun.Flips([], 8).Count == 0, "no changes, no flips");

        // 2. The arguments
        var plain = LongRun.Parse(["o.json", "C:\\save\\kuo-codelayer", "--days", "30", "--intensity", "1", "--tick-seconds", "0.0333333", "--report", "r.json"]);
        Check(plain.Order == "o.json" && plain.Save == "C:\\save\\kuo-codelayer" && plain.Days == 30 && plain.Intensity == 1 && Math.Abs(plain.TickSeconds - 0.0333333f) < 1e-6
              && plain.Report == "r.json" && plain.Fall.Count == 0 && plain.MaxFlips is null, "a save path, the days and the rest as before; no fall, no flip limit");
        var fresh = LongRun.Parse(["o.json", "--fresh", "--days", "2"]);
        Check(fresh.Save is null && fresh.Days == 2, $"--fresh: no save path at all ({fresh.Save ?? "none"})");
        var fall = LongRun.Parse(["o.json", "--fresh", "--fall", "1533491-__world reactions Slavers.mod,59164-Dialogue.mod"]);
        Check(fall.Fall.SequenceEqual(["1533491-__world reactions Slavers.mod", "59164-Dialogue.mod"]),
              $"--fall splits on commas only, spaces kept ({string.Join(" | ", fall.Fall)})");
        Check(LongRun.Parse(["o.json", "--fresh", "--max-flips", "0"]).MaxFlips == 0, "--max-flips 0 is a limit of 0");
        Check(LongRun.Parse(["o.json", "--fresh", "--max-flips", "3"]).MaxFlips == 3, "--max-flips 3 is a limit of 3");
        Check(Refusal(() => LongRun.Parse(["o.json", "--fresh", "--max-flips", "-1"])) is { } neg && neg.Contains("--max-flips", StringComparison.Ordinal),
              "--max-flips -1 is refused");
        Check(Refusal(() => LongRun.Parse(["o.json", "--fresh", "--max-flips", "x"])) is not null, "--max-flips x is refused");
        Check(Refusal(() => LongRun.Parse(["o.json", "--fresh", "--max-flip", "0"])) is { } typo && typo.Contains("--max-flip", StringComparison.Ordinal),
              "an unknown option is refused, not passed over (a misspelt limit would otherwise be no limit)");
        Check(Refusal(() => LongRun.Parse(["o.json", "--fresh", "--days"])) is not null, "an option without its value is refused");
        Check(Refusal(() => LongRun.Parse(["o.json", "--fresh", "--fall", "a,,b"])) is not null, "--fall with an empty id is refused");
        Check(Refusal(() => LongRun.Parse(["o.json", "--fresh", "--fall", "a,a"])) is not null, "--fall naming one leader twice is refused");
        Check(Refusal(() => LongRun.Parse(["o.json"])) is not null, "no save and no --fresh is refused");
        Check(plain.Threads == 4 && plain.ProfileHours is null, "four threads and no profile by default, as before");
        var diag = LongRun.Parse(["o.json", "--fresh", "--threads", "1", "--profile", "6"]);
        Check(diag.Threads == 1 && diag.ProfileHours == 6, "--threads 1 --profile 6 (the 0.27.0 diagnosis)");
        Check(Refusal(() => LongRun.Parse(["o.json", "--fresh", "--threads", "0"])) is not null && Refusal(() => LongRun.Parse(["o.json", "--fresh", "--profile", "0"])) is not null,
              "--threads 0 and --profile 0 are refused");

        string[] leaders = ["51751-Dialogue.mod", "56365-Dialogue.mod", "1533491-__world reactions Slavers.mod"];
        Check(Refusal(() => LongRun.CheckFall(["51751-Dialogue.mod", "1533491-__world reactions Slavers.mod"], leaders)) is null, "leaders the facts know are taken");
        Check(Refusal(() => LongRun.CheckFall(["51751-Dialogue.mod", "99-nobody.mod"], leaders)) is { } who && who.Contains("99-nobody.mod", StringComparison.Ordinal)
              && who.Contains("facts", StringComparison.Ordinal), "an id the facts don't know is refused by name");
        Check(Refusal(() => LongRun.CheckFall(["51751-dialogue.mod"], leaders)) is not null, "ids are matched exactly (case too)");

        // 3. The start: the fallen leaders die first, then the holders and the leaders' states are read, so the run doesn't count the fall
        var g = new FallGame();
        var (holders, states) = LongRun.Begin(g, ["L1"], [0, 1], g.Holder, ["L1", "L2"]);
        Check(g.Unique("L1").State == 0, "the fallen leader is dead");
        Check(holders[0] == "N2" && holders[1] == "N3", $"the starting holders are read after the fall ({holders[0]}, {holders[1]})");
        Check(states["L1"] == 0 && states["L2"] == 1, "the leaders' starting states are read after the fall");
        var g2 = new FallGame();
        var (h2, _) = LongRun.Begin(g2, [], [0, 1], g2.Holder, ["L1"]);
        Check(h2[0] == "N1" && g2.States.Count == 0, "with no fall nothing is set");

        // 4. Passing: every change explained, an assault decided, and with a limit no more flips than it
        Check(LongRun.Passes(0, 1, 5, null), "with no limit, flips are only listed (the normal KUO's runs don't change)");
        Check(!LongRun.Passes(0, 1, 1, 0), "one flip over a limit of 0 fails");
        Check(LongRun.Passes(0, 1, 1, 1) && !LongRun.Passes(0, 1, 2, 1), "a limit of 1 takes one flip, not two");
        Check(!LongRun.Passes(1, 1, 0, 0) && !LongRun.Passes(0, 0, 0, 0), "an unexplained change or no assault decided still fails");

        // 5. (Task 5.5) A ruin its recovery clock rebuilds (KUO's resettlement, `recovery` in the facts) is explained, not a change of the war
        var clocks = new List<ClockFact> { new() { Town = "T", Name = "Testville", Days = 30 } };
        Check(LongRun.Rebuilt(clocks, "T", "(ruins)", 31), "a ruin rebuilt after its clock's days is explained");
        Check(LongRun.Rebuilt(clocks, "T", "(ruins)", 29.5), "within a day of the clock too (the clock counts political days)");
        Check(!LongRun.Rebuilt(clocks, "T", "(ruins)", 10), "a ruin back far sooner than its clock is not");
        Check(!LongRun.Rebuilt(clocks, "T", "N1", 40), "a change from a holder, not a ruin, is not");
        Check(!LongRun.Rebuilt(clocks, "U", "(ruins)", 40), "a town with no recovery clock is not");

        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      flips: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
