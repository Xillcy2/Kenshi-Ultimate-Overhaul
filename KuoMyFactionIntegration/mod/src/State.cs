using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KuoMyFaction;

/// <summary>The player's faction choices. <see cref="Committed"/> is what the world runs on (saved with the game); <see cref="Draft"/> is what the tab is editing.</summary>
internal sealed class FactionChoices {
    public bool Founded { get; set; }
    public int NameIndex { get; set; }
    public string CustomName { get; set; } = "";
    public int Colour { get; set; } = Presets.DefaultPrimary;          // primary armour colour (and KUO's map colour)
    public int Colour2 { get; set; } = Presets.DefaultSecondary;       // secondary armour colour (0.4.0; saves without it get the default)
    public int Doctrine { get; set; } = 1;
    public int Patrol { get; set; }
    public int Caravan { get; set; }
    public List<string> Enemies { get; set; } = new() { "holy-nation" };
    // KUO 3.13.5: the race and gear of the people the power makes (Loadouts; 0 = as before, so saves without them change nothing)
    public int Race { get; set; }
    public int TownGear { get; set; }
    public int ArmyGear { get; set; }

    /// <summary>The typed name when it is usable (<see cref="Names.Problem"/> finds nothing wrong), else "" (nothing to found under yet).
    /// Since 0.3.0 the typed name is the only name; <see cref="NameIndex"/> is kept only so saves made under a preset name still load with it.</summary>
    public string DisplayName { get { var c = Names.Clean(CustomName); return c.Length > 0 && Names.Problem(c) == null ? c : ""; } }
    public bool NameOk => DisplayName.Length > 0;
    public string ShortName { get { var n = DisplayName; return n.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? n[4..] : n; } }
    public FactionChoices Copy() => new() { Founded = Founded, NameIndex = NameIndex, CustomName = CustomName, Colour = Colour, Colour2 = Colour2, Doctrine = Doctrine, Patrol = Patrol, Caravan = Caravan, Enemies = new(Enemies), Race = Race, TownGear = TownGear, ArmyGear = ArmyGear };
}

/// <summary>Rules for a typed faction name. The name ends up in KUO's Chronicle lines (MyGUI text, where '#' starts a colour code), in town names
/// ("Bantam Knoll (held by ...)"), patrol and caravan names and the game's own faction list, so only plain printable text is taken.</summary>
internal static class Names {
    public const int Max = 32, Min = 3;
    const string Punctuation = " -'.,&()!?:";
    /// <summary>Other names a power may not take (KUO's other powers; filled by <see cref="Injector"/>).</summary>
    public static Func<IEnumerable<string>> Taken = () => Enumerable.Empty<string>();

    /// <summary>Control characters and line breaks dropped, runs of spaces made one, trimmed, capped at <see cref="Max"/>.</summary>
    public static string Clean(string raw) {
        if (string.IsNullOrEmpty(raw)) return "";
        var sb = new StringBuilder(raw.Length); bool space = false;
        foreach (var ch in raw) {
            if (char.IsControl(ch)) continue;
            if (char.IsWhiteSpace(ch)) { if (sb.Length > 0) space = true; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(ch);
        }
        var s = sb.ToString(); return s.Length > Max ? s[..Max].TrimEnd() : s;
    }
    /// <summary>Caps what the text box hands over (the box itself also stops at <see cref="Max"/>); the rest of the checks run on <see cref="Clean"/>.</summary>
    public static string Cap(string raw) => raw == null ? "" : raw.Length > Max ? raw[..Max] : raw;

    /// <summary>Why a cleaned, non-empty name cannot be used, or null when it can.</summary>
    public static string Problem(string clean) {
        if (clean.Length < Min) return $"too short (at least {Min} characters)";
        foreach (var ch in clean) if (!(char.IsLetterOrDigit(ch) || Punctuation.IndexOf(ch) >= 0)) return $"'{ch}' is not allowed (letters, digits, spaces and - ' . , & ( ) ! ? : only)";
        if (!clean.Any(char.IsLetter)) return "needs at least one letter";
        if (string.Equals(clean, Ids.Unfounded, StringComparison.OrdinalIgnoreCase) || string.Equals(clean, "My Faction", StringComparison.OrdinalIgnoreCase)) return "reserved name";
        foreach (var t in Taken()) if (string.Equals(clean, t?.Trim(), StringComparison.OrdinalIgnoreCase)) return "another power already has this name";
        return null;
    }
    /// <summary>One short line for the tab: what the custom box will do on founding.</summary>
    public static string Status(string raw) {
        var c = Clean(raw);
        if (c.Length == 0) return $"Type your power's name (at least {Min} characters).";
        var p = Problem(c); return p == null ? $"Your power will be called \"{c}\"." : $"Not usable: {p}.";
    }
}

/// <summary>A town siege in progress (see <see cref="Conquest"/>). Game hours throughout.</summary>
internal sealed class SiegeState {
    public string Town { get; set; } = "";
    public string Holder { get; set; } = "";       // faction id holding the town when the siege began
    public double Started { get; set; }
    public double LastEval { get; set; }
    public double LastSeen { get; set; }           // last time enough of your people stood inside
    public double Progress { get; set; }           // hours held with the defenders broken
    public double LastNote { get; set; }
    public int Peak { get; set; }                  // most defenders seen standing during this siege
    public int Standing { get; set; }              // defenders standing at the last look
    public int Holders { get; set; }               // your people inside at the last look
    public bool Broken { get; set; }               // defenders down to the share: the clock runs
    // KUO 3.7.0 (absent in older saves: read as no rally and a living leader)
    public double RalliedAt { get; set; } = -1;    // when the defence last rallied (the clock waits SiegeRules.RallyGraceHours, then slips)
    public bool LeaderFallen { get; set; }          // the defenders' leader is dead, caged or carried off: the share is larger
    public int Allowed { get; set; }                // fighters that may still stand with the defence broken (at the last look)
    // KUO 3.16.0 (absent in older saves: a siege)
    public bool Settling { get; set; }              // a ruin being settled: no holder, begun from the tab
    public long Price { get; set; }                 // cats paid when it is settled (as told when it began)
    public double Hours => Settling ? SiegeRules.SettleHours : SiegeRules.HoldHours;
    public int Need { get; set; } = 1;              // KUO 3.8.0: the holding force needed inside (Conquest.HoldingForce)
}

internal sealed class TakenTown {
    public string Town { get; set; } = "";
    public string From { get; set; } = "";
    public int Day { get; set; }
    public double Hours { get; set; }
}

internal sealed class ConquestLog {
    public List<SiegeState> Sieges { get; set; } = new();
    public List<TakenTown> Taken { get; set; } = new();
}

internal static class Faction {
    public static FactionChoices Committed = new();
    public static FactionChoices Draft = new();
    public static ConquestLog Conquests = new();
    public static void Reset() { Committed = new(); Draft = new(); Conquests = new(); Realm.State = new(); }

