using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SwatBlox;

/// <summary>Маленькое окно «введите текст».</summary>
public sealed class PromptWindow : Window
{
    private readonly TextBox _input;

    private PromptWindow(Window owner, string title, string label, string initial)
    {
        Owner = owner;
        Title = title;
        Width = 360;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Bg");

        _input = new TextBox
        {
            Text = initial,
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(0, 6, 0, 12),
            Background = (Brush)Application.Current.FindResource("Panel"),
            Foreground = (Brush)Application.Current.FindResource("Text"),
            BorderBrush = (Brush)Application.Current.FindResource("Line"),
            CaretBrush = (Brush)Application.Current.FindResource("Text"),
        };

        var ok = new Button { Content = "OK", IsDefault = true, Style = (Style)Application.Current.FindResource("PrimaryButton") };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Отмена", IsCancel = true, Style = (Style)Application.Current.FindResource("Button"), Margin = new Thickness(8, 0, 0, 0) };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock { Text = label });
        root.Children.Add(_input);
        root.Children.Add(buttons);
        Content = root;

        Loaded += (_, _) =>
        {
            _input.Focus();
            _input.SelectAll();
            Keyboard.Focus(_input);
        };
    }

    /// <returns>Введённый текст или null, если нажали «Отмена».</returns>
    public static string? Ask(Window owner, string title, string label, string initial = "")
    {
        var window = new PromptWindow(owner, title, label, initial);
        return window.ShowDialog() == true ? window._input.Text : null;
    }
}
