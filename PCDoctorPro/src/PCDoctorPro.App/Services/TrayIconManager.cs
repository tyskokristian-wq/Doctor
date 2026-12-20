using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;

namespace PCDoctorPro.App.Services;

/// <summary>System tray icon with show/exit menu. No hidden autostart: the icon
/// only minimizes the running app; autostart is opt-in via settings.</summary>
public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ILogger<TrayIconManager> _log;
    private bool _disposed;

    public TrayIconManager(ILogger<TrayIconManager> log)
    {
        _log = log;
        _icon = new NotifyIcon
        {
            Text = "PC Doctor Pro",
            Visible = false,
            ContextMenuStrip = new ContextMenuStrip(),
        };
        try
        {
            using var stream = System.Windows.Application.GetResourceStream(
                new Uri("Assets/AppIcon.ico", UriKind.Relative))?.Stream;
            if (stream is not null) _icon.Icon = new Icon(stream);
        }
        catch (Exception ex) { _log.LogDebug(ex, "Tray icon load failed"); }
        _icon.ContextMenuStrip.Items.Add("Open", null, (_, _) => ShowMain());
        _icon.ContextMenuStrip.Items.Add("Exit", null, (_, _) => ExitApp());
        _icon.DoubleClick += (_, _) => ShowMain();
    }

    public void Show() => _icon.Visible = true;
    public void Hide() => _icon.Visible = false;

    public void Notify(string title, string message)
    {
        try { _icon.ShowBalloonTip(4000, title, message, ToolTipIcon.Info); }
        catch { /* Best-effort cleanup path: must never throw. */ }
    }

    private static void ShowMain()
    {
        var main = System.Windows.Application.Current.MainWindow;
        if (main is null) return;
        main.Show();
        main.WindowState = WindowState.Normal;
        main.Activate();
    }

    private static void ExitApp() => System.Windows.Application.Current.Shutdown();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
