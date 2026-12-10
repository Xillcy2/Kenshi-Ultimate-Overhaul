namespace KuoMyFaction;

/// <summary>A log file of its own, in the mod's folder (else the temp folder), so one file says whether the mod loaded, patched, extended KUO and drew its tab.</summary>
internal static class Diag {
    public const string Version = "0.6.0";
    static string path; static readonly object gate = new();
    public static string LogPath => path;
    public static void Init(string folder) {
        foreach (var dir in new[] { folder, System.IO.Path.GetTempPath() }) {
            try {
                if (string.IsNullOrEmpty(dir)) continue;
                var p = System.IO.Path.Combine(dir, "KuoMyFaction.log");
                File.WriteAllText(p, $"KuoMyFaction {Version} log, started {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n"); path = p; return;
            } catch { }
        }
    }
    public static void Write(string line) { if (path == null) return; try { lock (gate) File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss} {line}\n"); } catch { } }
}
