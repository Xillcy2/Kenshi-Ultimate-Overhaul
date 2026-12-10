using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace KuoLivingWorld;

/// <summary>One wrapped text: its lines and the height of one line in pixels.</summary>
readonly record struct WrappedText(IReadOnlyList<string> Lines, float LineHeight);

/// <summary>Wraps a text to a width (pixels) at a label text scale.</summary>
delegate WrappedText WrapFn(string text, float width, float textScale);

/// <summary>
/// Wraps the chronicle box's text as the game draws it. In play: the game's UiPainter.WrapCaption (below). Without the game's painter (the
/// offline checks, or a game build that lacks it): an estimate of 0.55 em a character.
/// </summary>
static partial class TextWrap
{
    internal const string Font = "Kenshi_StandardFont_Medium";

    /// <summary>em = max(textScale x 16, the game's minimum text pixels); 0.55 em a character, 1.3 em a line; words never split.</summary>
    internal static WrappedText Estimate(string text, float width, float textScale, float minimumPixels)
    {
        float em = MathF.Max(textScale * 16, minimumPixels);
        int perLine = Math.Max(1, (int)(width / (em * 0.55f)));
        var lines = new List<string>();
        string cur = "";
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string next = cur.Length == 0 ? word : cur + " " + word;
            if (next.Length <= perLine || cur.Length == 0) { cur = next; continue; }
            lines.Add(cur);
            cur = word;
        }
        lines.Add(cur);
        return new WrappedText(lines, em * 1.3f);
    }
}

static partial class TextWrap
{
    internal const string FoundAll = "game, once the play screen's interface loads";
    static WeakReference<object>? player;
    static MethodInfo? loadUi, wrapCaption;
    static FieldInfo? painterField;
    static PropertyInfo? painterProperty, standardPixels, titleOpen;
    /// <summary>Why the game's wrap cannot be used at all (a member missing), or why it stopped (a call failed); null: it can.</summary>
    static string? missing, broken;
    static readonly Dictionary<(string, float, float, float), WrappedText> cache = new();
    static (float, float) cacheSize;
    static object? cachePainter;
    static float cacheMin = -1;

    /// <summary>Moves whenever a wrap may give other lines than before (another screen size, painter, minimum text size or mode): a model built
    /// with an older generation is stale.</summary>
    internal static int Generation { get; private set; }

    /// <summary>"game" or "estimate (why)": what the last wrap used; logged when it changes.</summary>
    internal static string Mode { get; private set; } = "estimate (not yet asked)";

    /// <summary>
    /// Finds the members the wrap reads on the game's PlayerInterface type (both layouts: the painter is the field <c>UiPainter</c> in the modern
    /// build, <c>uiPainter</c> in the classic one; <c>StandardPixels</c> and <c>TitleOpen</c> keep their names) and the painter's
    /// <c>WrapCaption(string, string, float, float, float)</c> returning (lines, size). Returns <see cref="FoundAll"/> or "estimate (what is missing)".
    /// </summary>
    internal static string Find(Type? ui)
    {
        loadUi = wrapCaption = null;
        painterField = null;
        painterProperty = standardPixels = titleOpen = null;
        broken = null;
        missing = Members(ui);
        return missing is null ? FoundAll : $"estimate ({missing})";
    }

    static string? Members(Type? ui)
    {
        if (ui is null) return "no PlayerInterface";
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        loadUi = ui.GetMethods(All).FirstOrDefault(m => m.Name == "LoadUi" && m.GetParameters().Length == 2);
        if (loadUi is null) return "no PlayerInterface.LoadUi";
        painterField = ui.GetField("UiPainter", All) ?? ui.GetField("uiPainter", All);
        if (painterField is null) painterProperty = ui.GetProperty("UiPainter", All) ?? ui.GetProperty("uiPainter", All);
        var painterType = painterField?.FieldType ?? painterProperty?.PropertyType;
        if (painterType is null) return "no painter field";
        standardPixels = ui.GetProperty("StandardPixels", All);
        titleOpen = ui.GetProperty("TitleOpen", All);
        if (standardPixels?.PropertyType != typeof(float) || titleOpen?.PropertyType != typeof(bool)) return "no StandardPixels or TitleOpen";
        wrapCaption = painterType.GetMethod("WrapCaption", BindingFlags.Instance | BindingFlags.Public, null,
            [typeof(string), typeof(string), typeof(float), typeof(float), typeof(float)], null);
        if (wrapCaption is null) return "no WrapCaption";
        var ret = wrapCaption.ReturnType;
        if (!ret.IsGenericType || ret.GetGenericArguments() is not [var lines, var size] || lines != typeof(IReadOnlyList<string>)
            || size.GetProperty("Height")?.PropertyType != typeof(float))
            return $"WrapCaption returns {ret.Name}, not (lines, size)";
        return null;
    }

