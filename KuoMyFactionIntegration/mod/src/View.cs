using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Ui;

namespace KuoMyFaction;

/// <summary>The "My Faction" tab of the Chronicle window. It is drawn with the Chronicle's own node and style helpers, so it looks like the other tabs,
/// and its buttons go through the Chronicle's own tab action with an "mf:" argument that <see cref="TabPrefix"/> takes before KUO would read it as a number.</summary>
public static class View {
    const int MyTab = 5, ChromeChildren = 9;     // header, title, close, five tab buttons, separator
    static bool warned, seen;
    static void Warn(string what, Exception e) { if (warned) return; warned = true; Injector.LogErr($"KuoMyFaction: {what}: {e}"); }

    public static void WindowPostfix(object __instance, UiNode __result, UiRect screen, float s) {
        if (__result == null) return;
        try { Build(__instance, __result, screen, s); } catch (Exception e) { Warn("could not draw the My Faction tab", e); }
    }

    static void Build(object view, UiNode window, UiRect rect, float s) {
        var act = (string)Bridge.ViewActTab.GetValue(view); var tab = (int)Bridge.ViewTab.GetValue(view);
        string Style(string n) => (string)Bridge.ViewStyle.Invoke(view, new object[] { n, s, null });
        UiNode N(float x, float y, float w, float h, string style, UiNodeKind kind, string text, string action, string arg) =>
            (UiNode)Bridge.ViewNode.Invoke(view, new object[] { x, y, w, h, Style(style), kind, text, action, arg });

        float W = Math.Min(900f * s, rect.Width - 40f * s);                               // the window's own width, exactly as KUO computes it
        if (!seen) { seen = true; Diag.Write($"Chronicle window drawn: rect {rect.Width}x{rect.Height}, scale {s}, window width {W}, tab {tab}, ready {Injector.Ready}, status '{Injector.Status}'"); }
        float tx = (10 + 5 * 126) * s, tw = 120 * s, limit = W - 50 * s;                 // the close button sits at width - 44s
        if (tx + tw > limit) tw = limit - tx - 6 * s;
        if (tw < 60 * s) return;                                                         // no room for another tab: leave the window as KUO drew it
        var kids = window.Children;
        if (tab == MyTab && kids.Count > ChromeChildren) kids.RemoveRange(ChromeChildren, kids.Count - ChromeChildren);   // drop the News lines KUO drew for an unknown tab
        kids.Add(N(tx, 48 * s, tw, 28 * s, tab == MyTab ? "tabOn" : "button", UiNodeKind.Button, "My Faction", act, MyTab.ToString()));
        if (tab != MyTab) return;

        float lx0 = 20 * s, rh0 = 28 * s, gap0 = 6 * s;
        if (!Injector.Ready) {
            kids.Add(N(lx0, 96 * s, W - 40 * s, rh0, "text", UiNodeKind.Label, "My Faction is not available in this session.", null, ""));
            kids.Add(N(lx0, 96 * s + rh0 + gap0, W - 40 * s, rh0, "muted", UiNodeKind.Label, "Reason: " + Injector.Status, null, ""));
            kids.Add(N(lx0, 96 * s + 2 * (rh0 + gap0), W - 40 * s, rh0, "muted", UiNodeKind.Label, "KuoMyFaction " + Diag.Version + " writes KuoMyFaction.log in its mod folder; send me that file.", null, ""));
            return;
        }
        var d = Faction.Draft; var c = Faction.Committed;
        float lx = 20 * s, vx = 215 * s, vw = 260 * s, rh = 28 * s, gap = 6 * s, y = 96 * s;
        void Line(string text, string style = "text") { kids.Add(N(lx, y, W - 40 * s, rh, style, UiNodeKind.Label, text, null, "")); y += rh + gap; }
        void Row(string label, string value, string verb) { kids.Add(N(lx, y, 190 * s, rh, "muted", UiNodeKind.Label, label, null, "")); kids.Add(N(vx, y, vw, rh, "button", UiNodeKind.Button, value, act, "mf:" + verb)); y += rh + gap; }

        var rv = Realm.Shown;   // (KUO 3.8.0) built on the simulation's side
        Line(rv.Head.Length > 0 ? rv.Head : c.Founded ? $"You rule {c.DisplayName}." : "Found your own power.");
        foreach (var note in rv.Notes) Line(note, "muted");
        float top = y;
        kids.Add(N(lx, y, 190 * s, rh, "muted", UiNodeKind.Label, "Name (type here)", null, "")); kids.Add(NameBox(view, N(vx, y, vw, rh, "button", UiNodeKind.TextBox, d.CustomName, act, "mf:custom"), d.CustomName)); y += rh + gap;
        var nameState = Names.Status(d.CustomName); bool nameOk = d.NameOk;
        // (KUO 3.13.5) the name check only while the name is being changed: the row is needed for the race and gear choices
        if (!(c.Founded && nameOk && d.DisplayName == c.DisplayName)) { kids.Add(N(lx, y, vx + vw - lx, rh, nameOk ? "muted" : "text", UiNodeKind.Label, nameState, null, "")); y += rh + gap; }
        Swatches("Primary: " + Presets.Colours[d.Colour].label, d.Colour, "c1");
        Swatches("Secondary: " + Presets.Colours[d.Colour2].label, d.Colour2, "c2");
        // one row of colour swatches, each a button painted in its colour (its own registered style); the chosen one is marked
        void Swatches(string label, int chosen, string verb) {
            kids.Add(N(lx, y, 190 * s, rh, "muted", UiNodeKind.Label, label, null, ""));
            int n = Presets.Colours.Length; float step = vw / n, sw = step - 2 * s;
            for (int i = 0; i < n; i++) {
                var b = N(vx + i * step, y, sw, rh, "button", UiNodeKind.Button, i == chosen ? "X" : "", act, $"mf:{verb}:{i}");
                var st = SwatchStyle(view, i, i == chosen, s);
                kids.Add(st == null ? b : new UiNode(b.Id, UiNodeKind.Button) { Placement = b.Placement, Style = st, Text = b.Text, Action = b.Action, Argument = b.Argument, Pickable = true });
            }
            y += rh + gap;
        }
        Row("Army doctrine", Presets.Doctrines[d.Doctrine].label, "doctrine");
        if (d.Doctrine < rv.DoctrineTerms.Count) { kids.Add(N(lx, y, vx + vw - lx, rh, "muted", UiNodeKind.Label, rv.DoctrineTerms[d.Doctrine] + (rv.DoctrineWait.Length > 0 ? "; " + rv.DoctrineWait : ""), null, "")); y += rh + gap; }
        // two choices on one row: a label and two half-width buttons
        void Pair(string label, string a, string verbA, string b, string verbB) {
            float half = (vw - gap) / 2;
            kids.Add(N(lx, y, 190 * s, rh, "muted", UiNodeKind.Label, label, null, ""));
            kids.Add(N(vx, y, half, rh, "button", UiNodeKind.Button, a, act, "mf:" + verbA));
            kids.Add(N(vx + half + gap, y, half, rh, "button", UiNodeKind.Button, b, act, "mf:" + verbB)); y += rh + gap;
        }
        Pair("Patrols / caravans called", Presets.PatrolStyles[d.Patrol], "patrol", Presets.CaravanStyles[d.Caravan], "caravan");
        // (KUO 3.13.5) a player: "can I choose the race and equipment of my towns' guards and of my armies?" (Loadouts)
        Row("Your people are", Loadouts.RaceLabel(d.Race), "race");
        Pair("Gear: towns / armies", Loadouts.GearLabel(d.TownGear), "tgear", Loadouts.GearLabel(d.ArmyGear), "agear");

        // (KUO 3.8.0) not founded yet: the two ways in, with what each still needs, in place of the towns
        if (!c.Founded) {
            kids.Add(N(lx, y, vx + vw - lx, rh, rv.RiseOk ? "text" : "muted", UiNodeKind.Label, rv.RiseOk ? $"Rise: your outpost is your seat; the charter costs {rv.Charter} cats." : "Rise: " + (rv.RiseWhy.Length > 0 ? rv.RiseWhy : "an outpost of your own and a charter") + ".", null, "")); y += rh + gap;
            if (rv.BreakOk || rv.BreakFrom.Length > 0) { kids.Add(N(lx, y, vx + vw - lx, rh, rv.BreakOk ? "text" : "muted", UiNodeKind.Label, rv.BreakOk ? $"Break away from {rv.BreakFrom}: your towns come with you; they go to war with you." : "Break away: " + rv.BreakWhy + ".", null, "")); y += rh + gap; }
        }
        // towns to take in person, in the left column under the rows (the right one holds the war list)
        else if (Conquest.Available && Conquest.Offer is { } so) {   // (KUO 3.16.0) your people stand in a ruin: the button in place of the hint
            if (so.Why.Length > 0) kids.Add(N(lx, y, vx + vw - lx, rh, "muted", UiNodeKind.Label, so.Why, null, ""));
            else kids.Add(N(lx, y, vx + vw - lx, rh, "button", UiNodeKind.Button, so.Active ? $"Stop settling {so.Name}" : $"Settle the ruins of {so.Name} ({so.Price} cats, {SiegeRules.SettleHours:0} h)", act, (so.Active ? "mf:unsettle:" : "mf:settle:") + so.Town));
            y += rh + gap;
        }
        else { kids.Add(N(lx, y, vx + vw - lx, rh, "muted", UiNodeKind.Label, $"Take a town: be at war with its holder, break its fighters, hold it {SiegeRules.HoldHours:0} h", null, "")); y += rh + gap; }
        if (!c.Founded) { }
        else if (!Conquest.Available) { kids.Add(N(lx, y, vx + vw - lx, rh, "muted", UiNodeKind.Label, "Not available: " + Conquest.Unavailable, null, "")); y += rh + gap; }
        else {   // every KUO town can be taken (0.5.0): two summary lines, built by the simulation (Conquest.TabLines)
            var tl = Conquest.TabLines;
            var lines = tl.Count > 0 ? tl : new[] { c.Founded ? "Looking at the towns..." : "Found your power first.", $"{Injector.Towns.Count} towns can be taken." };
            foreach (var line in lines.Take(2)) { kids.Add(N(lx, y, vx + vw - lx, rh, "text", UiNodeKind.Label, line, null, "")); y += rh + gap; }
        }

        float x2 = vx + vw + 30 * s, y2 = top; kids.Add(N(x2, y2, vw, rh, "muted", UiNodeKind.Label, "At war with (click to switch)", null, "")); y2 += rh + gap;
        foreach (var (key, name) in Injector.OtherPowers()) {
            string note = rv.WarNotes.TryGetValue(key, out var wn) ? " (" + wn + ")" : "";
            kids.Add(N(x2, y2, vw, rh, "button", UiNodeKind.Button, (d.Enemies.Contains(key) ? "[x] " : "[ ] ") + name + note, act, "mf:war:" + key)); y2 += rh + gap;
        }
        // (KUO 3.8.0) peace refused while you hold their towns: buy it, or hand the towns back
        foreach (var o in rv.Offers.Take(2)) {
            kids.Add(N(x2, y2, vw, rh, "button", UiNodeKind.Button, $"Buy peace: {o.Name} ({o.Price} cats)", act, "mf:pay:" + o.Nation)); y2 += rh + gap;
            kids.Add(N(x2, y2, vw, rh, "button", UiNodeKind.Button, $"Hand back {o.Towns} {(o.Towns == 1 ? "town" : "towns")} to {o.Name}", act, "mf:back:" + o.Nation)); y2 += rh + gap;
        }
        // (KUO 3.18.0) a town of yours whose own people have no town left: give it back to them
        foreach (var gift in rv.Gifts.Take(2)) {
            kids.Add(N(x2, y2, vw, rh, "button", UiNodeKind.Button, $"Give {gift.Name} to {Realm.Lower(gift.NationName)}", act, "mf:give:" + gift.Town)); y2 += rh + gap;
        }
        if (rv.Frozen) { kids.Add(N(x2, y2, vw, rh, "button", UiNodeKind.Button, $"Rule {c.DisplayName} again", act, "mf:return")); y2 += rh + gap; }

        y = Math.Max(y, y2) + gap;
        string confirm = !nameOk ? (Names.Clean(d.CustomName).Length == 0 ? "Type a name first" : "Fix the name first") : c.Founded ? "Apply changes" : $"Rise: found {d.DisplayName}";
        if (!c.Founded && nameOk && rv.BreakOk) {
            float half = (vx + vw - lx - gap) / 2;
            kids.Add(N(lx, y, half, rh * 1.2f, "tabOn", UiNodeKind.Button, confirm, act, "mf:confirm"));
            kids.Add(N(lx + half + gap, y, half, rh * 1.2f, "tabOn", UiNodeKind.Button, $"Break away as {d.DisplayName}", act, "mf:break"));
        } else kids.Add(N(lx, y, vx + vw - lx, rh * 1.2f, "tabOn", UiNodeKind.Button, confirm, act, "mf:confirm"));
        y += rh * 1.2f + gap;
        kids.Add(N(lx, y, W - 40 * s, rh, "muted", UiNodeKind.Label, Notice ?? (c.Founded ? "Untick a war to ask for peace. A town turns when you leave its area. Race and gear: new people only." : "Your faction stands at 100 with yours. Its towns are its income (Career)."), null, ""));
    }

