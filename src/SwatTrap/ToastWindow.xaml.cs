using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SwatTrap;

/// <summary>Уведомление из чёрного стекла в правом нижнем углу: выезжает, светится, исчезает само.</summary>
public partial class ToastWindow : Window
{
    public ToastWindow(string title, string body, TimeSpan duration)
    {
        InitializeComponent();
        TitleText.Text = title;
        BodyText.Text = body;

        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth;
            var top = area.Bottom - ActualHeight;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(TopProperty, new DoubleAnimation(top + 40, top, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)));
        };

        var timer = new DispatcherTimer { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(320));
            fade.Completed += (_, _) => Close();
            BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }

    public static void Show(string title, string body) =>
        new ToastWindow(title, body, TimeSpan.FromSeconds(7)).Show();
}
