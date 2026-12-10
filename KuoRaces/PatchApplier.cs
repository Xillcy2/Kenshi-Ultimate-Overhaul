namespace KuoRaces;

public enum PatchReason { Applied, Disabled, Absent, ContractChanged, BadFormat, BadTarget, Fault }

/// <summary>What the race layer did this session: on (the patch applied) or off, how many operations, why, and a line for the log.</summary>
public sealed record PatchResult(bool On, int Changes, PatchReason Reason, string Detail)
{
    /// <summary>Off for a reason the player should hear about (the patch or Kenshi Races is not what this KUO was made for).</summary>
    public bool Problem => Reason is PatchReason.ContractChanged or PatchReason.BadFormat or PatchReason.BadTarget or PatchReason.Fault;
}

/// <summary>
/// Applies the race patch all or nothing (plan D-6). First every check: the format, enabled, the contract's records loaded with their types (none
/// loaded: Kenshi Races is absent; some missing or of another type: Kenshi Races differs from the version the patch was made for), every
/// operation well formed, every edit's record loaded with the stated type, every add's id free and its type known, one operation per id. Only
/// then every operation, in the file's order. Never throws: a throw in the data phase leaves the whole mod (all of KUO's code) out for the
/// session (engine docs/modding.md "Data phase"). Run only copies values the checks covered, so it cannot fail half way on a checked op; a
/// later op kind that can fail is validated in <see cref="Validate"/>, never in <see cref="Run"/>.
/// </summary>
public static class PatchApplier
{
    static readonly HashSet<string> OpKinds = ["add", "edit"];

    public static PatchResult Apply(RacePatch? patch, IDataEdits data)
    {
        try
        {
            if (patch is null) return Off(PatchReason.BadFormat, "no patch");
            if (patch.Format != RacePatch.ExpectedFormat) return Off(PatchReason.BadFormat, $"format {patch.Format ?? "(none)"}, not {RacePatch.ExpectedFormat}");
            if (!patch.Enabled) return Off(PatchReason.Disabled, "off by design (races.toml)");

            var requires = patch.Contract?.Requires ?? [];
            if (requires.Count == 0) return Off(PatchReason.BadFormat, "the patch names no contract records");
            var missing = requires.Where(r => data.TypeOf(r.Id) != r.Type).ToList();
            string version = patch.KenshiRaces?.Version ?? "?";
            if (missing.All(r => data.TypeOf(r.Id) is null) && missing.Count == requires.Count)
                return Off(PatchReason.Absent, "Kenshi Races is not loaded");
            if (missing.Count > 0)
            {
                var first = missing[0];
                string seen = data.TypeOf(first.Id) is { } t ? $"a {t}" : "missing";
                return Off(PatchReason.ContractChanged,
                    $"Kenshi Races differs from {version} (the version this KUO was made for): {missing.Count} of {requires.Count} records " +
                    $"missing or of another type, first {first.Id} ({first.Type} expected, {seen})");
            }

            var ops = patch.Ops ?? [];
            var skip = new HashSet<int>();
            if (Validate(ops, data, skip) is { } bad) return Off(PatchReason.BadTarget, bad);

            var applied = ops.Where((_, n) => !skip.Contains(n)).ToList();
            foreach (var op in applied) Run(op, data);
            string kinds = applied.Count == 0 ? "" : " (" + string.Join(", ", applied.GroupBy(o => o.Type).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => $"{g.Key} {g.Count()}")) + ")";
            string skipped = skip.Count == 0 ? "" : $", {skip.Count} skipped (records not loaded)";
            return new PatchResult(true, applied.Count, PatchReason.Applied, $"{applied.Count} changes{kinds}{skipped}, patch {patch.Digest}, Kenshi Races {version}");
        }
        catch (Exception e)
        {
            return Off(PatchReason.Fault, $"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>The first reason an operation cannot run, or null when every one can; an optional edit whose record is not loaded goes in
    /// <paramref name="skip"/> instead.</summary>
    static string? Validate(IReadOnlyList<PatchOp> ops, IDataEdits data, HashSet<int> skip)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int n = 0; n < ops.Count; n++)
        {
            var op = ops[n];
            string where = $"op {n} ({op.Op} {op.Id})";
            if (op.Op is null || !OpKinds.Contains(op.Op) || string.IsNullOrEmpty(op.Id) || string.IsNullOrEmpty(op.Type)) return $"{where}: needs op, id and type";
            if (!seen.Add(op.Id)) return $"{where}: a second op of the same record";
            string? loaded = data.TypeOf(op.Id);
            if (op.Op == "edit" && loaded != op.Type)
            {
                if (op.Optional) { skip.Add(n); continue; }
                return loaded is null ? $"{where}: no such record" : $"{where}: the record is a {loaded}, not a {op.Type}";
            }
            if (op.Op == "add")
            {
                if (loaded is not null) return $"{where}: the id is taken (a {loaded})";
                if (!data.KnowsType(op.Type)) return $"{where}: unknown record type {op.Type}";
                if (string.IsNullOrEmpty(op.Name)) return $"{where}: an add needs a name";
            }

            foreach (var (list, entries) in op.Refs ?? [])
            foreach (var e in entries)
                if (string.IsNullOrEmpty(e.Target) || (e.V?.Length ?? 0) > 3) return $"{where}: a bad reference in {list}";
            foreach (var (list, targets) in op.Remove ?? [])
                if (targets.Any(string.IsNullOrEmpty)) return $"{where}: a bad removal in {list}";
        }

        return null;
    }

    static void Run(PatchOp op, IDataEdits data)
    {
        var r = op.Op == "add" ? data.Add(op.Id!, op.Type!, op.Name!) : data.Edit(op.Id!);
        if (op.Op == "edit" && !string.IsNullOrEmpty(op.Name)) r.Rename(op.Name);   // R4: a people's house gets its own name back
        foreach (var (k, v) in op.B ?? []) r.Bool(k, v);
        foreach (var (k, v) in op.I ?? []) r.Int(k, v);
        foreach (var (k, v) in op.F ?? []) r.Float(k, v);
        foreach (var (k, v) in op.S ?? []) r.String(k, v);
        foreach (var (k, v) in op.Fn ?? []) r.Filename(k, v);
        // removals first, then additions: a swap (Greenlander out, Leoma in) of one list never takes out the new entry
        foreach (var (list, targets) in op.Remove ?? [])
            r.References(list, [.. targets.Select(t => (t, int.MaxValue, int.MaxValue, int.MaxValue))]);
        foreach (var (list, entries) in op.Refs ?? [])
            r.References(list, [.. entries.Select(e => (e.Target, At(e.V, 0), At(e.V, 1), At(e.V, 2)))]);
    }

    static int At(int[]? v, int i) => v is not null && i < v.Length ? v[i] : 0;

    static PatchResult Off(PatchReason why, string detail) => new(false, 0, why, detail);
}
