using System.Collections;
using System.Reflection;
using System.Runtime.Loader;

namespace KuoMyFaction;

/// <summary>Everything KuoMyFaction touches inside KUO goes through here, by name, so a KUO build that differs fails soft:
/// <see cref="Init"/> lists whatever is missing and the feature switches itself off instead of throwing.</summary>
internal static class Bridge {
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    public static Assembly Klw;
    public static Type Facts, FactsFile, NationFact, ConquestFact, TownFact, RowFact, WarFact, AllianceFact, PoliticsSystem, ChronicleView, WarHold, Career, RealmApi;
    public static MethodInfo FactsFrom, TabHandler, ViewNode, ViewStyle, CareerServe, CareerEarn;
    public static FieldInfo ViewTab, ViewActTab;
    public static readonly List<string> Missing = new();
    // 0.2.0, optional: a KUO build without them only switches off what needs them (see Optional)
    public static Type Chronicle, WorldGame, NewsKind;
    public static MethodInfo ChronicleTell, ChronicleHoldingNow, GameDefenders, GameUnique, GameSetMarker, GameSiteLoaded;
    public static FieldInfo ViewReg;
    public static readonly List<string> Optional = new();

    static Type T(string name) { var t = Klw.GetType("KuoLivingWorld." + name, false); if (t == null) Missing.Add("type " + name); return t; }
    static MethodInfo M(Type t, string name, params Type[] args) {
        if (t == null) return null;
        var m = args.Length == 0 ? t.GetMethod(name, All) : t.GetMethod(name, All, null, args, null);
        if (m == null) Missing.Add($"method {t.Name}.{name}"); return m;
    }
    static FieldInfo F(Type t, string name) { var f = t?.GetField(name, All); if (f == null && t != null) Missing.Add($"field {t.Name}.{name}"); return f; }

    /// <summary>The Chronicle's tab action is a compiler-named lambda (its name changes between KUO builds), so it is found by what it does:
    /// <c>tab = Int(context.Argument); page = 0</c>. Matched on the IL's opening instructions and the Int / tab metadata tokens.</summary>
    static MethodInfo FindTabHandler() {
        var intM = ChronicleView.GetMethod("Int", All); var tab = ChronicleView.GetField("tab", All);
        if (intM == null || tab == null) { Missing.Add("ChronicleView.Int / field tab"); return null; }
        int intTok = intM.MetadataToken, tabTok = tab.MetadataToken; var hits = new List<MethodInfo>();
        foreach (var m in ChronicleView.GetMethods(All)) {
            var ps = m.GetParameters(); if (m.IsStatic || ps.Length != 1 || ps[0].ParameterType.Name != "UiActionContext") continue;
            byte[] il; try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch { continue; }
            if (il == null || il.Length < 17) continue;
            // ldarg.0; ldarg.1; callvirt get_Argument; call Int; stfld tab
            if (il[0] == 0x02 && il[1] == 0x03 && il[2] == 0x6F && il[7] == 0x28 && BitConverter.ToInt32(il, 8) == intTok && il[12] == 0x7D && BitConverter.ToInt32(il, 13) == tabTok) hits.Add(m);
        }
        if (hits.Count == 1) return hits[0];
        Missing.Add(hits.Count == 0 ? "the Chronicle's tab action handler (no method sets tab from the action argument)" : $"the Chronicle's tab action handler (ambiguous: {hits.Count} candidates)"); return null;
    }

