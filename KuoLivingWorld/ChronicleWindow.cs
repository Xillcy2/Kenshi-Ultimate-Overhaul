using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;

namespace KuoLivingWorld;

/// <summary>Whether the chronicle is open; shared by every interface the game makes (the chronicle key and the F10 row flip it).</summary>
static class ChronicleState
{
    internal static volatile bool Open;
}

/// <summary>
/// C4's panel: the always-on chronicle box (HudLayout) and the big window it opens (Full), drawn every frame from the chronicle's published views
/// (immutable copies the tick swaps in; nothing here touches the world). The big window's pages: the news, the powers (who holds how many towns),
/// the towns, the wars, the career.
/// </summary>
sealed class ChronicleWindow : IUiExtension
{
    public string Id => "KuoLivingWorld";

    public void Register(UiRegistration r) => new ChronicleView(r).Register();
}

sealed class ChronicleView(UiRegistration r)
{
    static readonly Vector4 Ink = new(0.93f, 0.89f, 0.80f, 1), Muted = new(0.66f, 0.62f, 0.54f, 1), Accent = new(0.90f, 0.72f, 0.45f, 1),
        WarnInk = new(1.0f, 0.52f, 0.40f, 1), NewsInk = new(1.0f, 0.86f, 0.34f, 1), Town = new(0.75f, 0.82f, 0.95f, 1), WarInk = new(0.95f, 0.62f, 0.48f, 1), CareerInk = new(0.86f, 0.80f, 0.55f, 1);
    static readonly Vector4 WindowBg = new(0.075f, 0.066f, 0.058f, 0.96f), HeaderBg = new(0.17f, 0.12f, 0.08f, 1), Line = new(0.32f, 0.25f, 0.17f, 1),
        ButtonBg = new(0.27f, 0.19f, 0.12f, 1), ButtonHover = new(0.42f, 0.29f, 0.17f, 1), ButtonDown = new(0.18f, 0.12f, 0.08f, 1),
        TabOn = new(0.50f, 0.34f, 0.18f, 1), TabOnHover = new(0.57f, 0.39f, 0.21f, 1);

    const int Rows = 15;
    readonly Dictionary<string, string> styles = new(StringComparer.Ordinal);
    string? actClose, actTab, actPage, actServe, actFull, actFold, actHudTab, actHudPage, actHideWarning;
    // (1.2.0) the Career page's sections and acts
    string? actCareerTab, actCall, actRecruit, actArm, actAid, actAlly, actCallRecruiter, actCancelRecruiter, actSortie;
    int tab, page, hudPage, careerTab;
    static readonly string[] CareerTabsFive = ["Service", "Call an assault", "War chest", "Alliances", "Earning merit", "Other powers"];
    // (3.10.0) with musters or ambushes in the facts (the normal KUO's), a sixth: Field orders, before Earning merit
    static readonly string[] CareerTabsSix = ["Service", "Call an assault", "War chest", "Alliances", "Field orders", "Earning merit", "Other powers"];
    static bool FieldOrdersShown => KuoLivingWorldMod.Facts?.File is { } f && (f.Muster is not null || f.Sortie is not null);
    static string[] CareerTabs => FieldOrdersShown ? CareerTabsSix : CareerTabsFive;
    /// <summary>The section a Career tab shows: 4 Field orders, 5 Earning merit (without Field orders, the fifth tab is Earning merit).</summary>
    static int Section(int tab) => !FieldOrdersShown && tab >= 4 ? tab + 1 : tab;
    // the box's last model and what it was built from: rebuilt only when the views, the box's state, the screen or the text measurer change
    HudInput? lastInput;
    HudModel? lastModel;
    int lastGeneration = -1;
    int ids;

