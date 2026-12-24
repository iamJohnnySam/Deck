using Forms = System.Windows.Forms;

namespace Deck.App.Platform;

/// <summary>The icon beside the clock.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;

    public TrayIcon(Action open, Action settings, Action<bool> pause, Action exit)
    {
        var paused = new Forms.ToolStripMenuItem("Pause edge trigger") { CheckOnClick = true };
        paused.CheckedChanged += (_, _) => pause(paused.Checked);
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => open());
        menu.Items.Add("Settings", null, (_, _) => settings());
        menu.Items.Add(paused);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());

        icon = new Forms.NotifyIcon
        {
            Text = "Deck",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                open();
        };
    }

    /// <summary>For news from an app, rather than a problem.</summary>
    public void Tell(string title, string message) => icon.ShowBalloonTip(10_000, title, message.Length == 0 ? " " : message, Forms.ToolTipIcon.None);

    public void Notify(string title, string message) => icon.ShowBalloonTip(10_000, title, message, Forms.ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
    }
}