    /// <summary>Finds the game's members and patches LoadUi to remember the play screen's interface; returns what it could do, for the log.</summary>
    internal static string Install(Harmony harmony)
    {
        string found = Find(AccessTools.TypeByName("Meitou.Game.PlayerInterface"));
        if (missing is not null) return found;
        try { harmony.Patch(loadUi, postfix: new HarmonyMethod(typeof(TextWrap), nameof(AfterLoadUi))); }
        catch (Exception e)
        {
            missing = $"LoadUi not patched: {e.GetType().Name}";
            return $"estimate ({missing})";
        }
        return found;
    }

    static void AfterLoadUi(object __instance) => player = new WeakReference<object>(__instance);

    /// <summary>The wrap for this frame: the game's painter if reachable, else the estimate; cached by text, width, scale and minimum size. The cache
    /// is emptied when the screen size or the painter changes, or past 4,000 entries.</summary>
    internal static WrapFn For(float width, float height)
    {
        object? painter = null;
        float min = 0;
        if (player is not null && player.TryGetTarget(out var pl))
        {
            try
            {
                if (missing is null && broken is null) painter = painterField is not null ? painterField.GetValue(pl) : painterProperty?.GetValue(pl);
                if (standardPixels is not null && titleOpen?.GetValue(pl) is not true && standardPixels.GetValue(pl) is float f) min = f;
            }
            catch (Exception e)
            {
                broken ??= $"interface unreadable: {e.GetType().Name}";
                painter = null;
            }
        }
        if ((width, height) != cacheSize || !ReferenceEquals(painter, cachePainter) || cache.Count > 4000)
        {
            cache.Clear();
            cacheSize = (width, height);
            cachePainter = painter;
            Generation++;
        }
        if (min != cacheMin)
        {
            cacheMin = min;
            Generation++;
        }
        string? why = broken ?? missing ?? (player is null || !player.TryGetTarget(out _) ? "no play screen interface" : painter is null ? "no painter yet" : null);
        SetMode(why is null ? "game" : $"estimate ({why})");
        return (text, w, scale) =>
        {
            var key = (text, w, scale, min);
            if (cache.TryGetValue(key, out var hit)) return hit;
            var got = (painter is null || broken is not null ? null : Game(painter, text, w, scale, min)) ?? Estimate(text, w, scale, min);
            cache[key] = got;
            return got;
        };
    }

    static WrappedText? Game(object painter, string text, float width, float scale, float min)
    {
        try
        {
            var t = (ITuple)wrapCaption!.Invoke(painter, [Font, text, scale, width, min])!;
            var lines = (IReadOnlyList<string>)t[0]!;
            object size = t[1]!;
            float height = size.GetType().GetProperty("Height")?.GetValue(size) is float h ? h : 0;
            if (lines.Count == 0) lines = [""];
            float lineH = height > 0 ? height / lines.Count : Estimate("Ag", width, scale, min).LineHeight;
            return new WrappedText(lines, lineH);
        }
        catch (Exception e)
        {
            // stop asking: the estimate from now on (logged once with the reason)
            broken = $"WrapCaption failed: {(e is TargetInvocationException { InnerException: { } inner } ? inner : e).GetType().Name}";
            SetMode($"estimate ({broken})");
            return null;
        }
    }

    static void SetMode(string mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        Generation++;
        KuoLivingWorldMod.Context?.Log($"chronicle box text: {mode}");
    }
}
