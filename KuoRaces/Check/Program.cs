using KuoRaces;
using Meitou.Data.Fcs;

/// <summary>KuoRacesCheck: the race layer's offline rules (plan R1.4). Exit 0 when every line passes.</summary>
static class Program
{
    static int failed, passed;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "pass" : "FAIL")}  {what}");
        if (ok) passed++;
        else failed++;
    }

    static readonly KenshiRacesInfo Kr = new("kenshi.races", "0.10.4", "3845645473", "KenshiRaces.mod");
    static readonly Contract Two = new([new("10-KenshiRaces.mod", "RACE"), new("30-KenshiRaces.mod", "RACE_GROUP")]);
    const string Placeholder = "500-Kenshi Ultimate Overhaul.mod";

    static PatchOp Edit(string id, string type, Dictionary<string, List<RefEntry>>? refs = null, Dictionary<string, List<string>>? remove = null) =>
        new("edit", id, type, null, null, null, null, null, null, refs, remove);

    static PatchOp Add(string id, string type, string? name) => new("add", id, type, name, null, null, null, new() { ["name"] = name ?? "" }, null, null, null);

    static Dictionary<string, string> Full() => new()
    {
        [Placeholder] = "CHARACTER", ["10-KenshiRaces.mod"] = "RACE", ["30-KenshiRaces.mod"] = "RACE_GROUP", ["17-gamedata.quack"] = "RACE",
    };

    static int Main()
    {
        var swap = Edit(Placeholder, "CHARACTER", new() { ["race"] = [new("10-KenshiRaces.mod", [100, 0, 0])] }, new() { ["race"] = ["17-gamedata.quack"] });
        var patch = new RacePatch(RacePatch.ExpectedFormat, "d1", true, Kr, ["leoma"], Two, [swap]);

        Console.WriteLine("-- the contract");
        var none = new FakeData(new() { [Placeholder] = "CHARACTER" });
        var r = PatchApplier.Apply(patch, none);
        Check(!r.On && r.Changes == 0 && none.Edits.Count == 0 && r.Reason == PatchReason.Absent && !r.Problem, "without Kenshi Races: off, nothing applied, not a problem");

        var partial = new FakeData(new() { [Placeholder] = "CHARACTER", ["10-KenshiRaces.mod"] = "RACE" });
        r = PatchApplier.Apply(patch, partial);
        Check(!r.On && partial.Edits.Count == 0 && r.Reason == PatchReason.ContractChanged && r.Problem, "a record of Kenshi Races missing: off, nothing applied, a problem");
        Check(r.Detail.Contains("30-KenshiRaces.mod") && r.Detail.Contains("1 of 2"), "and the line names the record");

        var retyped = new FakeData(Full()) { };
        retyped.Types["30-KenshiRaces.mod"] = "RACE";
        r = PatchApplier.Apply(patch, retyped);
        Check(!r.On && retyped.Edits.Count == 0 && r.Reason == PatchReason.ContractChanged, "a record of another type: off, nothing applied");

        Console.WriteLine("-- applying");
        var full = new FakeData(Full());
        r = PatchApplier.Apply(patch, full);
        Check(r.On && r.Changes == 1 && r.Reason == PatchReason.Applied, "with Kenshi Races the edit is applied");
        Check(full.Refs(Placeholder, "race").SequenceEqual([("17-gamedata.quack", int.MaxValue, int.MaxValue, int.MaxValue), ("10-KenshiRaces.mod", 100, 0, 0)]),
            "removals first, then additions, in one change of the list");

        var empty = PatchApplier.Apply(patch with { Ops = [] }, new FakeData(Full()));
        Check(empty.On && empty.Changes == 0 && empty.Detail.StartsWith("0 changes"), "an empty patch with Kenshi Races: on, 0 changes");

        Console.WriteLine("-- optional edits");
        var opt = patch with { Ops = [swap with { Optional = true }, Edit("9-Elsewhere.mod", "CHARACTER", new() { ["race"] = [new("10-KenshiRaces.mod", [5, 0, 0])] }) with { Optional = true }] };
        var od = new FakeData(Full());
        r = PatchApplier.Apply(opt, od);
        Check(r.On && r.Changes == 1 && r.Detail.Contains("1 skipped") && !od.Edits.Any(e => e.Id == "9-Elsewhere.mod"), "an optional edit of a record not loaded is skipped, the rest applied");
        var notOpt = patch with { Ops = [swap, Edit("9-Elsewhere.mod", "CHARACTER")] };
        var nd = new FakeData(Full());
        Check(PatchApplier.Apply(notOpt, nd).Reason == PatchReason.BadTarget && nd.Edits.Count == 0, "the same edit not optional: off, nothing applied");
        var retypedOpt = new FakeData(Full()) { };
        retypedOpt.Types[Placeholder] = "RACE";
        Check(PatchApplier.Apply(patch with { Ops = [swap with { Optional = true }] }, retypedOpt) is { On: true, Changes: 0 } && retypedOpt.Edits.Count == 0,
            "an optional edit of a record of another type is skipped");
        Check(RacePatch.Read("""{"format":"kuo-races/1","enabled":true,"ops":[{"op":"edit","id":"x","type":"CHARACTER","optional":true}]}""").Ops![0].Optional,
            "optional read from the file");

        Console.WriteLine("-- all or nothing");
        var good = Add("700-Kenshi Ultimate Overhaul.mod", "CHARACTER", "good");
        foreach (var (bad, why, expect) in new (PatchOp, string, string)[]
                 {
                     (Edit("999-Nowhere.mod", "CHARACTER"), "an edit of a missing record", "no such record"),
                     (Edit(Placeholder, "RACE"), "an edit naming the wrong type", "is a CHARACTER, not a RACE"),
                     (Add("10-KenshiRaces.mod", "RACE", "x"), "an add of a taken id", "the id is taken"),
                     (Add("600-Kenshi Ultimate Overhaul.mod", "NO_SUCH_TYPE", "x"), "an add of an unknown type", "unknown record type"),
                     (Add("600-Kenshi Ultimate Overhaul.mod", "CHARACTER", null), "an add with no name", "needs a name"),
                     (good, "a second op of the same record", "a second op"),
                     (new PatchOp("move", Placeholder, "CHARACTER", null, null, null, null, null, null, null, null), "an unknown op", "needs op, id and type"),
                     (Edit(Placeholder, "CHARACTER", new() { ["race"] = [new("10-KenshiRaces.mod", [1, 2, 3, 4])] }), "a reference with four values", "a bad reference"),
                 })
        {
            var d = new FakeData(Full());
            var res = PatchApplier.Apply(patch with { Ops = [good, bad] }, d);
            Check(!res.On && res.Reason == PatchReason.BadTarget && res.Detail.Contains(expect) && d.Edits.Count == 0 && d.Added.Count == 0 && res.Problem,
                $"{why} after a good op: nothing applied ({res.Detail})");
        }

        var adds = new FakeData(Full());
        r = PatchApplier.Apply(patch with { Ops = [Add("600-Kenshi Ultimate Overhaul.mod", "CHARACTER", "Far-walker")] }, adds);
        Check(r.On && adds.Added.SequenceEqual(["600-Kenshi Ultimate Overhaul.mod CHARACTER Far-walker"]), "an add of a new id of ours");

        Console.WriteLine("-- off for other reasons");
        Check(PatchApplier.Apply(patch with { Format = "kuo-races/9" }, full).Reason == PatchReason.BadFormat, "an unknown format: off");
        Check(PatchApplier.Apply(patch with { Enabled = false }, full) is { On: false, Reason: PatchReason.Disabled, Problem: false }, "disabled by design: off, not a problem");
        Check(PatchApplier.Apply(patch with { Contract = null }, full).Reason == PatchReason.BadFormat, "no contract: off");
        Check(PatchApplier.Apply(null, full).Reason == PatchReason.BadFormat, "no patch: off");
        var throwing = new FakeData(Full()) { ThrowOnType = true };
        var ft = PatchApplier.Apply(patch, throwing);
        Check(!ft.On && ft.Reason == PatchReason.Fault && throwing.Edits.Count == 0, "a throw inside: caught, off, nothing applied");

        Console.WriteLine("-- reading the file");
        const string text = """
            {"format": "kuo-races/1", "digest": "x", "enabled": true, "races": ["leoma"],
             "kenshi_races": {"id": "kenshi.races", "version": "0.10.4", "workshop": "3845645473", "file": "KenshiRaces.mod"},
             "contract": {"requires": [{"id": "10-KenshiRaces.mod", "type": "RACE"}]},
             "ops": [{"op": "edit", "id": "500-Kenshi Ultimate Overhaul.mod", "type": "CHARACTER", "fn": {"mesh": "a.mesh"},
                      "refs": {"race": [{"target": "10-KenshiRaces.mod", "v": [100]}]}, "remove": {"race": ["17-gamedata.quack"]}}],
             "something new": 1}
            """;
        var read = RacePatch.Read(text);
        Check(read.KenshiRaces?.Version == "0.10.4" && read.Contract?.Requires?.Count == 1 && read.Races?[0] == "leoma", "snake_case keys read");
        var op = read.Ops![0];
        Check(op.Fn?["mesh"] == "a.mesh" && op.Refs?["race"][0].V?.SequenceEqual([100]) == true && op.Remove?["race"][0] == "17-gamedata.quack",
            "an op's fn, refs (v) and remove read");
        var fr = new FakeData(Full());
        Check(PatchApplier.Apply(read, fr).On && fr.Refs(Placeholder, "race").Last() == ("10-KenshiRaces.mod", 100, 0, 0), "a short v list is padded with zeros");
        var rn = new FakeData(Full());
        Check(PatchApplier.Apply(read with { Ops = [read.Ops![0] with { Name = "Tidewater Cloister" }] }, rn).On && rn.Renamed.GetValueOrDefault(Placeholder) == "Tidewater Cloister"
              && rn.Added.Count == 0, "an edit with a name renames the record (R4)");

        string real = Environment.GetEnvironmentVariable("KUO_RACES") ?? Path.Combine(AppContext.BaseDirectory, RaceLayer.FileName);
        if (File.Exists(real))
        {
            var p = RacePatch.Read(File.ReadAllText(real));
            var req = p.Contract?.Requires ?? [];
            Check(p.Format == RacePatch.ExpectedFormat && req.Count > 0, $"the overhaul's {RaceLayer.FileName}: {req.Count} contract records, {p.Ops?.Count} ops, Kenshi Races {p.KenshiRaces?.Version}");
            var loaded = req.ToDictionary(x => x.Id, x => x.Type);
            foreach (var o in p.Ops ?? []) if (o.Op == "edit") loaded[o.Id!] = o.Type!;      // the game's and the mods' records the patch edits
            var fd = new FakeData(new(loaded));
            var on = PatchApplier.Apply(p, fd);
            Check(on.On && on.Changes == (p.Ops?.Count ?? 0), $"  with its records loaded: {(on.On ? "on" : "off")}, {on.Detail}");
            int nAdds = (p.Ops ?? []).Count(o => o.Op == "add");
            Check(fd.Added.Count == nAdds && (p.Ops ?? []).All(o => Enum.TryParse<FcsRecordType>(FcsNames.ToMember(o.Type!), out _)),
                $"  {nAdds} records added, every op's type a record type of the game");
            // the game's and the other mods' records are optional edits; KUO's own (R4: the peoples' houses, faction, head) are not: they come
            // with the same .mod as this patch, so a game without one is another KUO version and the patch must not half-apply
            var own = (p.Ops ?? []).Where(o => o.Op == "edit" && !o.Optional).ToList();
            var withoutBase = new FakeData(req.ToDictionary(x => x.Id, x => x.Type));
            foreach (var o in own) withoutBase.Types[o.Id!] = o.Type!;
            var wb = PatchApplier.Apply(p, withoutBase);
            int nOpt = (p.Ops ?? []).Count(o => o.Op == "edit" && o.Optional);
            Check(wb.On && wb.Changes == nAdds + own.Count && (nOpt == 0 || wb.Detail.Contains($"{nOpt} skipped")) &&
                  own.All(o => o.Id!.EndsWith("-Kenshi Ultimate Overhaul.mod", StringComparison.Ordinal)),
                $"  a game without the records of the game and the mods it edits: on, {nAdds} adds and KUO's {own.Count} own edits, {nOpt} edits skipped");
            var noOwn = new FakeData(req.ToDictionary(x => x.Id, x => x.Type));
            Check(own.Count == 0 || PatchApplier.Apply(p, noOwn) is { On: false, Problem: true },
                "  a game without KUO's own edited records (another KUO version): off, a problem, nothing applied");
            int renames = (p.Ops ?? []).Count(o => o.Op == "edit" && !string.IsNullOrEmpty(o.Name));
            Check(fd.Renamed.Count == renames, $"  {renames} records renamed (the peoples' houses)");
            Check(PatchApplier.Apply(p, new FakeData([])).Reason == PatchReason.Absent, "  without them: Kenshi Races is not loaded");
            Check(req.All(x => x.Type.All(ch => ch is >= 'A' and <= 'Z' or '_') && Enum.TryParse<FcsRecordType>(FcsNames.ToMember(x.Type), out _)),
                "  every contract type is a record type of the game");
            Check(!req.Any(x => x.Id is "26-KenshiRaces.mod" or "28-KenshiRaces.mod" or "36-KenshiRaces.mod"), "  no record of Tiefling, Batfolk or Wolfkin (owner rule)");
        }
        else Check(false, $"the overhaul's {RaceLayer.FileName} next to the check ({real})");

        Console.WriteLine("-- FCS type names");
        var members = Enum.GetNames<FcsRecordType>();
        Check(members.All(m => FcsNames.ToMember(FcsNames.ToFcs(m)) == m), $"every FcsRecordType member ({members.Length}) round-trips through its FCS name");
        Check(FcsNames.ToFcs("RaceGroup") == "RACE_GROUP" && FcsNames.ToFcs("AnimationFile") == "ANIMATION_FILE" && FcsNames.ToFcs("NewGameStartoff") == "NEW_GAME_STARTOFF"
              && FcsNames.ToFcs("DialogAction") == "DIALOG_ACTION" && FcsNames.ToMember("COMBAT_TECHNIQUE") == "CombatTechnique", "the names the plan uses");

        string gestures = Environment.GetEnvironmentVariable("KUO_GESTURES") ?? Path.Combine(AppContext.BaseDirectory, KuoRaces.Gestures.GestureFile.FileName);
        GestureChecks.Run(Check, gestures);
        ClipResolverChecks.Run(Check, gestures);

        // (KUO 3.1.0) the gestures' settings page is the KUO Kenshi Races add-on's own (GestureOptions), as the game builds it
        Console.WriteLine("-- the add-on's settings page");
        var opts = KuoRaces.Gestures.GestureOptions.Live;
        Meitou.Modding.ModSettingsGroup? group = null;
        try
        {
            var ctor = typeof(Meitou.Modding.ModSettingsGroup).GetConstructor(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                [typeof(string), typeof(string), typeof(object)]);
            group = (Meitou.Modding.ModSettingsGroup?)ctor?.Invoke(["KuoKenshiRaces", "KUO Kenshi Races", opts]);
        }
        catch (System.Reflection.TargetInvocationException e) { Check(false, $"the engine refuses the add-on's settings: {e.InnerException?.Message}"); }
        Check(group is not null, "the engine builds the add-on's settings group from GestureOptions");
        if (group is not null)
        {
            Check(group.Settings.Select(x => x.Key).SequenceEqual(["GestureFrequency", "GestureDancing", "GestureSeated", "GestureBow", "GestureDrill",
                "GestureEvents", "GestureFlavour", "GestureYourPeople"]), $"  its settings: {string.Join(", ", group.Settings.Select(x => x.Key))}");
            var f = group.Settings.FirstOrDefault(x => x.Key == "GestureFrequency");
            Check(f is not null && f.Options.SequenceEqual(["Off", "Rare", "Normal", "Lively"]) && (string?)f.Get() == "Normal", "  how often: Off, Rare, Normal, Lively; Normal by default");
            Check(group.Settings.Skip(1).All(x => x.Get() is true), "  every switch on by default");
        }
        opts.GestureFrequency = "Lively"; opts.GestureBow = false; opts.GestureDrill = false; opts.GestureYourPeople = false;
        Check(KuoRaces.Gestures.GestureSettings.Live is { Frequency: "Lively", Bow: false, Drill: false, YourPeople: false }, "  a change on the page reaches GestureSettings");
        opts.GestureFrequency = "Normal"; opts.GestureBow = true; opts.GestureDrill = true; opts.GestureYourPeople = true;

        Console.WriteLine(failed == 0 ? $"races and gestures: all {passed} passed" : $"races and gestures: {failed} FAILED, {passed} passed");
        return failed == 0 ? 0 : 1;
    }
}

