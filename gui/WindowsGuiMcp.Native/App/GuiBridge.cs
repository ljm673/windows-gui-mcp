using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace WindowsGuiMcp.Native;

/// <summary>
/// Session bridge between the MCP servers and this GUI.
///
/// Each server opens a TCP connection to 127.0.0.1:&lt;port&gt; and writes one JSON object per
/// line: <c>{"op":"hello","sid":"…","pid":123,"workspace":"d:\\1\\2"}</c>, then repeats it as
/// a heartbeat. The port is published in gui.json so a server can discover it.
///
/// The Python side implements the same protocol in <c>core/bridge.py</c>, so either end
/// can be replaced without touching the other.
/// </summary>
internal sealed class GuiBridge : IDisposable
{
    /// <summary>Posted to the owner window when the session table changes.</summary>
    public const uint WmSessionsChanged = Native.WM_APP + 41;

    /// <summary>Posted to the owner window when audit events are waiting in the queue.</summary>
    public const uint WmAuditPending = Native.WM_APP + 42;

    /// <summary>Posted to the owner window when an authorization request needs an answer.</summary>
    public const uint WmAskPending = Native.WM_APP + 43;

    /// <summary>How long a blocked server waits for the dialog before it gives up.</summary>
    private const int AskTimeoutMs = 75_000;

    /// <summary>Silent sessions are dropped after this long (matches the Python default).</summary>
    private const int ClientTimeoutMs = 15_000;

    public sealed class SessionInfo
    {
        public string Sid = "";
        public int Pid;
        public string Workspace = "";

        /// <summary>Client name from the MCP handshake, e.g. "Visual Studio Code".</summary>
        public string Harness = "";
    }

    private sealed class Session
    {
        public string Sid = "";
        public int Pid;
        public string Workspace = "";
        public string Harness = "";
        public long LastSeenMs;

        /// <summary>Heartbeat connection that currently speaks for this session. A new
        /// connection after a reconnect takes the session over.</summary>
        public long ConnId;
    }

    /// <summary>
    /// One "may this agent touch this window?" question. The asking thread blocks on
    /// <see cref="Done"/> until the UI thread calls <see cref="Complete"/>.
    /// </summary>
    public sealed class AskRequest
    {
        public string Sid = "";
        public string Tool = "";
        public string Window = "";
        public string[] Caps = [];

        internal readonly ManualResetEventSlim Done = new(false);

        /// <summary>1 = allowed, 2 = refused by the user, 0 = closed without an answer.</summary>
        internal int Result;

        public void Complete(int result)
        {
            Result = result;
            Done.Set();
        }

        /// <summary>Waits for the answer; false when nobody answered in time.</summary>
        public bool WaitForAnswer() => Done.Wait(AskTimeoutMs);
    }