    public void Register()
    {
        actFull = r.RegisterAction("full", _ =>
        {
            tab = HudLayout.FullPage[Math.Clamp(UiState.Tab, 0, HudLayout.FullPage.Length - 1)];
            page = 0;
            ChronicleState.Open = true;
        });
        actFold = r.RegisterAction("fold", _ => { UiState.Folded = !UiState.Folded; UiState.Save(); });
        actHideWarning = r.RegisterAction("hide-datawarning", _ => DataCheck.Hidden = true);
        actHudTab = r.RegisterAction("hudtab", a => { UiState.Tab = Math.Clamp(Int(a.Argument), 0, HudLayout.Tabs.Length - 1); hudPage = 0; UiState.Save(); });
        actHudPage = r.RegisterAction("hudpage", a => hudPage = Math.Max(0, hudPage + Int(a.Argument)));
        actClose = r.RegisterAction("close", _ => ChronicleState.Open = false);
        actTab = r.RegisterAction("tab", a => { tab = Int(a.Argument); page = 0; });
        actPage = r.RegisterAction("page", a => page = Math.Max(0, page + Int(a.Argument)));
        // (Phase 10) the Career page's buttons: the choice goes to the tick as a command (the window never touches the world)
        actServe = r.RegisterAction("serve", a =>
        {
            if (KuoLivingWorldMod.Context is { } c) c.Enqueue(new ServeCommand(a.Argument) { Tick = c.Tick });
        });
        actCareerTab = r.RegisterAction("careertab", a => { careerTab = Math.Clamp(Int(a.Argument), 0, CareerTabs.Length - 1); page = 0; });
        actCallRecruiter = r.RegisterAction("call-recruiter", _ => Send(t => new CallRecruiterCommand(false) { Tick = t }));
        actCancelRecruiter = r.RegisterAction("cancel-recruiter", _ => Send(t => new CallRecruiterCommand(true) { Tick = t }));
        actCall = r.RegisterAction("call", a => Send(t => new CallAssaultCommand(a.Argument) { Tick = t }));
        actRecruit = r.RegisterAction("recruit", a => Send(t => new RecruitCommand(Int(a.Argument)) { Tick = t }));
        actArm = r.RegisterAction("arm", _ => Send(t => new ArmCommand { Tick = t }));
        actAid = r.RegisterAction("aidpower", a => { var p = (a.Argument ?? "").Split('|'); if (p.Length == 2) Send(t => new AidPowerCommand(p[0], Int(p[1])) { Tick = t }); });
        actAlly = r.RegisterAction("ally", a => Send(t => new AllianceCommand(a.Argument) { Tick = t }));
        actSortie = r.RegisterAction("sortie", a => Send(t => new SortieCommand(a.Argument) { Tick = t }));
        r.Contribute(UiSlots.Overlay, Build);
    }

    static void Send(Func<long, SimCommand> make)
    {
        if (KuoLivingWorldMod.Context is { } c) c.Enqueue(make(c.Tick));
    }

