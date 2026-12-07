using SwatTrap.Core;
using SwatTrap.Core.Activity;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace SwatTrap;

/// <summary>
/// Значок SwatTrap в трее: клик открывает окно, меню — «Играть», последние игры, выход.
/// Живёт, пока работает процесс SwatTrap (в том числе когда окно спрятано на время игры).
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _recent;

    public TrayIcon()
    {
        _menu = new Forms.ContextMenuStrip
        {
            Renderer = new DarkRenderer(),
            ShowImageMargin = false,
            Font = new Drawing.Font("Segoe UI", 9.5f),
        };
        var open = new Forms.ToolStripMenuItem("Открыть SwatTrap") { Font = new Drawing.Font("Segoe UI", 9.5f, Drawing.FontStyle.Bold) };
        open.Click += (_, _) => App.Current.ShowMain();
        var play = new Forms.ToolStripMenuItem("Играть");
        play.Click += (_, _) => _ = App.Current.LaunchFromTrayAsync(null);
        _recent = new Forms.ToolStripMenuItem("Последние игры");
        var exit = new Forms.ToolStripMenuItem("Выйти из SwatTrap");
        exit.Click += (_, _) => App.Current.ExitAll();
        _menu.Items.AddRange(new Forms.ToolStripItem[] { open, new Forms.ToolStripSeparator(), play, _recent, new Forms.ToolStripSeparator(), exit });
        _menu.Opening += (_, _) => FillRecent();
        foreach (Forms.ToolStripItem item in _menu.Items) item.ForeColor = Drawing.Color.FromArgb(242, 242, 242);

        _icon = new Forms.NotifyIcon
        {
            Text = "SwatTrap",
            Icon = LoadIcon(),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) App.Current.ShowMain(); };
    }

    private static Drawing.Icon LoadIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe != null && Drawing.Icon.ExtractAssociatedIcon(exe) is { } icon)
                return icon;
        }
        catch (Exception ex)
        {
            Log.Write($"Значок трея: {ex.Message}");
        }
        return Drawing.SystemIcons.Application;
    }

    /// <summary>До пяти разных игр из истории, свежие сверху.</summary>
    private void FillRecent()
    {
        _recent.DropDownItems.Clear();
        var games = GameHistory.Load()
            .GroupBy(h => h.PlaceId)
            .Select(g => g.First())
            .Take(5)
            .ToList();
        foreach (var h in games)
        {
            var item = new Forms.ToolStripMenuItem(h.Name ?? $"Место {h.PlaceId}") { ForeColor = Drawing.Color.FromArgb(242, 242, 242) };
            var uri = h.GameUri;
            item.Click += (_, _) => _ = App.Current.LaunchFromTrayAsync(uri);
            _recent.DropDownItems.Add(item);
        }
        _recent.Enabled = games.Count > 0;
        if (_recent.DropDown is Forms.ToolStripDropDownMenu dd)
        {
            dd.ShowImageMargin = false;
            dd.Renderer = _menu.Renderer;
        }
    }

    public void Notify(string title, string text) =>
        _icon.ShowBalloonTip(3000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }

    /// <summary>Чёрное меню в стиле SwatTrap.</summary>
    private sealed class DarkRenderer : Forms.ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Drawing.Color.FromArgb(242, 242, 242) : Drawing.Color.FromArgb(120, 120, 120);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Drawing.Color.FromArgb(200, 200, 200);
            base.OnRenderArrow(e);
        }
    }

    private sealed class DarkColors : Forms.ProfessionalColorTable
    {
        private static readonly Drawing.Color Bg = Drawing.Color.FromArgb(14, 14, 14);
        private static readonly Drawing.Color Hover = Drawing.Color.FromArgb(40, 40, 40);
        private static readonly Drawing.Color Line = Drawing.Color.FromArgb(48, 48, 48);
        public override Drawing.Color ToolStripDropDownBackground => Bg;
        public override Drawing.Color MenuBorder => Line;
        public override Drawing.Color MenuItemBorder => Hover;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
        public override Drawing.Color MenuItemPressedGradientBegin => Hover;
        public override Drawing.Color MenuItemPressedGradientEnd => Hover;
        public override Drawing.Color ImageMarginGradientBegin => Bg;
        public override Drawing.Color ImageMarginGradientMiddle => Bg;
        public override Drawing.Color ImageMarginGradientEnd => Bg;
        public override Drawing.Color SeparatorDark => Line;
        public override Drawing.Color SeparatorLight => Bg;
    }
}