    /// <summary>A note under the confirm button (why a click did nothing); cleared by the next edit.</summary>
    internal static string Notice;

    static readonly Dictionary<string, string> swatchStyles = new();
    static object swatchReg;
    /// <summary>A button style painted in palette colour <paramref name="i"/>, registered through the Chronicle's own registration (as KUO's own
    /// <c>Style</c> does), the mark ink chosen to stand out on it. Null without the registration: the swatch then keeps the plain button look.</summary>
    internal static string SwatchStyle(object view, int i, bool chosen, float s) {
        if (Bridge.ViewReg?.GetValue(view) is not UiRegistration reg) return null;
        if (!ReferenceEquals(swatchReg, reg)) { swatchStyles.Clear(); swatchReg = reg; }
        var key = $"mf-swatch-{i}-{(int)MathF.Round(s * 20)}-{(chosen ? 1 : 0)}";
        if (swatchStyles.TryGetValue(key, out var id)) return id;
        int rgb = FactionColours.Rgb(Presets.Colours[i].hex);
        var c = new System.Numerics.Vector4(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
        float lum = 0.299f * c.X + 0.587f * c.Y + 0.114f * c.Z;
        System.Numerics.Vector4 Shade(float k) => new(Math.Clamp(c.X * k, 0, 1), Math.Clamp(c.Y * k, 0, 1), Math.Clamp(c.Z * k, 0, 1), 1f);
        var style = new UiStyle { Background = c, Hover = Shade(lum < 0.3f ? 1.6f : 1.15f), Active = Shade(0.8f), Text = lum > 0.55f ? new(0, 0, 0, 1) : new(1, 1, 1, 1),
            TextScale = (chosen ? 0.9f : 0.82f) * s, TextAlign = "Center VCenter" };
        id = reg.RegisterStyle(key, style); swatchStyles[key] = id; return id;
    }

    /// <summary>The custom-name box. KUO's <c>Node</c> makes only buttons pickable and numbers its nodes in drawing order ("n17"): a text box from it can
    /// never be clicked (so it never takes keyboard focus) and its id moves whenever the lines above it change, which drops the focus Meitou keeps by id.
    /// This one is the same node with a fixed id from the Chronicle's own registration, pickable, and capped at <see cref="Names.Max"/> characters.</summary>
    static UiNode NameBox(object view, UiNode drawn, string text) {
        var reg = Bridge.ViewReg?.GetValue(view) as UiRegistration;
        var box = new UiNode(reg != null ? reg.Key("mf-custom-name") : drawn.Id, UiNodeKind.TextBox) {
            Placement = drawn.Placement, Style = drawn.Style, Text = text ?? "", Action = drawn.Action, Argument = drawn.Argument, Pickable = true, MaxLength = Names.Max };
        return box;
    }

    /// <summary>Runs before the Chronicle's tab action. Takes only arguments that start with "mf:".</summary>
    public static bool TabPrefix(object[] __args) {
        var ctx = __args[0] as UiActionContext; var arg = ctx?.Argument;
        if (arg == null || !arg.StartsWith("mf:", StringComparison.Ordinal)) return true;
        try { Click(arg[3..], ctx); } catch (Exception e) { Warn("a My Faction button failed", e); }
        return false;
    }

    /// <summary>The next gear choice that can be worn this session (a choice whose template is missing is skipped).</summary>
    static int NextGear(int i) { for (int k = 0; k < Loadouts.Gear.Length; k++) { i = (i + 1) % Loadouts.Gear.Length; if (Loadouts.GearOffered(i)) return i; } return 0; }

    static void Click(string verb, UiActionContext ctx) {
        var d = Faction.Draft;
        if (verb != "confirm" && verb != "break") Notice = null;
        switch (verb) {
            // the text box sends Text on every key and Submit on Enter; any other event (a press) carries no text and must not clear the name
            case "custom": if ((ctx.Kind == UiEventKind.Text || ctx.Kind == UiEventKind.Submit) && ctx.Text != null) d.CustomName = Names.Cap(ctx.Text); break;
            case "colour": d.Colour = (d.Colour + 1) % Presets.Colours.Length; break;                   // kept for older bindings: cycles the primary
            case "doctrine": d.Doctrine = (d.Doctrine + 1) % Presets.Doctrines.Length; break;
            case "patrol": d.Patrol = (d.Patrol + 1) % Presets.PatrolStyles.Length; break;
            case "caravan": d.Caravan = (d.Caravan + 1) % Presets.CaravanStyles.Length; break;
            case "race": d.Race = (d.Race + 1) % Loadouts.Races.Length; break;
            case "tgear": d.TownGear = NextGear(d.TownGear); break;
            case "agear": d.ArmyGear = NextGear(d.ArmyGear); break;
            case "confirm": case "break": {
                var clean = Names.Clean(d.CustomName); var problem = clean.Length == 0 ? $"no name typed: at least {Names.Min} characters" : Names.Problem(clean);
                if (problem != null) { Notice = (Faction.Committed.Founded ? "Not applied: " : "Not founded: ") + "the name is not usable (" + problem + ")."; break; }
                d.CustomName = clean;
                Injector.Ctx.Enqueue(FoundCommand.From(d, Injector.Ctx.Tick, verb == "break" ? "break" : "rise"));
                Notice = (Faction.Committed.Founded ? "Changes sent for " : "Founding ") + d.DisplayName + ". The game message log confirms it.";
                break;
            }
            case "return": Injector.Ctx.Enqueue(new RealmCommand { Tick = Injector.Ctx.Tick, Verb = "return" }); break;
            default:
                if (verb.StartsWith("war:", StringComparison.Ordinal)) { var k = verb[4..]; if (!d.Enemies.Remove(k)) d.Enemies.Add(k); }
                else if (verb.StartsWith("pay:", StringComparison.Ordinal) || verb.StartsWith("back:", StringComparison.Ordinal) || verb.StartsWith("give:", StringComparison.Ordinal)
                    || verb.StartsWith("settle:", StringComparison.Ordinal) || verb.StartsWith("unsettle:", StringComparison.Ordinal)) {
                    int colon = verb.IndexOf(':');
                    Injector.Ctx.Enqueue(new RealmCommand { Tick = Injector.Ctx.Tick, Verb = verb[..colon], Nation = verb[(colon + 1)..] });
                }
                // a swatch sets only its own colour: primary (c1) or secondary (c2)
                else if ((verb.StartsWith("c1:", StringComparison.Ordinal) || verb.StartsWith("c2:", StringComparison.Ordinal)) && int.TryParse(verb[3..], out var ci) && ci >= 0 && ci < Presets.Colours.Length) {
                    if (verb[1] == '1') d.Colour = ci; else d.Colour2 = ci;
                }
                break;
        }
    }
}
