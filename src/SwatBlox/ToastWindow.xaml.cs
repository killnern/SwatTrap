using System.Windows;
using System.Windows.Threading;

namespace SwatBlox;

/// <summary>Небольшое уведомление в правом нижнем углу, исчезает само.</summary>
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
            Left = area.Right - ActualWidth - 8;
            Top = area.Bottom - ActualHeight - 8;
        };

        var timer = new DispatcherTimer { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Close();
        };
        timer.Start();
    }

    public static void Show(string title, string body) =>
        new ToastWindow(title, body, TimeSpan.FromSeconds(7)).Show();
}
