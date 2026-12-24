using System.Reflection;
using Meitou.Game.Ui;

namespace KuoMyFaction;

/// <summary>The assault panel: a box in the top-left corner while one of your sieges is in progress (<see cref="Conquest.Assaults"/>), gone the
/// moment the siege ends, whether the town was taken, lost, left or the siege lifted.
/// <para>It is drawn inside KUO's own Chronicle overlay (a postfix on <c>ChronicleView.Build</c>, which runs every frame) with the Chronicle's own
/// node and style helpers and the same measurements as KUO's HUD box (<c>HudLayout.Build</c>: width min(420s, 38% of the screen), 8s inset,
/// 30s header, the band starting at 3% of the screen height + 38s), so it reads as part of the Chronicle. KUO's box sits top right; when KUO
/// is set to a left corner, this one moves below it.</para>
/// <para>Every number comes from the siege state <see cref="Conquest.Step"/> keeps: nothing here counts or times anything itself.</para></summary>
public static class AssaultHud {
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static bool warned;

    public static void BuildPostfix(object __instance, UiNode __result, object[] __args) {
        if (__result == null) return;
        var list = Conquest.Assaults; if (list.Count == 0) return;
        try { Draw(__instance, __result, (UiFrameContext)__args[0], list); }
        catch (Exception e) { if (!warned) { warned = true; Injector.LogErr("KuoMyFaction: could not draw the assault panel: " + e); } }
    }

    static void Draw(object view, UiNode root, UiFrameContext ctx, IReadOnlyList<Conquest.AssaultView> list) {
        var vp = ctx.Viewport; float sw = vp.Width, sh = vp.Height;
        float s = Math.Clamp(sh / 1080f, 0.75f, 2.5f);                                   // HudLayout.Scale
        string Style(string role) => (string)Bridge.ViewStyle.Invoke(view, new object[] { role, s, null });
        UiNode N(float x, float y, float w, float h, string role, UiNodeKind kind, string text) =>
            (UiNode)Bridge.ViewNode.Invoke(view, new object[] { x, y, w, h, Style(role), kind, text, null, "" });
        var reg = Bridge.ViewReg?.GetValue(view) as UiRegistration;

        float W = MathF.Min(420f * s, sw * 0.38f), pad = 8f * s, head = 30f * s, row = 24f * s, gap = 4f * s;
        float x = 8f * s, y = sh * 0.03f + 38f * s;                                      // HudLayout.Band's top, left inset
        // KUO's own box set to a left corner: go under it rather than over it
        var kuo = reg == null ? null : root.Children.FirstOrDefault(c => c.Id == reg.Key("box"));
        var model = kuo == null ? null : view.GetType().GetField("lastModel", All)?.GetValue(view);
        if (model != null) {
            float mx = F(model, "X"), my = F(model, "Y"), mw = F(model, "W"), mh = F(model, "H");
            if (mx < x + W && mx + mw > x && my < y + 400f * s) y = my + mh + pad;
        }

        int at = 0;
        foreach (var a in list) {
            var lines = Lines(a);
            float h = head + gap + lines.Count * row + (row * 0.5f) + pad + gap;
            var box = new UiNode(reg != null ? reg.Key("mf-assault-" + at) : "mf-assault-" + at, UiNodeKind.Panel) {
                Placement = new UiPlacement(W, h, x, y, null, null), Style = Style("box"), Pickable = false };
            box.Children.Add(N(0, 0, W, head, "header", UiNodeKind.Panel, ""));
            box.Children.Add(N(pad, 0, W - 2 * pad, head, "hudhead", UiNodeKind.Label, (a.Settling ? "SETTLING   " : "ASSAULT   ") + a.Town));
            float ly = head + gap;
            foreach (var (text, role) in lines) { box.Children.Add(N(pad, ly, W - 2 * pad, row, role, UiNodeKind.Label, text)); ly += row; }
            // the hold clock as a bar: the share of the hours held
            float bw = W - 2 * pad, bh = MathF.Max(3f, row * 0.3f), by = ly + (row * 0.5f - bh) / 2f;
            box.Children.Add(N(pad, by, bw, bh, "line", UiNodeKind.Panel, ""));
            float fill = (float)Math.Clamp(a.Held / a.Hours, 0, 1) * bw;
            if (fill >= 1f) box.Children.Add(N(pad, by, fill, bh, "hudtabOn", UiNodeKind.Panel, ""));
            root.Children.Insert(Math.Min(at, root.Children.Count), box);                // under the Chronicle window and its warnings
            y += h + pad; at++;
        }
    }

    /// <summary>The panel's lines for one siege, with the Chronicle role each is drawn in.</summary>
    internal static List<(string text, string role)> Lines(Conquest.AssaultView a) {
        if (a.Settling) return new() {   // (KUO 3.16.0)
            ("In ruins: nobody holds it", "hudmuted"),
            ($"Hostile and standing: {a.Standing}" + (a.Allowed > 0 ? $" (up to {a.Allowed} may)" : "") + (a.Inside > 0 ? "" : " (last seen)"), "hudtext"),
            ($"Time until settled: {Clock(a.Left)}  ({(a.Inside == 0 ? "paused" : a.Broken ? "running" : a.PausedLeft > 0 ? $"stopped, slips back in {Clock(a.PausedLeft)}" : a.Held > 0 ? "slipping back" : "waiting")})", a.Broken && a.Inside > 0 ? "hudtext" : "hudmuted"),
            ($"Paid when it is done: {a.Price} cats", "hudmuted"),
            a.Inside > 0 ? ($"Your people there: {a.Inside} of {Math.Max(a.Standing, a.Need)} needed", "hudmuted") : ($"None of yours there  -  ends in {Clock(a.GraceLeft)}", "hudtext") };
        var l = new List<(string, string)> { ("Held by " + a.Holder, "hudmuted") };
        bool inside = a.Inside > 0;
        l.Add(($"Fighters standing: {a.Standing} (broken at {a.Allowed} or fewer)" + (inside ? "" : " (last seen)"), "hudtext"));
        // the cases of Conquest.Step: none of yours inside = nothing moves; defence broken = the clock runs; after a rally it pauses, then slips back
        string clock = !inside ? "paused" : a.Broken ? "running" : a.PausedLeft > 0 ? $"stopped, slips back in {Clock(a.PausedLeft)}" : a.Held > 0 ? "slipping back" : "waiting";
        l.Add(($"Time until conquest: {Clock(a.Left)}  ({clock})", a.Broken && inside ? "hudtext" : "hudmuted"));
        l.Add(("Opposing leader: " + (a.Leader.Length > 0 ? a.Leader : "none known"), "hudtext"));
        if (a.Leader.Length > 0) l.Add(("Leader status: " + a.LeaderStatus, "hudmuted"));
        l.Add(inside ? ($"Your fighters inside: {a.Inside}", "hudmuted") : ($"None of yours inside  -  siege ends in {Clock(a.GraceLeft)}", "hudtext"));
        return l;
    }

    /// <summary>Game hours as "5 h 07 min" (or "42 min").</summary>
    internal static string Clock(double hours) {
        int m = (int)Math.Ceiling(Math.Max(0, hours) * 60 - 1e-6);
        return m >= 60 ? $"{m / 60} h {m % 60:00} min" : $"{m} min";
    }

    static float F(object o, string p) => Convert.ToSingle(o.GetType().GetProperty(p, All).GetValue(o));
}