    public static bool Init(Assembly provided = null) {
        Klw = provided ?? AssemblyLoadContext.All.SelectMany(c => c.Assemblies).FirstOrDefault(a => a.GetName().Name == "KuoLivingWorld");
        if (Klw == null) { Missing.Add("assembly KuoLivingWorld not loaded"); return false; }
        Facts = T("Facts"); FactsFile = T("FactsFile"); NationFact = T("NationFact"); ConquestFact = T("ConquestFact"); TownFact = T("TownFact");
        RowFact = T("RowFact"); WarFact = T("WarFact"); AllianceFact = T("AllianceFact"); PoliticsSystem = T("PoliticsSystem"); ChronicleView = T("ChronicleView"); WarHold = T("WarHold"); Career = T("Career");
        if (Missing.Count > 0) return false;
        FactsFrom = M(Facts, "From", FactsFile, typeof(Func<string, bool>));
        TabHandler = FindTabHandler();
        ViewNode = M(ChronicleView, "Node", typeof(float), typeof(float), typeof(float), typeof(float), typeof(string), typeof(Meitou.Game.Ui.UiNodeKind), typeof(string), typeof(string), typeof(string));
        ViewStyle = M(ChronicleView, "Style");
        ViewTab = F(ChronicleView, "tab"); ViewActTab = F(ChronicleView, "actTab");
        CareerServe = M(Career, "Serve"); CareerEarn = M(Career, "Earn");
        foreach (var n in new[] { "File", "Career" }) if (Facts.GetProperty("File", All) == null) Missing.Add("Facts.File");
        if (PoliticsSystem.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Length == 0) Missing.Add("PoliticsSystem instance constructor");
        if (PoliticsSystem.GetField("Current", All) == null && PoliticsSystem.GetProperty("Current", All) == null) Missing.Add("PoliticsSystem.Current");
        var wg = T("WorldGame");
        if (wg != null && wg.GetProperty("PlayerFaction", All) == null && wg.GetField("PlayerFaction", All) == null) Missing.Add("WorldGame.PlayerFaction");
        foreach (var f in new[] { "population", "game", "Career" }) if (PoliticsSystem.GetField(f, All) == null && PoliticsSystem.GetProperty(f, All) == null) Missing.Add("PoliticsSystem." + f);
        if (Career.GetMethod("RankIn", All, null, new[] { typeof(string) }, null) == null) Missing.Add("Career.RankIn(string)");
        // KUO 3.8.0: the player's power's rules (founding, tribute, peace, a rising power) are KUO's own, asked through its RealmApi
        RealmApi = T("RealmApi");
        if (RealmApi != null)
            foreach (var n in RealmMembers) if (RealmApi.GetMember(n, All).Length == 0) Missing.Add("RealmApi." + n);
        InitOptional(wg);
        return Missing.Count == 0;
    }

    /// <summary>What the player-driven conquest (<see cref="Conquest"/>) and the custom-name text box use. Missing pieces go to <see cref="Optional"/>
    /// and only switch those parts off.</summary>
    static void InitOptional(Type wg) {
        Optional.Clear();
        MethodInfo O(Type t, string name, params Type[] args) {
            if (t == null) return null;
            var m = args.Length == 0 ? t.GetMethod(name, All) : t.GetMethod(name, All, null, args, null);
            if (m == null) Optional.Add($"method {t.Name}.{name}"); return m;
        }
        WorldGame = wg; Chronicle = Klw.GetType("KuoLivingWorld.Chronicle", false); NewsKind = Klw.GetType("KuoLivingWorld.NewsKind", false);
        if (Chronicle == null) Optional.Add("type Chronicle"); if (NewsKind == null) Optional.Add("type NewsKind"); if (WorldGame == null) Optional.Add("type WorldGame");
        var ip = Klw.GetType("KuoLivingWorld.IPolitics", false);
        ChronicleTell = NewsKind == null ? null : O(Chronicle, "Tell", NewsKind, typeof(string), typeof(int));
        ChronicleHoldingNow = ip == null ? null : O(Chronicle, "HoldingNow", ip, typeof(int));
        GameDefenders = O(WorldGame, "DefendersStanding", typeof(int), typeof(string));
        GameUnique = O(WorldGame, "Unique", typeof(string));
        GameSetMarker = O(WorldGame, "SetMarker", typeof(string), typeof(bool));
        GameSiteLoaded = O(WorldGame, "SiteLoaded", typeof(int));
        foreach (var p in new[] { "ConquestsOfTown", "NationOfFaction", "NeutralOfFaction" }) if (Facts.GetProperty(p, All) == null) Optional.Add("Facts." + p);
        if (PoliticsSystem.GetField("Chronicle", All) == null && PoliticsSystem.GetProperty("Chronicle", All) == null) Optional.Add("PoliticsSystem.Chronicle");
        // the registration the Chronicle builds its node ids with: the custom-name box needs an id that stays the same from frame to frame
        ViewReg = ChronicleView.GetFields(All).FirstOrDefault(f => f.FieldType.Name == "UiRegistration");
        if (ViewReg == null) Optional.Add("ChronicleView's UiRegistration field");
    }

