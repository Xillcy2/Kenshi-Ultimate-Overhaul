using Meitou.Data;

namespace KuoMyFaction;

/// <summary>The faction's armour colours, written into its FCS colour record.
/// <para>How Kenshi/Meitou colour armour: a FACTION record (and optionally a CHARACTER record) has a <c>color</c> reference to a COLOR_DATA record
/// holding <c>color 1</c> and <c>color 2</c> (0xRRGGBB; the primary and secondary paint of dyeable armour). When a character is put together,
/// Meitou's <c>CharacterAssembly.Dye</c> stamps every dyeable item without a colour of its own with the scheme's record id
/// (<c>ItemColours.Scheme</c>: the character's own <c>color</c> first, else its faction's), and the renderer reads <c>color 1</c>/<c>color 2</c>
/// from that record whenever it builds the character's materials.</para>
/// <para>KuoMyFaction.mod gives the faction its own COLOR_DATA record (<see cref="Ids.ColourScheme"/>) and re-makes the soldier templates of its
/// army, bar squad and garrisons so their <c>color</c> points at it (tools/Gen.cs). This class writes the chosen colours into that record in the
/// game's loaded database, so every item stamped with it takes them.</para></summary>
internal static class FactionColours {
    public static int Rgb(string hex) => Convert.ToInt32(hex.TrimStart('#'), 16);
    public static int Primary(FactionChoices c) => Rgb(Presets.Colours[Math.Clamp(c.Colour, 0, Presets.Colours.Length - 1)].hex);
    public static int Secondary(FactionChoices c) => Rgb(Presets.Colours[Math.Clamp(c.Colour2, 0, Presets.Colours.Length - 1)].hex);

    static bool warned;
    /// <summary>Writes both colours into the faction's colour record in every loaded copy of the game database (the mod context's and the
    /// population's, which are normally the same object). Returns how many records were written.</summary>
    public static int Apply(FactionChoices c, params GameDatabase[] dbs) {
        int p = Primary(c), s = Secondary(c), n = 0;
        foreach (var db in dbs.Where(x => x != null).Distinct(ReferenceEqualityComparer.Instance).Cast<GameDatabase>()) {
            var r = db.Find(Ids.ColourScheme);
            if (r == null) continue;
            var ints = Ints(r); if (ints == null) continue;
            ints["color 1"] = p; ints["color 2"] = s; n++;     // only these two keys: changing one colour never touches the other
        }
        if (n == 0 && !warned) { warned = true; Injector.LogErr("KuoMyFaction: the faction's colour record (" + Ids.ColourScheme + ") is not in the game data; is KuoMyFaction.mod 0.4.0 enabled? Armour colours stay as they are."); }
        return n;
    }

    // GameRecord keeps its values in an IntTable dictionary that is not public; Ints is the read-only view of the same dictionary
    static readonly System.Reflection.PropertyInfo intTable = typeof(GameRecord).GetProperty("IntTable", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
    static IDictionary<string, int> Ints(GameRecord r) => intTable?.GetValue(r) as IDictionary<string, int> ?? r.Ints as IDictionary<string, int>;

    public static int Read(GameDatabase db, string key) => db?.Find(Ids.ColourScheme)?.GetInt(key, -1) ?? -1;
}
