using KlarBlock.Core;

namespace KlarBlock.App;

/// <summary>
/// Läuft im Hintergrund des angemeldeten Benutzers (Autostart), zeigt das Schild-Symbol,
/// die Einrichtung beim ersten Start und das Nerv-Popup bei jedem Versuch.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int PopupPauseSeconds = 20;

    private readonly NotifyIcon _icon;
    private readonly SynchronizationContext _ui;
    private readonly CancellationTokenSource _stop = new();
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 30_000 };
    private NagForm? _nag;
    private StatusForm? _statusForm;
    private DateTime _lastNagClosed = DateTime.MinValue;
    private bool? _wasPaused;

    public static int Run(bool openStatus)
    {
        using var mutex = new Mutex(true, @"Local\KlarBlock.Tray", out var first);
        if (!first)
        {
            // Läuft schon: nur das Statusfenster öffnen lassen
            if (openStatus) System.Diagnostics.Process.Start(Environment.ProcessPath!, "--status-only");
            return 0;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.Run(new TrayApp(openStatus));
        return 0;
    }

    private TrayApp(bool openStatus)
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Status öffnen", null, (_, _) => ShowStatus());
        _icon = new NotifyIcon { Icon = SystemIcons.Shield, Text = "KlarBlock", Visible = true, ContextMenuStrip = menu };
        _icon.DoubleClick += (_, _) => ShowStatus();

        ServiceClient.ListenForEvents(e => _ui.Post(_ => OnBlocked(e), null), _stop.Token);
        _poll.Tick += (_, _) => Poll();
        _poll.Start();

        _ui.Post(_ =>
        {
            var status = ServiceClient.Status();
            if (status is null)
                _icon.ShowBalloonTip(8000, "KlarBlock", "Der KlarBlock-Dienst läuft nicht. Starte den PC neu.", ToolTipIcon.Warning);
            else if (!status.SetupDone) RunSetup();
            else if (openStatus) ShowStatus();
            Poll();
        }, null);
    }

    private void RunSetup()
    {
        using var setup = new SetupForm();
        setup.ShowDialog();
    }

    private void ShowStatus()
    {
        var s = ServiceClient.Status();
        if (s is { SetupDone: false }) { RunSetup(); return; }
        if (_statusForm is { IsDisposed: false }) { _statusForm.Activate(); return; }
        _statusForm = new StatusForm();
        _statusForm.Show();
    }

    private void Poll()
    {
        var s = ServiceClient.Status();
        if (s is null) return;
        if (s.UninstallConfirmed) { _icon.Text = "KlarBlock (deaktiviert)"; return; }
        if (_wasPaused is { } was && was != s.Paused)
        {
            _icon.ShowBalloonTip(6000, "KlarBlock", s.Paused
                ? $"Deine Pause läuft bis {s.PauseEndsAt?.ToLocalTime():HH:mm} Uhr."
                : "Die Pause ist vorbei. KlarBlock sperrt wieder.", ToolTipIcon.Info);
        }
        _wasPaused = s.Paused;
        _icon.Text = s.Paused ? "KlarBlock (Pause)" : "KlarBlock (aktiv)";
    }

    private void OnBlocked(BlockedEvent e)
    {
        if (_nag is { IsDisposed: false }) return;
        if ((DateTime.Now - _lastNagClosed).TotalSeconds < PopupPauseSeconds) return;
        var status = ServiceClient.Status();
        if (status is null) return;
        _nag = new NagForm(status, e);
        _nag.FormClosed += (_, _) => _lastNagClosed = DateTime.Now;
        _nag.Show();
        _nag.Activate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stop.Cancel();
            _poll.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
        }
        base.Dispose(disposing);
    }
}
