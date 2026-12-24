using Forms = System.Windows.Forms;

namespace Deck.App.Platform;

/// <summary>The icon beside the clock.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly System.Drawing.Icon plain = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;
    private readonly System.Drawing.Icon marked;
    private readonly Forms.ToolStripItem stopItem;

    public TrayIcon(Action open, Action settings, Action<bool> pause, Action stop, Action exit)
    {
        marked = WithDot(plain);
        var paused = new Forms.ToolStripMenuItem("Pause edge trigger") { CheckOnClick = true };
        paused.CheckedChanged += (_, _) => pause(paused.Checked);
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => open());
        menu.Items.Add("Settings", null, (_, _) => settings());
        stopItem = menu.Items.Add("Stop clicking and moving", null, (_, _) => stop());
        stopItem.Enabled = false;
        menu.Items.Add(paused);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());

        icon = new Forms.NotifyIcon
        {
            Text = "Deck",
            Icon = plain,
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                open();
        };
    }

    /// <summary>Shows that a tool is running, or with null that none is.</summary>
    public void ShowRunning(string? summary)
    {
        stopItem.Enabled = summary is not null;
        icon.Icon = summary is null ? plain : marked;
        icon.Text = summary is null ? "Deck" : $"Deck: {summary}";
    }

    /// <summary>For news from an app, rather than a problem.</summary>
    public void Tell(string title, string message) => icon.ShowBalloonTip(10_000, title, message.Length == 0 ? " " : message, Forms.ToolTipIcon.None);

    public void Notify(string title, string message) => icon.ShowBalloonTip(10_000, title, message, Forms.ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
        plain.Dispose();
        var handle = marked.Handle;
        marked.Dispose();
        NativeMethods.DestroyIcon(handle);
    }

    private static System.Drawing.Icon WithDot(System.Drawing.Icon icon)
    {
        using var picture = icon.ToBitmap();
        using (var canvas = System.Drawing.Graphics.FromImage(picture))
        {
            canvas.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var size = picture.Width * 0.5f;
            var left = picture.Width - size - 1;
            canvas.FillEllipse(System.Drawing.Brushes.White, left, left, size, size);
            canvas.FillEllipse(System.Drawing.Brushes.OrangeRed, left + 2, left + 2, size - 4, size - 4);
        }

        return System.Drawing.Icon.FromHandle(picture.GetHicon());
    }
}
