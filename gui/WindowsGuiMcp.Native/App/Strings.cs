using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace WindowsGuiMcp.Native;

/// <summary>
/// UI strings loaded from <c>lang/&lt;language&gt;.json</c> next to the executable.
///
/// NativeAOT cannot load satellite assemblies, and this build runs with
/// InvariantGlobalization so CultureInfo carries no UI language either — the system
/// language therefore comes straight from the Win32 LANGID.
///
/// Lookup order: the active language file, then the external English file, then the
/// English table embedded in the executable, then the key itself. The embedded copy
/// matters: without the <c>lang\</c> folder the UI would otherwise render raw keys.
/// </summary>
internal static class Strings
{
    private static readonly Dictionary<string, string> Table = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Fallback = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Builtin = new(StringComparer.OrdinalIgnoreCase);

    private const ushort PrimaryLanguageChinese = 0x04;
    private const ushort LanguageMask = 0x03FF;

    /// <summary>Language file actually loaded, e.g. "zh-CN" or "en".</summary>
    public static string Language { get; private set; } = "en";

    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();

    public static void Load()
    {
        Table.Clear();
        Fallback.Clear();
        Builtin.Clear();

        Language = ResolveLanguage();

        LoadEmbeddedEnglish();

        string dir = Path.Combine(AppContext.BaseDirectory, "lang");

        LoadFile(Path.Combine(dir, Language + ".json"), Table);
        LoadFile(Path.Combine(dir, "en.json"), Fallback);

        // If the chosen language file was not found, say so instead of claiming a language
        // that is not actually active.
        if (Table.Count == 0 && !string.Equals(Language, "en", StringComparison.OrdinalIgnoreCase))
        {
            Language = "en";
        }

        Program.Log($"lang={Language} keys={Table.Count} fallback={Fallback.Count} " +
                    $"builtin={Builtin.Count} dir={dir}");
    }

    /// <summary>
    /// English table compiled into the executable. It is what keeps the UI readable when
    /// the lang folder is missing or unreadable.
    /// </summary>
    private static void LoadEmbeddedEnglish()
    {
        try
        {
            using Stream? stream = typeof(Strings).Assembly.GetManifestResourceStream("lang.en.json");

            if (stream is null)
            {
                Program.Log("builtin lang resource missing");
                return;
            }

            ReadTable(stream, Builtin);
        }
        catch (Exception ex)
        {
            Program.Log("builtin lang load failed: " + ex.Message);
        }
    }

    /// <summary>An explicit choice in settings.json wins; "auto" follows the system.</summary>
    private static string ResolveLanguage()
    {
        string chosen = Settings.Load().Language;

        if (!string.IsNullOrWhiteSpace(chosen) &&
            !string.Equals(chosen, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return chosen;
        }

        return DetectLanguage();
    }

    private static string DetectLanguage()
    {
        ushort langId = GetUserDefaultUILanguage();

        return (langId & LanguageMask) == PrimaryLanguageChinese ? "zh-CN" : "en";
    }

    private static void LoadFile(string path, Dictionary<string, string> into)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            using FileStream stream = File.OpenRead(path);
            ReadTable(stream, into);
        }
        catch (Exception ex)
        {
            Program.Log($"lang load failed {path}: {ex.Message}");
        }
    }

    private static void ReadTable(Stream stream, Dictionary<string, string> into)
    {
        using JsonDocument doc = JsonDocument.Parse(stream);

        foreach (JsonProperty property in doc.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                into[property.Name] = property.Value.GetString() ?? string.Empty;
            }
        }
    }

    /// <summary>
    /// Raw lookup: active language, external English, embedded English, then the key
    /// itself (which should never happen for a shipped string).
    /// </summary>
    public static string T(string key)
    {
        if (Table.TryGetValue(key, out string? value))
        {
            return value;
        }

        if (Fallback.TryGetValue(key, out value))
        {
            return value;
        }

        if (Builtin.TryGetValue(key, out value))
        {
            return value;
        }

        return key;
    }

    /// <summary>Lookup with {0}, {1}… placeholders.</summary>
    public static string F(string key, params object[] args)
    {
        string format = T(key);

        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }

    /// <summary>
    /// Lookup for a count-dependent message: appends "_one" or "_other" to the base key.
    /// Chinese and English only need the singular/plural split; richer plural rules would
    /// need a plural-rule table instead.
    /// </summary>
    public static string P(string baseKey, int count, params object[] args)
        => F(baseKey + (count == 1 ? "_one" : "_other"), args);
}
