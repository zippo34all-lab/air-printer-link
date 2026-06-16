using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using AirPrintLink.Core.Configuration;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AirPrintLink.App;

/// <summary>
/// Frameless host window: a WebView2 renders the design (served from local files via a virtual host),
/// and a transparent bridge relays UI messages to the service over the named pipe. Also owns the tray icon.
/// Resizing: the window carries WS_THICKFRAME (with the non-client area collapsed via WM_NCCALCSIZE),
/// and the web UI's invisible edge zones initiate the native size loop through window.resize-* commands.
/// </summary>
public sealed class MainForm : Form
{
    private readonly WebView2 _web = new();
    private readonly IpcClient _ipc = new();
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _shareItem;
    private bool _exiting;
    private bool _running = true;

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    private const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;
    private const int WM_NCCALCSIZE = 0x83;
    private const int WS_THICKFRAME = 0x00040000;

    private static readonly Dictionary<string, int> HitTestByEdge = new()
    {
        ["l"] = 10, ["r"] = 11, ["t"] = 12, ["tl"] = 13, ["tr"] = 14, ["b"] = 15, ["bl"] = 16, ["br"] = 17,
    };

    protected override CreateParams CreateParams
    {
        get
        {
            // Borderless + WS_THICKFRAME = native resize behavior without a caption.
            var cp = base.CreateParams;
            cp.Style |= WS_THICKFRAME;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        // Collapse the non-client frame WS_THICKFRAME would add, so the web UI fills the window.
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    public MainForm()
    {
        Text = "Air Printer Link";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1240, 860);
        MinimumSize = new Size(980, 660);
        Icon = TryLoadIcon();
        ShowInTaskbar = true;

        // Match the theme background to avoid a white/black flash while WebView2 boots.
        var theme = "light";
        try { theme = ConfigStore.Load().Settings.Theme; } catch { }
        BackColor = theme == "dark" ? Color.FromArgb(21, 23, 28) : Color.FromArgb(244, 246, 250);

        _web.Dock = DockStyle.Fill;
        _web.DefaultBackgroundColor = BackColor;
        Controls.Add(_web);

        _shareItem = new ToolStripMenuItem("Приостановить общий доступ", null, (_, _) => ToggleSharing());
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Открыть Air Printer Link", null, (_, _) => ShowWindow()));
        menu.Items.Add(_shareItem);
        menu.Items.Add(new ToolStripMenuItem("Перезапустить службу", null, (_, _) => RestartService()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Выход", null, (_, _) => ExitApp()));

        _tray = new NotifyIcon
        {
            Text = "Air Printer Link",
            Visible = true,
            Icon = Icon ?? SystemIcons.Application,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => ShowWindow();

        _ipc.LineReceived += OnIpcLine;
        _ipc.ConnectedChanged += OnIpcConnectedChanged;
        Load += OnLoad;
        FormClosing += OnFormClosing;
        RestoreWindowBounds();
    }

    private async void OnLoad(object? sender, EventArgs e)
    {
        ApplyRounding();
        MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;

        try
        {
            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirPrintLink", "WebView2");
            Directory.CreateDirectory(userData);

            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await _web.EnsureCoreWebView2Async(env);

            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = true;

            var webuiPath = Path.Combine(AppContext.BaseDirectory, "webui");
            core.SetVirtualHostNameToFolderMapping("app.local", webuiPath, CoreWebView2HostResourceAccessKind.Allow);
            core.WebMessageReceived += OnWebMessage;
            _web.Source = new Uri("https://app.local/index.html");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Не удалось запустить WebView2. Установите среду выполнения Microsoft Edge WebView2.\n\n" + ex.Message,
                "Air Printer Link", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        _ipc.Start();

        // Keep the logon autostart entry in sync with the persisted setting.
        try { Autostart.Apply(ConfigStore.Load().Settings.Autostart); } catch { }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string msg;
        try { msg = e.TryGetWebMessageAsString(); }
        catch { return; }
        if (string.IsNullOrEmpty(msg)) return;

        string? method = null;
        try { using var d = JsonDocument.Parse(msg); method = d.RootElement.GetProperty("method").GetString(); }
        catch { }

        if (method is not null && method.StartsWith("window.", StringComparison.Ordinal))
        {
            HandleWindowCommand(method);
            return;
        }
        _ = _ipc.SendAsync(msg);
    }

    private void HandleWindowCommand(string method)
    {
        var action = method["window.".Length..];

        if (action.StartsWith("resize-", StringComparison.Ordinal))
        {
            if (WindowState == FormWindowState.Normal &&
                HitTestByEdge.TryGetValue(action["resize-".Length..], out var ht))
            {
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, ht, 0);
            }
            return;
        }

        switch (action)
        {
            case "minimize":
                WindowState = FormWindowState.Minimized;
                break;
            case "maximize":
                MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
                WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                break;
            case "close":
                HideToTray();
                break;
            case "drag":
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
                break;
            case "autostart-on":
                Autostart.Enable();
                break;
            case "autostart-off":
                Autostart.Disable();
                break;
            case "restart-service":
                RestartService();
                break;
        }
    }

    /// <summary>Notifies the web UI whether the background service is reachable over the pipe.</summary>
    private void OnIpcConnectedChanged(bool connected)
    {
        if (!IsHandleCreated) return;
        try
        {
            BeginInvoke(() =>
            {
                try
                {
                    _web.CoreWebView2?.PostWebMessageAsString(
                        JsonSerializer.Serialize(new { @event = "conn", data = new { connected } }));
                }
                catch { }
            });
        }
        catch { /* handle destroyed during shutdown */ }
    }

    /// <summary>
    /// Starts/restarts the Windows service. The per-machine service can only be controlled by an
    /// administrator, so this shells out elevated (UAC prompt). Used after the service was stopped
    /// or killed (e.g. from Task Manager), when the in-app pause/resume can no longer reach it.
    /// </summary>
    private static void RestartService()
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", "/c net stop AirPrintLink & net start AirPrintLink")
            {
                UseShellExecute = true,
                Verb = "runas",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            Process.Start(psi);
        }
        catch { /* user declined the elevation prompt */ }
    }

    private void OnIpcLine(string line)
    {
        // Keep the tray label in sync with the run state pushed by the service.
        if (line.Contains("\"status\"", StringComparison.Ordinal))
        {
            try
            {
                using var d = JsonDocument.Parse(line);
                if (d.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("running", out var r))
                    _running = r.GetBoolean();
            }
            catch { }
        }

        if (!IsHandleCreated) return;
        try
        {
            BeginInvoke(() =>
            {
                _shareItem.Text = _running ? "Приостановить общий доступ" : "Возобновить общий доступ";
                try { _web.CoreWebView2?.PostWebMessageAsString(line); } catch { }
            });
        }
        catch { /* handle destroyed during shutdown */ }
    }

    private void ToggleSharing() =>
        _ = _ipc.SendAsync(JsonSerializer.Serialize(new { id = 0, method = _running ? "service.stop" : "service.start" }));

    private void ShowWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void HideToTray() => Hide();

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        PersistBounds();
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
        }
    }

    private void ExitApp()
    {
        _exiting = true;
        PersistBounds();
        _tray.Visible = false;
        _ipc.Dispose();
        Application.Exit();
    }

    private static string BoundsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirPrintLink", "window.json");

    private void PersistBounds()
    {
        try
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            Directory.CreateDirectory(Path.GetDirectoryName(BoundsPath)!);
            File.WriteAllText(BoundsPath, JsonSerializer.Serialize(new[] { b.X, b.Y, b.Width, b.Height }));
        }
        catch { }
    }

    private void RestoreWindowBounds()
    {
        try
        {
            if (!File.Exists(BoundsPath)) return;
            var v = JsonSerializer.Deserialize<int[]>(File.ReadAllText(BoundsPath));
            if (v is { Length: 4 })
            {
                var r = new Rectangle(v[0], v[1], Math.Max(v[2], MinimumSize.Width), Math.Max(v[3], MinimumSize.Height));
                if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)))
                {
                    StartPosition = FormStartPosition.Manual;
                    Bounds = r;
                }
            }
        }
        catch { }
    }

    private void ApplyRounding()
    {
        try
        {
            int pref = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(Handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref pref, sizeof(int));
        }
        catch { }
    }

    private static Icon? TryLoadIcon()
    {
        try
        {
            var p = Path.Combine(AppContext.BaseDirectory, "airprinterlink.ico");
            return File.Exists(p) ? new Icon(p) : null;
        }
        catch { return null; }
    }
}
