using System.Text;

namespace WindowsGuiMcp.Native;

/// <summary>One authorization as written to <c>policy.json</c>.</summary>
/// <param name="Sid">Session id of the MCP server process that holds the grant.</param>
/// <param name="Window">Exact window title the grant applies to.</param>
/// <param name="Read">Read-only inspection allowed.</param>
/// <param name="Control">Input / mutation allowed.</param>
/// <param name="ExpiresAt">Unix seconds, or 0 for "until the session ends".</param>
internal readonly record struct PolicyGrant(
    string Sid,
    string Window,
    bool Read,
    bool Control,
    long ExpiresAt);

/// <summary>
/// Writes <c>%LOCALAPPDATA%\windows_gui_mcp\policy.json</c> — the only thing the MCP
/// server reads to decide whether a tool call is allowed.
/// </summary>
/// <remarks>
/// NativeAOT disables the reflection-based <c>JsonSerializer</c>, so the document is
/// assembled by hand. Writes go through a <c>.tmp</c> file plus <c>File.Move</c> so a
/// reader never sees a half-written file.
/// </remarks>
internal static class PolicyStore
{
    public static string FilePath => Path.Combine(GuiBridge.DataDir, "policy.json");

    /// <summary>Rewrites the policy file from scratch. Called after every grant/revoke.</summary>
    public static void Save(IReadOnlyList<PolicyGrant> grants)
    {
        var sb = new StringBuilder();

        sb.Append("{\n");
        sb.Append("  \"version\": 1,\n");
        sb.Append("  \"updated_at\": ").Append(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Append(",\n");
        sb.Append("  \"grants\": [");

        for (int i = 0; i < grants.Count; i++)
        {
            PolicyGrant grant = grants[i];

            sb.Append(i == 0 ? "\n" : ",\n");
            sb.Append("    {\"sid\": ").Append(Quote(grant.Sid));
            sb.Append(", \"window\": ").Append(Quote(grant.Window));
            sb.Append(", \"caps\": [");

            bool first = true;

            if (grant.Read)
            {
                sb.Append("\"read\"");
                first = false;
            }

            if (grant.Control)
            {
                if (!first)
                {
                    sb.Append(", ");
                }

                sb.Append("\"control\"");
            }

            sb.Append("], \"expires_at\": ").Append(grant.ExpiresAt).Append('}');
        }

        sb.Append(grants.Count == 0 ? "]\n" : "\n  ]\n");
        sb.Append("}\n");

        WriteAtomically(sb.ToString());
    }

    /// <summary>Writes an empty grant table — used by "revoke all grants" and on startup.</summary>
    public static void Clear() => Save(Array.Empty<PolicyGrant>());

    private static void WriteAtomically(string json)
    {
        string target = FilePath;
        string temp = target + ".tmp";

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        // Keep the previous table aside: if the next write is truncated by a crash, or the
        // file is edited by hand and breaks, the server can roll back to this copy instead
        // of falling back to an empty policy.
        try
        {
            if (File.Exists(target))
            {
                File.Copy(target, target + ".bak", overwrite: true);
            }
        }
        catch (Exception ex)
        {
            Program.Log($"policy backup failed: {ex.Message}");
        }

        File.WriteAllText(temp, json, new UTF8Encoding(false));
        File.Move(temp, target, overwrite: true);
    }

    /// <summary>Minimal JSON string literal — the only escaping a window title needs.</summary>
    private static string Quote(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');

        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4"));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }
}
