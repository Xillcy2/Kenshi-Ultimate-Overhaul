using System.Text.Json;

namespace KuoRaces;

/// <summary>The race patch `kuo.py races` writes (source/code/kuo-races.json, format kuo-races/1; plan §9 and toolchain/kuo/races.py).</summary>
public sealed record RacePatch(
    string? Format, string? Digest, bool Enabled, KenshiRacesInfo? KenshiRaces, IReadOnlyList<string>? Races, Contract? Contract,
    IReadOnlyList<PatchOp>? Ops)
{
    public const string ExpectedFormat = "kuo-races/1";

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static RacePatch Read(string text) => JsonSerializer.Deserialize<RacePatch>(text, Json)
        ?? throw new InvalidDataException("empty race patch");
}

public sealed record KenshiRacesInfo(string? Id, string? Version, string? Workshop, string? File);

public sealed record Contract(IReadOnlyList<ContractRecord>? Requires);

public sealed record ContractRecord(string Id, string Type);

public sealed record RefEntry(string Target, int[]? V);

/// <summary>One operation: add a new record of ours or edit a loaded one (Type is the FCS type name, e.g. "CHARACTER", checked for an edit too).
/// Remove: reference entries to take out of a list (the data file's removal entry, every value int.MaxValue); Refs: entries to add.
/// Name: the new record's name (add), or a new name for the edited record (edit, R4).</summary>
public sealed record PatchOp(
    string? Op, string? Id, string? Type, string? Name,
    Dictionary<string, bool>? B, Dictionary<string, int>? I, Dictionary<string, float>? F,
    Dictionary<string, string>? S, Dictionary<string, string>? Fn,
    Dictionary<string, List<RefEntry>>? Refs, Dictionary<string, List<string>>? Remove)
{
    /// <summary>An edit that is skipped, not refused, when its record is not loaded (or is of another type): R3's edits of the game's and the
    /// mods' records, so a player whose mods lack one record still gets the rest of the race layer. Adds are never optional.</summary>
    public bool Optional { get; init; }
}
