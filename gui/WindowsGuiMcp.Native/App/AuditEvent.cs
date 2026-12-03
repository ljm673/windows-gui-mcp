namespace WindowsGuiMcp.Native;

/// <summary>
/// One entry in the recent activity log, pushed by an MCP server over the heartbeat socket and rendered
/// as <c>hh:mm:ss [TAG] sid: payload</c>.
/// </summary>
internal sealed class AuditEvent
{
    /// <summary>tool / grant / revoke / deny.</summary>
    public string Kind = "tool";

    public string Sid = "";
    public string Tool = "";
    public string Window = "";
    public string Target = "";
    public string Detail = "";

    /// <summary>Localized capability label the server already knows, e.g. "read/control".</summary>
    public string Caps = "";

    /// <summary>Short note shown after the payload, e.g. "no grant" in observation mode.</summary>
    public string Warn = "";

    /// <summary>False renders a red "failed" suffix.</summary>
    public bool Ok = true;
}