    static int Int(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;

    /// <summary>
    /// A style for a role at a size (and a text colour), registered once. The game takes a style's name only in ASCII letters, digits, '.', '-'
    /// and '_' (UiHost.ValidateName) and throws otherwise, which leaves the box and the window out of every frame. So the name holds the colour
    /// as hex bytes, never as the PC's number text: 1.0.0 to 1.5.1 wrote "0.93" in the PC's own format, a decimal comma ("0,93", German, French,
    /// Russian, Polish, Brazilian...) was refused and the chronicle never drew there, whatever its key or corner (player report 2026-11-23).
    /// </summary>
    string Style(string role, float s, Vector4? colour = null)
    {
        string name = string.Create(CultureInfo.InvariantCulture,
            $"{role}-{(int)MathF.Round(s * 20)}-{(colour is { } c ? $"{Byte(c.X):x2}{Byte(c.Y):x2}{Byte(c.Z):x2}" : "")}");
        if (styles.TryGetValue(name, out var key)) return key;
        var pad = new UiInsets(8 * s, 0, 6 * s, 0);
        var inset = new UiInsets(HudLayout.Inset * s, 0, HudLayout.Inset * s, 0);
        UiStyle style = role switch
        {
            "window" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Plate, Background = WindowBg },
            "header" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Header, Background = HeaderBg },
            "line" => new() { Background = Line },
            "title" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Title, Text = Ink, TextScale = 1.3f * s, TextPadding = pad },
            "text" => new() { Text = colour ?? Ink, TextScale = 0.88f * s, TextPadding = pad },
            "muted" => new() { Text = Muted, TextScale = 0.82f * s, TextPadding = pad },
            "section" => new() { Text = Accent, TextScale = 1.0f * s, TextPadding = pad },
            "button" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Button, Background = ButtonBg, Hover = ButtonHover, Active = ButtonDown, Text = Ink, TextScale = 0.9f * s, TextAlign = "Center VCenter" },
            "tabOn" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Selected, Background = TabOn, Hover = TabOnHover, Active = ButtonDown, Text = Ink, TextScale = 0.9f * s, TextAlign = "Center VCenter" },
            // the chronicle box
            "box" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Plate, Background = WindowBg with { W = 0.88f } },
            "hudhead" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Title, Text = Ink, TextScale = HudLayout.HeadScale * s, TextPadding = inset },
            "hudtext" => new() { Text = colour ?? Ink, TextScale = HudLayout.TextScale * s, TextPadding = inset },
            "hudmuted" => new() { Text = Muted, TextScale = HudLayout.TextScale * s, TextPadding = inset },
            "hudsection" => new() { Text = Accent, TextScale = HudLayout.TextScale * s, TextPadding = inset },
            "hudbutton" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Button, Background = ButtonBg, Hover = ButtonHover, Active = ButtonDown, Text = Ink, TextScale = HudLayout.TextScale * s, TextAlign = "Center VCenter" },
            "hudtabOn" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Selected, Background = TabOn, Hover = TabOnHover, Active = ButtonDown, Text = Ink, TextScale = HudLayout.TextScale * s, TextAlign = "Center VCenter" },
            _ => new(),
        };
        key = r.RegisterStyle(name, style);
        styles[name] = key;
        return key;
    }

    /// <summary>A colour channel (0..1) as a byte, 0..255.</summary>
    static int Byte(float v) => (int)MathF.Round(Math.Clamp(float.IsFinite(v) ? v : 0, 0, 1) * 255);

    UiNode Node(float x, float y, float w, float h, string style, UiNodeKind kind = UiNodeKind.Panel, string text = "", string? action = null, string argument = "") =>
        new(r.Key($"n{ids++}"), kind)
        {
            Placement = new UiPlacement(Math.Max(0, w), Math.Max(0, h), x, y), Style = style, Text = text, Action = action ?? "", Argument = argument,
            Pickable = kind == UiNodeKind.Button,
        };

    UiNode Build(UiFrameContext ctx)
    {
        ids = 0;
        var screen = ctx.Viewport;
        var root = new UiNode(r.Key("root")) { Pickable = false };
        if (KuoLivingWorldMod.Facts is null) return root;
        float s = HudLayout.Scale(screen.Height);
        // (3.1.1) a mod list that does not fit KUO (DataCheck): pinned at the top of the screen until the player closes it this session
        if (DataCheck.Warnings.Count > 0 && !DataCheck.Hidden) root.Children.Add(DataWarning(screen, s, TextWrap.For(screen.Width, screen.Height)));
        if (Options.Live.Button != "hidden" && !UiState.Hidden && PoliticsSystem.Current is { } sys)
        {
            var input = new HudInput(sys.Chronicle.Published, sys.WarView, KuoLivingWorldMod.Facts.File.Nations, UiState.Tab, hudPage, UiState.Folded,
                screen.Width, screen.Height, Options.Live.Button, Options.Live.EventsShown, Options.Live.TabLines);
            var wrap = TextWrap.For(screen.Width, screen.Height);
            if (lastModel is null || lastGeneration != TextWrap.Generation || !input.Equals(lastInput))
            {
                lastModel = HudLayout.Build(input, wrap);
                lastInput = input;
                lastGeneration = TextWrap.Generation;
            }
            hudPage = lastModel.Page;
            root.Children.Add(Box(lastModel, s));
        }
        if (ChronicleState.Open) root.Children.Add(Window(ctx, screen, s));
        return root;
    }

    /// <summary>The box: one pickable panel (clicks on it never reach the world) holding the model's items.</summary>
    UiNode Box(HudModel m, float s)
    {
        var box = new UiNode(r.Key("box")) { Placement = new UiPlacement(m.W, m.H, m.X, m.Y), Style = Style("box", s), Pickable = true };
        foreach (var it in m.Items)
        {
            (string role, UiNodeKind kind) = it.Role switch
            {
                HudRole.Header => ("header", UiNodeKind.Panel),
                HudRole.Line => ("line", UiNodeKind.Panel),
                HudRole.HeadText => ("hudhead", UiNodeKind.Label),
                HudRole.Muted => ("hudmuted", UiNodeKind.Label),
                HudRole.Section => ("hudsection", UiNodeKind.Label),
                HudRole.Button => ("hudbutton", UiNodeKind.Button),
                HudRole.TabOn => ("hudtabOn", UiNodeKind.Button),
                _ => ("hudtext", UiNodeKind.Label),
            };
            string? action = it.Action switch
            {
                HudLayout.ActFull => actFull, HudLayout.ActFold => actFold, HudLayout.ActTab => actHudTab, HudLayout.ActPage => actHudPage, _ => null,
            };
            box.Children.Add(Node(it.X, it.Y, it.W, it.H, Style(role, s, it.Colour), kind, it.Text, action, it.Argument));
        }
        return box;
    }

    /// <summary>(3.1.1) The mod-list warnings (<see cref="DataCheck"/>) in a panel at the top centre of the screen, with a button that hides it
    /// for the session. Game messages roll away in seconds; this stays until the player has read it.</summary>
    UiNode DataWarning(UiRect screen, float s, WrapFn wrap)
    {
        float w = Math.Min(820 * s, screen.Width - 40 * s), pad = 10 * s, close = 30 * s, scale = HudLayout.TextScale * s;
        var lines = new List<string>();
        float lineH = wrap("Ag", w, scale).LineHeight;
        foreach (string warning in DataCheck.Warnings) lines.AddRange(wrap(warning, w - 2 * pad - close, scale).Lines);
        float h = lines.Count * lineH + 2 * pad;
        var panel = new UiNode(r.Key("datawarning")) { Placement = new UiPlacement(w, h, (screen.Width - w) / 2, 48 * s), Style = Style("box", s), Pickable = true };
        for (int i = 0; i < lines.Count; i++)
            panel.Children.Add(Node(pad, pad + i * lineH, w - 2 * pad - close, lineH, Style("hudtext", s, WarnInk), UiNodeKind.Label, lines[i]));
        panel.Children.Add(Node(w - close, 4 * s, close - 6 * s, 22 * s, Style("hudbutton", s), UiNodeKind.Button, "X", actHideWarning));
        return panel;
    }

    UiNode Window(UiFrameContext ctx, UiRect screen, float s)
    {
        var v = PoliticsSystem.Current?.Chronicle.Published ?? ChronicleViewData.Empty;
        float w = Math.Min(900 * s, screen.Width - 40 * s), h = Math.Min(620 * s, screen.Height - 80 * s);
        float x = (screen.Width - w) / 2, y = (screen.Height - h) / 2;
        // A pickable panel under the window swallows clicks, so they do not reach the world.
        var win = new UiNode(r.Key("window")) { Placement = new UiPlacement(w, h, x, y), Style = Style("window", s), Pickable = true };
        float row = 26 * s;
        win.Children.Add(Node(0, 0, w, 40 * s, Style("header", s)));
        win.Children.Add(Node(0, 0, w - 50 * s, 40 * s, Style("title", s), UiNodeKind.Label, $"Chronicle of the Wasteland  -  day {v.Day}, {v.Hour:00}:00"));
        win.Children.Add(Node(w - 44 * s, 6 * s, 36 * s, 28 * s, Style("button", s), UiNodeKind.Button, "X", actClose));
        string[] tabs = ["News", "Powers", "Towns", "Wars", "Career"];
        float tw = 120 * s;
        for (int i = 0; i < tabs.Length; i++)
            win.Children.Add(Node(10 * s + i * (tw + 6 * s), 48 * s, tw, 28 * s, Style(i == tab ? "tabOn" : "button", s), UiNodeKind.Button, tabs[i], actTab,
                i.ToString(CultureInfo.InvariantCulture)));
        win.Children.Add(Node(10 * s, 82 * s, w - 20 * s, 1 * s, Style("line", s)));
        var wv = PoliticsSystem.Current?.WarView ?? WarViewData.Empty;
        careerTab = Math.Clamp(careerTab, 0, CareerTabs.Length - 1);
        // Match the label scale and subtract both the outer margins and the style's text insets.
        float textScale = 0.88f * s;
        float available = Math.Max(1, w - 34 * s - 2);
        Vector2 Measure(string text) => ctx.Measure(text, TextWrap.Font, textScale);
        var metrics = tab == 0 ? Measure("AgMW中") : default;
        if (tab == 0) row = Math.Max(row, MathF.Ceiling(metrics.Y) + 2 * s);
        var lines = tab switch { 1 => PowersLines(v), 2 => TownLines(v), 3 => WarLines(wv), 4 => CareerLines(wv, Section(careerTab)), _ => NewsLines(v, available, textScale, metrics, Measure) };
        int rowsShown = tab == 4 ? Rows - 1 : Rows;
        if (tab == 0) rowsShown = NewsRows(h, row, s);
        int pages = Math.Max(1, (lines.Count + rowsShown - 1) / rowsShown);
        page = Math.Min(page, pages - 1);
        float top = 90 * s;
        if (tab == 4)
        {
            // (1.2.0) the Career page's sections
            float cw = Math.Min(170 * s, (w - 20 * s) / CareerTabs.Length - 6 * s);
            for (int i = 0; i < CareerTabs.Length; i++)
                win.Children.Add(Node(10 * s + i * (cw + 6 * s), top, cw, 26 * s, Style(i == careerTab ? "tabOn" : "button", s), UiNodeKind.Button, CareerTabs[i],
                    actCareerTab, i.ToString(CultureInfo.InvariantCulture)));
            top += 32 * s;
            if (careerTab == 0 && PoliticsSystem.Current?.RecruiterStatus is { } status)
            {
                bool active = status.Length != 0;
                win.Children.Add(Node(10 * s, top, 150 * s, 26 * s, Style("button", s), UiNodeKind.Button,
                    active ? "Cancel Recruiter" : "Call Recruiter", active ? actCancelRecruiter : actCallRecruiter));
                if (active) win.Children.Add(Node(170 * s, top, w - 180 * s, 26 * s, Style("text", s), UiNodeKind.Label, status));
                top += 32 * s;
            }
        }
        foreach (var (text, colour, style) in lines.Skip(page * rowsShown).Take(rowsShown))
        {
            win.Children.Add(Node(10 * s, top, w - 20 * s, row, Style(style, s, colour), UiNodeKind.Label, text));
            top += row;
        }
        if (lines.Count == 0) win.Children.Add(Node(10 * s, top, w - 20 * s, row, Style("muted", s), UiNodeKind.Label, "Nothing yet."));
        if (tab == 4 && careerTab > 0 && page == 0) top = CareerActs(win, wv.Hand, top, w, h, row, s);
        if (tab == 4 && careerTab == 0 && KuoLivingWorldMod.Facts is { } facts)
        {
            // one row per nation: its regard for you and a Serve button (Leave for the one you serve); (Task 5.3) none for a nation that has not risen
            top += 6 * s;
            foreach (var n in facts.File.Nations)
            {
                if ((n.RaidsOnly || wv.Unrisen.Contains(n.Key)) && wv.Served != n.Key) continue;     // (Task 7.2, review R1 M-3) the one you serve keeps its Leave button
                if (top > h - 80 * s) break;
                var m = wv.Merit.FirstOrDefault(x => x.Nation == n.Key);
                bool serving = wv.Served == n.Key;
                win.Children.Add(Node(10 * s, top, w - 150 * s, row, Style("text", s, MapLayer.Hex(n.Colour)), UiNodeKind.Label,
                    $"{n.Name}:  {m.Merit} merit{(m.Rank is { Length: > 0 } rk ? $", {rk}" : "")}{(serving ? "  (you serve them)" : "")}"));
                win.Children.Add(Node(w - 130 * s, top + 1 * s, 120 * s, row - 2 * s, Style("button", s), UiNodeKind.Button, serving ? "Leave" : "Serve",
                    actServe, serving ? "" : n.Key));
                top += row;
            }
        }
        float by = h - 40 * s;
        win.Children.Add(Node(10 * s, by, 100 * s, 28 * s, Style("button", s), UiNodeKind.Button, "< Newer", actPage, "-1"));
        win.Children.Add(Node(116 * s, by, 100 * s, 28 * s, Style("button", s), UiNodeKind.Button, "Older >", actPage, "1"));
        string number = $"page {page + 1} of {pages}";
        string footer = $"{number}  -  {v.Leaders} leaders watched, {v.Sites.Count} towns, {v.Clocks} ruins waiting for settlers";
        if (ctx.Measure(footer, TextWrap.Font, 0.82f * s).X > w - 248 * s) footer = number;
        win.Children.Add(Node(224 * s, by, w - 234 * s, 28 * s, Style("muted", s), UiNodeKind.Label, footer));
        return win;
    }

    internal static Vector4 ColourOf(NewsKind kind) => kind == NewsKind.Note ? Ink : NewsInk;

    internal static int NewsRows(float height, float row, float scale) =>
        Math.Clamp((int)((height - 134 * scale) / row), 1, Rows);

    // Keep only the current log. Reuse measured reports across frames and new publications.
    readonly Dictionary<NewsItem, List<string>> newsCache = new();
    (float Width, float Scale, Vector2 Metrics, string Culture) newsKey;

    internal List<(string, Vector4?, string)> NewsLines(ChronicleViewData v, float width, float scale,
        Vector2 metrics, Func<string, Vector2> measure)
    {
        var key = (width, scale, metrics, CultureInfo.CurrentCulture.Name);
        if (key != newsKey || newsCache.Count > v.News.Count * 2) newsCache.Clear();
        newsKey = key;
        var list = new List<(string, Vector4?, string)>();
        for (int i = v.News.Count - 1; i >= 0; i--)
        {
            var n = v.News[i];
            if (!newsCache.TryGetValue(n, out var lines))
            {
                float Width(string text) => metrics.X > 0 ? measure(text).X : text.Length * scale * 16 * 0.55f;
                lines = FitLines($"Day {n.Day}, {n.Hour:00}:00   {n.Text}", width, Width);
                newsCache[n] = lines;
            }
            foreach (string line in lines) list.Add((line, ColourOf(n.Kind), "text"));
        }
        return list;
    }

    // Break at whitespace where possible. Unlike an ellipsis, a hard break retains the rest
    // of long names and unspaced translations. Never cut a combined character in two.
    static List<string> FitLines(string text, float width, Func<string, float> measure)
    {
        var result = new List<string>();
        foreach (var paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string rest = paragraph;
            while (rest.Length > 0 && measure(rest) > width)
            {
                var starts = StringInfo.ParseCombiningCharacters(rest);
                int lo = 1, hi = starts.Length;
                while (lo < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (measure(rest[..starts[mid]]) <= width) lo = mid + 1;
                    else hi = mid;
                }
                int end = starts.Length == 1 ? rest.Length : starts[Math.Max(1, lo - 1)];
                int space = rest.LastIndexOf(' ', Math.Min(end, rest.Length - 1));
                if (space > 0) end = space;
                result.Add(rest[..end].TrimEnd());
                rest = rest[end..].TrimStart();
            }
            if (rest.Length > 0 || paragraph.Length == 0) result.Add(rest);
        }
        return result;
    }

    static List<(string, Vector4?, string)> WarLines(WarViewData v)
    {
        var list = new List<(string, Vector4?, string)> { ($"The wars ({v.Won} assaults have taken a town, {v.Lost} have failed):", null, "section") };
        foreach (var line in v.Wars) list.Add((line, line.StartsWith("  ", StringComparison.Ordinal) ? Muted : WarInk, "text"));
        if (v.Wars.Count == 0) list.Add(("No wars in this world.", null, "muted"));
        return list;
    }

    static List<(string, Vector4?, string)> CareerLines(WarViewData v, int section)
    {
        var h = v.Hand;
        var list = new List<(string, Vector4?, string)>();
        void Text(string head, string text)
        {
            list.Add((head, null, "section"));
            foreach (var line in Wrap(text, 112)) list.Add((line, CareerInk, "text"));
        }
        switch (section)
        {
            case 1: Text("Call an assault:", h.Call); break;
            case 2: Text("Recruits and arms:", h.Chest); break;
            case 3: Text("Alliances:", h.Allies); break;
            case 4:
                // (3.10.0) musters and the ambushes the player lays
                if (v.Field.Muster.Length > 0) Text("Musters:", v.Field.Muster);
                if (v.Field.Sortie.Length > 0) Text("Ambushes:", v.Field.Sortie);
                break;
            case 6: Text("Other powers:", h.Friends); break;      // (3.23.0)
            case 5:
                // (3.2.0) every way to earn merit, from the facts (never changed after the load) and the live settings
                list.Add(("Earning merit:", null, "section"));
                if (KuoLivingWorldMod.Facts is { } facts)
                    // (3.10.0) wrapped: the musters' and ambushes' lines are longer than the window (its labels do not wrap)
                    foreach (var line in Career.HowLines(facts.File, Options.Live, facts.EconomyFactor))
                        foreach (var part in Wrap(line, 112)) list.Add((part, CareerInk, "text"));
                break;
            default:
                list.Add(("Your career:", null, "section"));
                foreach (var line in v.Career) list.Add((line, CareerInk, "text"));
                list.Add(("Nations (Earning merit, above, lists the ways to earn it):", null, "section"));
                break;
        }
        return list;
    }

    /// <summary>(1.2.0) The acts of a Career section, one row each: a button (or a line saying why it cannot be done).</summary>
    float CareerActs(UiNode win, HandView hand, float top, float w, float h, float row, float s)
    {
        top += 6 * s;
        var rows = new List<(string Label, string? Action, string Argument)>();
        if (careerTab == 1) rows.AddRange(hand.Targets.Select(t => ($"Call: {t.Label}", actCall, t.Town)));
        else if (careerTab == 2)
        {
            rows.AddRange(hand.Offers.Select(o => (o.Label, actRecruit, o.Men.ToString(CultureInfo.InvariantCulture))));
            if (hand.Arms.Length > 0) rows.Add((hand.Arms, actArm, ""));
        }
        else if (careerTab == 3) rows.AddRange(hand.Partners.Select(p => (p.Label, p.Label.StartsWith("Ally:", StringComparison.Ordinal) ? actAlly : null, p.Partner)));
        else if (Section(careerTab) == 6)      // (3.23.0) a friendly power without room is a line, not a button
            rows.AddRange((hand.FriendOffers ?? []).Select(f => (f.Label, f.Men > 0 ? actAid : null, $"{f.Nation}|{f.Men}")));
        else if (Section(careerTab) == 4 && PoliticsSystem.Current?.WarView.Field is { } field)
        {
            // (3.10.0) Field orders: the towns to lie in wait near, or call the ambush off
            rows.AddRange(field.Targets.Select(t => (t.Label, actSortie, t.Town)));
            if (field.CanCallOff) rows.Add(("Call off the ambush", actSortie, ""));
        }
        foreach (var (label, action, argument) in rows)
        {
            if (top > h - 80 * s) break;
            if (action is null) win.Children.Add(Node(10 * s, top, w - 20 * s, row, Style("muted", s), UiNodeKind.Label, label));
            else win.Children.Add(Node(10 * s, top + 1 * s, Math.Min(w - 20 * s, (Section(careerTab) == 6 ? 880 : 620) * s), row - 2 * s, Style("button", s), UiNodeKind.Button, label, action, argument));
            top += row;
        }
        return top;
    }

    /// <summary>A long line cut at spaces into lines of at most about <paramref name="width"/> characters (the window's labels do not wrap).</summary>
    internal static IEnumerable<string> Wrap(string text, int width)
    {
        var line = new System.Text.StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) yield return line.ToString();
    }

    static List<(string, Vector4?, string)> PowersLines(ChronicleViewData v)
    {
        var list = new List<(string, Vector4?, string)> { ("Towns held now (ruins not counted):", null, "section") };
        foreach (var (f, n) in v.Powers) list.Add(($"{f}:  {n} town{(n == 1 ? "" : "s")}", MapLayer.ColourOf(f), "text"));
        return list;
    }

    static List<(string, Vector4?, string)> TownLines(ChronicleViewData v)
    {
        var facts = KuoLivingWorldMod.Facts!;
        var list = new List<(string, Vector4?, string)>();
        var recovering = v.Sites.Where(x => x.RecoveryDays.HasValue)
            .OrderBy(x => x.RecoveryDays).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        if (recovering.Count > 0)
        {
            list.Add(("Settlers expected if conditions hold:", null, "section"));
            foreach (var x in recovering)
            {
                int days = x.RecoveryDays.GetValueOrDefault();
                string when = days == 0 ? "due at the next political update" : $"about {days} day{(days == 1 ? "" : "s")}";
                list.Add(($"{x.Name}: {when}", Town, "text"));
            }
        }
        var unseen = v.Sites.Where(x => x.Faction != x.SeenFaction || x.Condition != x.SeenCondition).OrderBy(x => x.Name, StringComparer.Ordinal).ToList();
        if (unseen.Count > 0)
        {
            list.Add(("Changed since you last saw them:", null, "section"));
            foreach (var x in unseen) list.Add(($"{x.Name}:  {MapLayer.Describe(facts, x.Faction, x.Condition)} (you saw it {MapLayer.Describe(facts, x.SeenFaction, x.SeenCondition)})", Town, "text"));
        }
        list.Add(("Every town:", null, "section"));
        foreach (var x in v.Sites.OrderBy(x => x.Name, StringComparer.Ordinal))
            list.Add(($"{x.Name}:  {MapLayer.Describe(facts, x.Faction, x.Condition)}, since day {x.Since}", MapLayer.ColourOf(facts.FactionName(x.Faction)), "text"));
        return list;
    }
}
