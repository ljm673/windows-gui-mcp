using System.Text;

namespace WindowsGuiMcp.Native;

/// <summary>
/// Runtime tunables shown on the settings tab. Persisted to
/// %LOCALAPPDATA%\windows_gui_mcp\settings.json — same file the Python server reads.
/// Parsing is hand-rolled so the file stays NativeAOT-friendly (no reflection-based JSON).
/// </summary>
internal sealed class Settings
{
    public int UserIdleMs = 800;
    public int UserBusyWaitMs = 1500;
    public int ClientTimeoutS = 15;
    public int IdleGraceS = 20;
    public int DefaultTtlMinutes = 10;

    /// <summary>How long an authorization prompt waits for an answer before it closes
    /// itself. A modal dialog holds the UI thread, so it must not stay up forever.</summary>
    public int AskTimeoutS = 70;
    public bool InputHookEnabled = true;
    public bool RequireReadConsent = true;
    public bool CloseToTray = true;

    /// <summary>UI language: "auto" follows the system, otherwise a language file name
    /// such as "zh-CN" or "en". Takes effect after a restart.</summary>
    public string Language = "auto";

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "windows_gui_mcp");

    public static string FilePath => Path.Combine(DataDir, "settings.json");

    public static Settings Load()
    {
        var s = new Settings();

        try
        {
            if (!File.Exists(FilePath))
            {
                return s;
            }

            string json = File.ReadAllText(FilePath, Encoding.UTF8);

            s.UserIdleMs = ReadInt(json, "user_idle_ms", s.UserIdleMs);
            s.UserBusyWaitMs = ReadInt(json, "user_busy_wait_ms", s.UserBusyWaitMs);
            s.ClientTimeoutS = ReadInt(json, "client_timeout_s", s.ClientTimeoutS);
            s.IdleGraceS = ReadInt(json, "idle_grace_s", s.IdleGraceS);
            s.DefaultTtlMinutes = ReadInt(json, "default_ttl_minutes", s.DefaultTtlMinutes);
            s.AskTimeoutS = ReadInt(json, "ask_timeout_s", s.AskTimeoutS);
            s.InputHookEnabled = ReadBool(json, "input_hook_enabled", s.InputHookEnabled);
            s.RequireReadConsent = ReadBool(json, "require_read_consent", s.RequireReadConsent);
            s.CloseToTray = ReadBool(json, "close_to_tray", s.CloseToTray);
            s.Language = ReadString(json, "language", s.Language);
        }
        catch (Exception ex)
        {
            Program.Log("settings load failed: " + ex.Message);
        }

        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);

            double updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"version\": 1,\n");
            sb.Append($"  \"updated_at\": {updatedAt.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)},\n");
            sb.Append($"  \"user_idle_ms\": {UserIdleMs},\n");
            sb.Append($"  \"user_busy_wait_ms\": {UserBusyWaitMs},\n");
            sb.Append($"  \"client_timeout_s\": {ClientTimeoutS},\n");
            sb.Append($"  \"idle_grace_s\": {IdleGraceS},\n");
            sb.Append($"  \"default_ttl_minutes\": {DefaultTtlMinutes},\n");
            sb.Append($"  \"ask_timeout_s\": {AskTimeoutS},\n");
            sb.Append($"  \"input_hook_enabled\": {Bool(InputHookEnabled)},\n");
            sb.Append($"  \"require_read_consent\": {Bool(RequireReadConsent)},\n");
            sb.Append($"  \"close_to_tray\": {Bool(CloseToTray)},\n");
            sb.Append($"  \"language\": \"{Escape(Language)}\"\n");
            sb.Append("}\n");

            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Program.Log("settings save failed: " + ex.Message);
        }
    }

    public Settings Clone() => (Settings)MemberwiseClone();

    private static string Bool(bool v) => v ? "true" : "false";

    private static string Escape(string value)
        => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string ReadString(string json, string key, string fallback)
    {
        int start = ValueStart(json, key);

        if (start < 0 || json[start] != '"')
        {
            return fallback;
        }

        int end = json.IndexOf('"', start + 1);

        return end > start ? json[(start + 1)..end] : fallback;
    }

    // -- minimal JSON readers: find "key", then the scalar that follows the colon -- //
    private static int ReadInt(string json, string key, int fallback)
    {
        int start = ValueStart(json, key);
        if (start < 0)
        {
            return fallback;
        }

        int end = start;
        while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '-' || json[end] == '+'))
        {
            end++;
        }

        return end > start && int.TryParse(json.AsSpan(start, end - start), out int v) ? v : fallback;
    }

    private static bool ReadBool(string json, string key, bool fallback)
    {
        int start = ValueStart(json, key);
        if (start < 0)
        {
            return fallback;
        }

        if (string.CompareOrdinal(json, start, "true", 0, 4) == 0)
        {
            return true;
        }

        if (string.CompareOrdinal(json, start, "false", 0, 5) == 0)
        {
            return false;
        }

        return fallback;
    }

    private static int ValueStart(string json, string key)
    {
        int i = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (i < 0)
        {
            return -1;
        }

        int colon = json.IndexOf(':', i);
        if (colon < 0)
        {
            return -1;
        }

        int p = colon + 1;
        while (p < json.Length && char.IsWhiteSpace(json[p]))
        {
            p++;
        }

        return p < json.Length ? p : -1;
    }
}