    public static byte[] Serialise(FactionChoices c) => JsonSerializer.SerializeToUtf8Bytes(c);
    public static FactionChoices Deserialise(byte[] b) => Clamp(JsonSerializer.Deserialize<FactionChoices>(b) ?? new());
    static FactionChoices Clamp(FactionChoices c) {
        c.NameIndex = Math.Clamp(c.NameIndex, 0, LegacyNames.Length - 1); c.Colour = Math.Clamp(c.Colour, 0, Presets.Colours.Length - 1); c.Colour2 = Math.Clamp(c.Colour2, 0, Presets.Colours.Length - 1);
        c.Doctrine = Math.Clamp(c.Doctrine, 0, Presets.Doctrines.Length - 1); c.Patrol = Math.Clamp(c.Patrol, 0, Presets.PatrolStyles.Length - 1);
        c.Caravan = Math.Clamp(c.Caravan, 0, Presets.CaravanStyles.Length - 1); c.Race = Loadouts.Clamp(c.Race, Loadouts.Races.Length); c.TownGear = Loadouts.Clamp(c.TownGear, Loadouts.Gear.Length);
        c.ArmyGear = Loadouts.Clamp(c.ArmyGear, Loadouts.Gear.Length); c.Enemies ??= new(); c.CustomName = Names.Cap(c.CustomName ?? "");
        // a save from before 0.3.0 founded under a preset name holds only its index: that name becomes the typed one, so the power keeps it
        if (c.Founded && !c.NameOk) c.CustomName = LegacyNames[c.NameIndex];
        return c;
    }
    /// <summary>The preset names of 0.1.x/0.2.x, used only to load their saves; they are no longer offered.</summary>
    internal static readonly string[] LegacyNames = { "The Free Banner", "The Dust Compact", "The Iron Covenant", "The Crimson Accord", "The Wasteland Concord",
        "The Ashen Legion", "The Dawn Syndicate", "The Black Lantern Pact", "The Sunward Host", "The Ember Throne" };

    /// <summary>The save blob: <c>{"Format":3,"Choices":{...},"Conquests":{...},"Realm":{...}}</c> (KUO 3.8.0 added "Realm"; a blob without it reads it
    /// empty). 0.1.x saves hold the bare choices object; <see cref="ReadSave"/> takes both.</summary>
    public static byte[] WriteSave(FactionChoices c, ConquestLog log, RealmState realm = null) {
        var root = new JsonObject { ["Format"] = 3, ["Choices"] = JsonSerializer.SerializeToNode(c), ["Conquests"] = JsonSerializer.SerializeToNode(log ?? new()),
            ["Realm"] = JsonSerializer.SerializeToNode(realm ?? new()) };
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }
    public static (FactionChoices choices, ConquestLog log, RealmState realm) ReadSave(byte[] b) {
        if (b == null || b.Length == 0) return (new(), new(), new());
        var node = JsonNode.Parse(b);
        if (node is JsonObject o && o.ContainsKey("Choices")) {
            var c = Clamp(o["Choices"].Deserialize<FactionChoices>() ?? new());
            var log = o["Conquests"]?.Deserialize<ConquestLog>() ?? new(); log.Sieges ??= new(); log.Taken ??= new();
            var realm = o["Realm"]?.Deserialize<RealmState>() ?? new();
            realm.PeaceUntil ??= new(); realm.AskAfter ??= new(); realm.Warned ??= new(); realm.Path ??= "";
            return (c, log, realm);
        }
        return (Deserialise(b), new(), new());   // 0.1.x
    }
}
