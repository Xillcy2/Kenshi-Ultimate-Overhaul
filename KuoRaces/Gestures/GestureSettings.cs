namespace KuoRaces.Gestures;

/// <summary>
/// The gestures' settings. A mod has one settings group (engine: AddSettings once per mod); since KUO 3.1.0 the gestures' page is the
/// KUO Kenshi Races add-on's (<see cref="GestureOptions"/>, which forwards to <see cref="Live"/>). The page sets Live on the interface's
/// thread; the tick reads the copy the serial step takes (<see cref="Take"/>). Without the page the defaults below play.
/// </summary>
public sealed class GestureSettings
{
    public static readonly string[] Frequencies = ["Off", "Rare", "Normal", "Lively"];

    /// <summary>How often people gesture: Off, Rare, Normal or Lively.</summary>
    public string Frequency { get; set; } = "Normal";

    /// <summary>Bar patrons may dance at night.</summary>
    public bool Dancing { get; set; } = true;

    /// <summary>Seated bar patrons drink, cross their arms, doze.</summary>
    public bool Seated { get; set; } = true;

    /// <summary>Shopkeepers bow to a player character who comes close.</summary>
    public bool Bow { get; set; } = true;

    /// <summary>R6: soldiers drill at dawn, a squad together.</summary>
    public bool Drill { get; set; } = true;

    /// <summary>R6: cheers and war cries: the winners of a fight, victors in a stormed town, an army about to march, a recruit's bow.</summary>
    public bool Events { get; set; } = true;

    /// <summary>R6: the peoples' own ways (the Sunmane Pride, the Rook Court, the Tidebound).</summary>
    public bool Flavour { get; set; } = true;

    /// <summary>R6: "Gesture: ..." rows in the right-click menu of your selected characters.</summary>
    public bool YourPeople { get; set; } = true;

    public GestureSettings Copy() => (GestureSettings)MemberwiseClone();

    /// <summary>Whether a design's setting name ("dancing", "seated") is on.</summary>
    public bool Allows(string? setting) => setting switch
    {
        null => true,
        "dancing" => Dancing,
        "seated" => Seated,
        _ => false,
    };

    public static GestureSettings Live { get; } = new();
    static GestureSettings snapshot = new();
    public static GestureSettings Snapshot => snapshot;
    public static void Take() => snapshot = Live.Copy();
}
