using System.Text.Json;

namespace KuoLivingWorld;

/// <summary>
/// The chronicle box's own state (folded or not, the selected tab), kept per player, not per save, in a small file in Meitou's folder. The game
/// saves only settings changed on its Settings page, so a setting cannot hold a choice made with the box's own buttons. Read and written on the
/// interface's thread only.
/// </summary>
static class UiState
{
    internal static volatile int Tab;
    internal static volatile bool Folded;
    /// <summary>(1.4.0) The box hidden with Ctrl and the chronicle key (the Settings page's "hidden" hides it as well).</summary>
    internal static volatile bool Hidden;
    internal static string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou", "KuoLivingWorld.ui.json");
    static bool warned;
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    sealed class Saved
    {
        public bool Folded { get; set; }
        public int Tab { get; set; }
        public bool Hidden { get; set; }
    }

    /// <summary>Reads the file; returns what it found, for the log.</summary>
    internal static string Load()
    {
        Tab = 0;
        Folded = false;
        Hidden = false;
        if (!File.Exists(FilePath)) return "defaults (no file yet)";
        try
        {
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath), Json) ?? new Saved();
            Folded = s.Folded;
            Hidden = s.Hidden;
            Tab = Math.Clamp(s.Tab, 0, HudLayout.Tabs.Length - 1);
            return $"{(Hidden ? "hidden by the key" : Folded ? "folded" : "open")}, tab {HudLayout.Tabs[Tab]}";
        }
        catch (Exception e)
        {
            Tab = 0;
            Folded = false;
            Hidden = false;
            return $"defaults ({FilePath} unreadable: {e.Message})";
        }
    }

    /// <summary>Writes the file (temp file, then moved over); a failure is logged once and not retried every frame.</summary>
    internal static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Saved { Folded = Folded, Tab = Tab, Hidden = Hidden }, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e)
        {
            if (warned) return;
            warned = true;
            KuoLivingWorldMod.Context?.LogError($"chronicle box state not saved ({e.Message}): the box opens as it was by default next time");
        }
    }
}
