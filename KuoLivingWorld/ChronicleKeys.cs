using System.Reflection;
using HarmonyLib;
using Meitou.Game.Host.Input;

namespace KuoLivingWorld;

/// <summary>
/// (1.4.0, a player's question: "is there a way to hide the UI fully?") The chronicle key (N unless the Settings page says otherwise) opens or closes
/// the big chronicle window, also while the box is hidden; Ctrl and the key hide or show the box (remembered, <see cref="UiState.Hidden"/>). Before,
/// a hidden box left only the F10 list's row to open the window. A postfix on the interface's own key step that acts only on a key the game left
/// unused: Escape, text fields, dialogue, the host's reserved keys and a player's binding of the key to a game action all keep it.
/// </summary>
static class ChronicleKeys
{
    static PropertyInfo? uiVisible, titleOpen, uiEditing, reserved, hotkeysPart;
    static MethodInfo? isHotkey;

    internal enum Act { Pass, Window, Box }

    /// <summary>The key a setting names, or null (Off, or not a single letter).</summary>
    internal static Key? Chosen(string name) => name.Length == 1 && Enum.TryParse<Key>(name, ignoreCase: true, out var k) ? k : null;

    /// <summary>What a press does: nothing unless it is the chosen key and no text is being typed; with Ctrl the box, else the window.</summary>
    internal static Act Decide(Key key, bool ctrl, bool editing, Key? chosen) =>
        chosen is not { } k || key != k || editing ? Act.Pass : ctrl ? Act.Box : Act.Window;

    /// <summary>The interface members the key reads that this game lacks ("" when it has them all; IsHotkey is optional).</summary>
    internal static string Missing()
    {
        var ui = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        if (ui is null) return "PlayerInterface";
        var gone = new List<string>();
        if (AccessTools.Method(ui, "UiKey") is not { } m || m.GetParameters() is not [{ Name: "key" }, { Name: "ctrl" }, ..]) gone.Add("UiKey(key, ctrl)");
        foreach (var name in (string[])["UiVisible", "TitleOpen", "UiEditing", "ReservedKeys"])
            if (AccessTools.Property(ui, name) is null) gone.Add(name);
        return string.Join(", ", gone);
    }

    internal static string Install(Harmony harmony)
    {
        var ui = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        if (ui is null) return "off (PlayerInterface not found)";
        var uiKey = AccessTools.Method(ui, "UiKey");
        if (uiKey is null) return "off (PlayerInterface.UiKey not found)";
        uiVisible = AccessTools.Property(ui, "UiVisible");
        titleOpen = AccessTools.Property(ui, "TitleOpen");
        uiEditing = AccessTools.Property(ui, "UiEditing");
        reserved = AccessTools.Property(ui, "ReservedKeys");
        // the player's own bindings to game actions: on the interface's GameHotkeys part (0.17.2 on), else on the interface (optional)
        hotkeysPart = AccessTools.Property(ui, "GameHotkeys");
        isHotkey = hotkeysPart is not null ? AccessTools.Method(hotkeysPart.PropertyType, "IsHotkey") : AccessTools.Method(ui, "IsHotkey");
        harmony.Patch(uiKey, postfix: new HarmonyMethod(typeof(ChronicleKeys), nameof(After)));
        return "on";
    }

    static void After(object __instance, Key key, bool ctrl, ref bool __result)
    {
        if (__result || KuoLivingWorldMod.Facts is null) return;
        var chosen = Chosen(Options.Live.ChronicleKey);
        if (chosen is null || key != chosen) return;
        try
        {
            if (uiVisible?.GetValue(__instance) is false || titleOpen?.GetValue(__instance) is true) return;
            if (reserved?.GetValue(__instance) is HashSet<Key> keys && keys.Contains(key)) return;
            if (Bound(__instance, key)) return;
            var act = Decide(key, ctrl, uiEditing?.GetValue(__instance) is true, chosen);
            if (act == Act.Pass) return;
            if (act == Act.Window) ChronicleState.Open = !ChronicleState.Open;
            else
            {
                UiState.Hidden = !UiState.Hidden;
                UiState.Save();
            }
            __result = true;
        }
        catch (Exception e)
        {
            KuoLivingWorldMod.Context?.LogError($"chronicle key: {e.GetType().Name} {e.Message}");
        }
    }

    /// <summary>Whether the player bound the key to a game action (then it is the game's); false when that cannot be read.</summary>
    static bool Bound(object ui, Key key)
    {
        try
        {
            object? owner = hotkeysPart is not null ? hotkeysPart.GetValue(ui) : ui;
            return isHotkey is not null && owner is not null && isHotkey.Invoke(owner, [key]) is true;
        }
        catch
        {
            return false;
        }
    }
}