    static readonly string[] RealmMembers = { "Ready", "Rules", "WarsOn", "CareerOn", "ByStrength", "RisingPowerOn", "WarIntensity", "EconomyFactor", "Charter",
        "Reparations", "Served", "Rank", "RankName", "RankNameAt", "RealmTowns", "RealmHeld", "FiefCount", "Day", "Money", "Pay", "Defence", "Roll", "Strength", "StrengthLine",
        "PeaceAnswer", "RisingNeighbours", "GiveTown", "Givable", "GiveHome", "BreakAway", "NationName", "LeadFaction", "NationOfFaction", "Betray" };

    /// <summary>A member of KUO's <c>RealmApi</c> (KUO 3.8.0): a property when no arguments are given and one exists, else the method with that many
    /// parameters.</summary>
    public static object Realm(string name, params object[] args) {
        if (args.Length == 0 && RealmApi.GetProperty(name, All) is { } p) return p.GetValue(null);
        var m = RealmApi.GetMethods(All).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == args.Length) ?? throw new MissingMethodException("RealmApi", name);
        return m.Invoke(null, args);
    }
    public static T Realm<T>(string name, params object[] args) => (T)Realm(name, args);
    /// <summary>A number of KUO's realm rules (war.toml [realm]).</summary>
    public static T Rule<T>(string name) => (T)Convert.ChangeType(Get(Realm("Rules"), name), typeof(T), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Reads a KUO <c>IReadOnlyDictionary&lt;string, T&gt;</c> whose T is internal to KUO.</summary>
    public static object Lookup(object dict, string key) {
        if (dict == null || key == null) return null;
        var m = dict.GetType().GetMethod("TryGetValue"); var args = new object[] { key, null };
        return m != null && (bool)m.Invoke(dict, args) ? args[1] : null;
    }
    /// <summary>KUO's <c>(byte State, bool Player)</c> unique-character state; 0 means dead (a conquest marker that is "dead" = the town is taken).</summary>
    public static int UniqueState(object game, string id) {
        var t = GameUnique.Invoke(game, new object[] { id }); return Convert.ToInt32(t.GetType().GetField("Item1").GetValue(t));
    }

    public static object Get(object o, string prop) {
        var p = o.GetType().GetProperty(prop, All); if (p != null) return p.GetValue(o);
        var f = o.GetType().GetField(prop, All); if (f != null) return f.GetValue(o);
        throw new MissingMemberException(o.GetType().Name, prop);
    }
    public static void Set(object o, string prop, object v) {
        var p = o.GetType().GetProperty(prop, All); if (p != null) { p.SetValue(o, v); return; }
        var f = o.GetType().GetField(prop, All) ?? throw new MissingMemberException(o.GetType().Name, prop); f.SetValue(o, v);
    }
    public static object Clone(object o) => o.GetType().GetMethod("<Clone>$", All).Invoke(o, null);
    public static object New(Type t) => Activator.CreateInstance(t, true);
    public static IList ListOf(Type elem, IEnumerable items, params object[] extra) {
        var l = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elem));
        if (items != null) foreach (var i in items) l.Add(i);
        foreach (var e in extra) l.Add(e); return l;
    }
    public static object Static(Type t, string name) {
        var f = t.GetField(name, All); if (f != null) return f.GetValue(null);
        var p = t.GetProperty(name, All); return p?.GetValue(null);
    }
}