    private readonly IntPtr _owner;
    private readonly object _gate = new();
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);

    /// <summary>Hands every accepted connection an id so a session can name the
    /// connection that currently keeps it alive.</summary>
    private long _connSeq;
    private readonly List<AuditEvent> _audit = new();
    private readonly object _auditGate = new();
    private bool _auditPosted;

    private readonly List<AskRequest> _asks = new();
    private readonly object _askGate = new();
    private bool _askPosted;

    private Socket? _listener;
    private Thread? _acceptThread;
    private System.Threading.Timer? _pruneTimer;
    private volatile bool _disposed;

    public GuiBridge(IntPtr owner) => _owner = owner;

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "windows_gui_mcp");

    public static string EndpointFile => Path.Combine(DataDir, "gui.json");

    /// <summary>Where this executable lives, so the MCP server can start it again.</summary>
    public static string PathFile => Path.Combine(DataDir, "gui_path.txt");

    /// <summary>Left over from a build that honoured a deliberate quit; harmless.</summary>
    public static string ClosedFlagFile => Path.Combine(DataDir, "gui_closed.flag");

    public int Port { get; private set; }

    public void Start()
    {
        try
        {
            _listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            // Port 0 lets the OS pick a free one; the real port is published below.
            _listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            _listener.Listen(16);

            Port = ((IPEndPoint)_listener.LocalEndPoint!).Port;

            PublishEndpoint();
            RecordExecutablePath();

            _acceptThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = "wgmcp-gui-bridge",
            };
            _acceptThread.Start();

            _pruneTimer = new System.Threading.Timer(_ => Prune(), null, 2000, 2000);

            Program.Log($"bridge listening on 127.0.0.1:{Port}");
        }
        catch (Exception ex)
        {
            Program.Log("bridge start failed: " + ex.Message);
        }
    }

    private void PublishEndpoint()
    {
        try
        {
            Directory.CreateDirectory(DataDir);

            // Hand-written on purpose: JsonSerializer's reflection path is disabled under
            // NativeAOT (JsonSerializerIsReflectionDisabled), and this payload is trivial.
            double started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
            string startedText = started.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

            string json = $"{{\"port\":{Port},\"pid\":{Environment.ProcessId},\"started\":{startedText},\"standalone\":true}}";

            // Write-then-rename so a reader never sees a half-written file.
            string tmp = EndpointFile + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, EndpointFile, overwrite: true);
        }
        catch (Exception ex)
        {
            Program.Log("endpoint publish failed: " + ex.Message);
        }
    }

    /// <summary>
    /// Remembers where this executable lives so the MCP server can start it again after
    /// the app has been closed.
    /// </summary>
    private static void RecordExecutablePath()
    {
        try
        {
            Directory.CreateDirectory(DataDir);

            string? exe = Environment.ProcessPath;

            if (!string.IsNullOrEmpty(exe))
            {
                File.WriteAllText(PathFile, exe, new UTF8Encoding(false));
            }

            // A previous build wrote a "closed on purpose" marker; nothing reads it now.
            File.Delete(ClosedFlagFile);
        }
        catch (Exception ex)
        {
            Program.Log("path record failed: " + ex.Message);
        }
    }

    private void RemoveEndpoint()
    {
        try
        {
            File.Delete(EndpointFile);
        }
        catch
        {
            // diagnostics must never break shutdown
        }
    }

    private void AcceptLoop()
    {
        while (!_disposed)
        {
            Socket client;

            try
            {
                client = _listener!.Accept();
            }
            catch (Exception)
            {
                // Listener closed on shutdown, or a transient accept error.
                if (_disposed)
                {
                    return;
                }

                continue;
            }

            var thread = new Thread(() => ServeClient(client))
            {
                IsBackground = true,
                Name = "wgmcp-gui-session",
            };
            thread.Start();
        }
    }

    private void ServeClient(Socket client)
    {
        // Whichever connections this client owns are dropped the moment it closes. A server
        // that is restarted or killed never gets to send "bye", but the socket still closes,
        // so the list is corrected at once instead of waiting out the silence timeout.
        long connId = Interlocked.Increment(ref _connSeq);

        try
        {
            using NetworkStream stream = new(client);
            using var reader = new StreamReader(stream, new UTF8Encoding(false));

            while (!_disposed)
            {
                string? line = reader.ReadLine();

                if (line is null)
                {
                    return;
                }

                if (line.Length == 0)
                {
                    continue;
                }

                string reply = Handle(line, connId);

                byte[] payload = Encoding.UTF8.GetBytes(reply + "\n");
                stream.Write(payload, 0, payload.Length);
            }
        }
        catch (Exception)
        {
            // A dropped connection is the normal way a server shuts down.
        }
        finally
        {
            DropConnection(connId);

            try
            {
                client.Dispose();
            }
            catch
            {
                // ignore
            }
        }
    }

    /// <summary>
    /// Removes the sessions still owned by a closed connection. A session that another
    /// connection has taken over (the server reconnected) is left alone: only the id that
    /// last sent a heartbeat authorizes the removal.
    /// </summary>
    private void DropConnection(long connId)
    {
        bool removed = false;

        lock (_gate)
        {
            foreach (string sid in _sessions.Where(p => p.Value.ConnId == connId)
                                            .Select(p => p.Key)
                                            .ToList())
            {
                _sessions.Remove(sid);
                removed = true;
            }
        }

        if (removed)
        {
            Notify();
        }
    }

    /// <summary>Handles one protocol line and returns the reply line.</summary>
    private string Handle(string line, long connId)
    {

        try
        {
            using JsonDocument doc = JsonDocument.Parse(line);
            JsonElement root = doc.RootElement;

            string op = GetString(root, "op");
            string sid = GetString(root, "sid");

            switch (op)
            {
                case "hello":
                case "ping":
                    if (sid.Length > 0)
                    {
                        Touch(sid, ReadInt(root, "pid"), GetString(root, "workspace"), GetString(root, "harness"), connId);
                    }

                    return "{\"ok\":true}";

                case "bye":
                    if (sid.Length > 0)
                    {
                        Drop(sid);
                    }

                    return "{\"ok\":true}";

                case "audit":
                    QueueAudit(new AuditEvent
                    {
                        Kind = GetString(root, "event"),
                        Sid = sid,
                        Tool = GetString(root, "tool"),
                        Window = GetString(root, "window"),
                        Target = GetString(root, "target"),
                        Detail = GetString(root, "detail"),
                        Caps = GetString(root, "caps"),
                        Warn = GetString(root, "warn"),
                        Ok = ReadBool(root, "ok", true),
                    });

                    return "{\"ok\":true}";

                case "ask":
                    return HandleAsk(root, sid);

                default:
                    return "{\"ok\":false}";
            }
        }
        catch (Exception ex)
        {
            Program.Log("bridge parse failed: " + ex.Message);
            return "{\"ok\":false}";
        }
    }

    private static string GetString(JsonElement root, string name)
        => root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static int ReadInt(JsonElement root, string name)
        => root.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int parsed) ? parsed : 0;

    private static bool ReadBool(JsonElement root, string name, bool fallback)
        => root.TryGetProperty(name, out JsonElement value)
           && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False)
            ? value.GetBoolean()
            : fallback;

    /// <summary>Called from a session thread, so the UI is woken with a posted message.</summary>
    private void QueueAudit(AuditEvent entry)
    {
        lock (_auditGate)
        {
            _audit.Add(entry);

            // One post per batch: the UI drains the whole list. The flag is cleared by
            // the handler, which is the only place that touches it from the UI thread.
            if (_auditPosted)
            {
                return;
            }

            _auditPosted = true;
        }

        Native.PostMessageW(_owner, WmAuditPending, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Takes everything queued so far; called on the UI thread.</summary>
    public List<AuditEvent> DrainAudit()
    {
        lock (_auditGate)
        {
            List<AuditEvent> pending = new(_audit);
            _audit.Clear();
            _auditPosted = false;
            return pending;
        }
    }

    /// <summary>
    /// Blocks the calling (session) thread while the UI thread asks the user. The MCP
    /// server is waiting on the other end of a dedicated connection, so a slow answer
    /// never touches the heartbeat.
    /// </summary>
    private string HandleAsk(JsonElement root, string sid)
    {
        var request = new AskRequest
        {
            Sid = sid,
            Tool = GetString(root, "tool"),
            Window = GetString(root, "window"),
            Caps = ReadStrings(root, "caps"),
        };

        lock (_askGate)
        {
            _asks.Add(request);

            if (!_askPosted)
            {
                _askPosted = true;
                Native.PostMessageW(_owner, WmAskPending, IntPtr.Zero, IntPtr.Zero);
            }
        }

        bool answered = request.WaitForAnswer();

        // "cancelled" (timeout or the X button) is not a refusal: nobody said no, so the
        // server falls back to its own policy instead of blocking the call.
        return !answered
            ? "{\"ok\":false,\"cancelled\":true}"
            : request.Result switch
            {
                1 => "{\"ok\":true,\"allow\":true}",
                2 => "{\"ok\":true,\"allow\":false}",
                _ => "{\"ok\":true,\"cancelled\":true}",
            };
    }

    /// <summary>Takes the unanswered requests; called on the UI thread.</summary>
    public List<AskRequest> DrainAsks()
    {
        lock (_askGate)
        {
            List<AskRequest> pending = new(_asks);
            _asks.Clear();
            _askPosted = false;
            return pending;
        }
    }

    private static string[] ReadStrings(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<string>();

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                items.Add(item.GetString() ?? "");
            }
        }

        return items.ToArray();
    }

    private void Touch(string sid, int pid, string workspace, string harness, long connId)
    {
        bool changed;

        lock (_gate)
        {
            bool added = !_sessions.TryGetValue(sid, out Session? session);

            if (session is null)
            {
                session = new Session { Sid = sid };
                _sessions[sid] = session;
            }

            // A server can refine its identity later (the workspace only becomes known
            // once the MCP handshake happened), so every field is watched for changes.
            changed = added;

            // Ownership follows the newest heartbeat; a reconnect silently takes over and
            // the closing connection must not remove what it no longer owns.
            if (session.ConnId != connId)
            {
                session.ConnId = connId;
            }

            if (pid != 0 && session.Pid != pid)
            {
                session.Pid = pid;
                changed = true;
            }

            if (workspace.Length > 0 && session.Workspace != workspace)
            {
                session.Workspace = workspace;
                changed = true;
            }

            if (harness.Length > 0 && session.Harness != harness)
            {
                session.Harness = harness;
                changed = true;
            }

            session.LastSeenMs = Environment.TickCount64;
        }

        if (changed)
        {
            Notify();
        }
    }

    private void Drop(string sid)
    {
        bool removed;

        lock (_gate)
        {
            removed = _sessions.Remove(sid);
        }

        if (removed)
        {
            Notify();
        }
    }

    private void Prune()
    {
        if (_disposed)
        {
            return;
        }

        bool changed = false;
        long now = Environment.TickCount64;

        lock (_gate)
        {
            foreach (string sid in _sessions.Where(p => now - p.Value.LastSeenMs > ClientTimeoutMs)
                                            .Select(p => p.Key)
                                            .ToList())
            {
                _sessions.Remove(sid);
                changed = true;
            }
        }

        if (changed)
        {
            Notify();
        }
    }

    /// <summary>Thread-safe copy for the UI thread.</summary>
    public List<SessionInfo> Snapshot()
    {
        lock (_gate)
        {
            return _sessions.Values
                .Select(s => new SessionInfo
                {
                    Sid = s.Sid,
                    Pid = s.Pid,
                    Workspace = s.Workspace,
                    Harness = s.Harness,
                })
                .OrderBy(s => s.Workspace, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    private void Notify()
    {
        if (!_disposed)
        {
            Native.PostMessageW(_owner, WmSessionsChanged, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _pruneTimer?.Dispose();
            _listener?.Close();
        }
        catch
        {
            // ignore
        }

        RemoveEndpoint();
    }
}