sealed class FakeData(Dictionary<string, string> types) : IDataEdits
{
    public Dictionary<string, string> Types { get; } = types;
    public bool ThrowOnType { get; init; }
    public readonly List<(string Id, string List, string Target, int V0, int V1, int V2)> Edits = [];
    public readonly List<string> Added = [];
    public readonly Dictionary<string, string> Renamed = [];

    public string? TypeOf(string id) => ThrowOnType ? throw new InvalidOperationException("boom") : Types.GetValueOrDefault(id);
    // as the game's ModDataEdits: any FcsRecordType (R5 adds NEW_GAME_STARTOFF records: the peoples' starts)
    public bool KnowsType(string type) => Enum.TryParse<FcsRecordType>(FcsNames.ToMember(type), ignoreCase: false, out var t) && Enum.IsDefined(t);

    public IRecordEdit Add(string id, string type, string name)
    {
        Added.Add($"{id} {type} {name}");
        return new FakeEdit(this, id);
    }

    public IRecordEdit Edit(string id) => new FakeEdit(this, id);

    public IEnumerable<(string, int, int, int)> Refs(string id, string list) =>
        Edits.Where(e => e.Id == id && e.List == list).Select(e => (e.Target, e.V0, e.V1, e.V2));

    sealed class FakeEdit(FakeData d, string id) : IRecordEdit
    {
        public void Bool(string key, bool value) { }
        public void Int(string key, int value) { }
        public void Float(string key, float value) { }
        public void String(string key, string value) { }
        public void Filename(string key, string value) { }
        public void Rename(string name) => d.Renamed[id] = name;

        public void References(string list, IReadOnlyList<(string Target, int V0, int V1, int V2)> entries)
        {
            foreach (var e in entries) d.Edits.Add((id, list, e.Target, e.V0, e.V1, e.V2));
        }
    }
}
