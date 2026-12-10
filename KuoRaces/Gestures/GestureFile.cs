using System.Text.Json;

namespace KuoRaces.Gestures;

/// <summary>The gestures file `kuo.py gestures` writes (source/code/kuo-gestures.json, format kuo-gestures/1; toolchain/kuo/gestures.py).
/// <see cref="Test"/> is never in a released file (the generator does not write it; the release check compares the shipped file with the
/// generated one): a live or determinism run stages a copy with it.</summary>
public sealed record GestureFile(
    string? Format, string? Digest, KenshiRacesInfo? KenshiRaces, string? AnimationFile, GestureRules? Rules,
    Dictionary<string, float>? Frequency, IReadOnlyList<ContextSpec>? Contexts, Dictionary<string, ClipSpec>? Clips, TestSpec? Test,
    DrillSpec? Drill = null, IReadOnlyList<EventSpec>? Events = null, IReadOnlyList<FlavourSpec>? Flavours = null, IReadOnlyList<VerbSpec>? Verbs = null)
{
    public const string ExpectedFormat = "kuo-gestures/2";
    public const string FileName = "kuo-gestures.json";

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static GestureFile Read(string text) => JsonSerializer.Deserialize<GestureFile>(text, Json)
        ?? throw new InvalidDataException("empty gestures file");
}

public sealed record GestureRules(
    float BeatSeconds, float CooldownSeconds, float MinPlaySeconds, float MaxShare, float PlaceMetres, float MovingSpeed, float BowMetres,
    float BowCooldownSeconds, IReadOnlyList<string>? SeatPoses);

public sealed record ContextSpec(string Key, string? Label, float Chance, string? Setting, string? Bow, IReadOnlyList<ContextClip>? Clips);

public sealed record ContextClip(string Name, float Weight, int[]? Hours, string? Setting);

/// <summary>R6: soldiers drill at dawn, a squad together (plan kuo-races-R6-plan.md §1).</summary>
public sealed record DrillSpec(int[]? Hours, float Chance, int MinSquad, float PlaySeconds, float CooldownHours, IReadOnlyList<ContextClip>? Clips);

/// <summary>R6: a moment of the world (key: fight_won, town_taken, march, recruit) and who plays what in it.</summary>
public sealed record EventSpec(string Key, string? Label, float RadiusMetres, float WindowSeconds, float Share, IReadOnlyList<ContextClip>? Clips);

/// <summary>R6: a people's own clips, added to its members' picks in the contexts named (factions matched by the FACTION record's name).</summary>
public sealed record FlavourSpec(string Key, string? Label, IReadOnlyList<string>? FactionNames, IReadOnlyList<string>? Contexts,
    IReadOnlyList<ContextClip>? Clips);

/// <summary>R6: a row of the right-click menu of one of the player's selected characters.</summary>
public sealed record VerbSpec(string Key, string Caption, string Clip);

public sealed record ClipSpec(string Technique, string Anim, float Seconds);

/// <summary>Test only (a staged copy): a status line every <see cref="LogEverySeconds"/> game seconds with the source's cost,
/// <see cref="ChanceScale"/> times every chance, and <see cref="VanillaClips"/>: ANIMATION records of the base game played instead of
/// Kenshi Races' techniques when those are not loaded (meitou-tools mod-check runs no data phase).</summary>
/// R6: <see cref="OrderVerb"/>, once <see cref="OrderAfterSeconds"/> game seconds have passed, orders the player's characters that gesture, as
/// the right-click row does (a live test cannot hold the right button, which the game's menu needs).
public sealed record TestSpec(float LogEverySeconds, float ChanceScale, IReadOnlyList<string>? VanillaClips, string? OrderVerb = null,
    float OrderAfterSeconds = 0);
