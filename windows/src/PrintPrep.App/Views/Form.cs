using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PrintPrep.App.Views;

/// <summary>
/// Builds a settings panel in code, the way the Android editor is built in Compose: each control
/// reads its value with a getter and writes it with a setter. <see cref="Refresh"/> re-reads every
/// value after any change, without echoing back to the setters.
/// </summary>
public sealed class Form
{
    private readonly List<Action> refreshers = [];
    private bool refreshing;

    public StackPanel Panel { get; } = new() { Margin = new Thickness(18, 14, 18, 24) };

    public static Brush MutedBrush => (Brush)Application.Current.FindResource("Muted");

    public void Refresh()
    {
        refreshing = true;
        try
        {
            foreach (var r in refreshers) r();
        }
        finally
        {
            refreshing = false;
        }
    }

    private void Add(FrameworkElement element, Func<bool>? visible)
    {
        Panel.Children.Add(element);
        if (visible != null) refreshers.Add(() => element.Visibility = visible() ? Visibility.Visible : Visibility.Collapsed);
    }

    private static StackPanel Group(string label)
    {
        var group = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        group.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        return group;
    }

    public void Heading(string text, Func<bool>? visible = null) =>
        Add(new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 10) }, visible);

    public TextBlock Hint(string text, Func<bool>? visible = null)
    {
        var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = MutedBrush, FontSize = 12, Margin = new Thickness(0, -8, 0, 16) };
        Add(tb, visible);
        return tb;
    }

    /// <summary>A hint whose text is worked out on each refresh; hidden when it is null.</summary>
    public void DynamicHint(Func<string?> text, bool boxed = false)
    {
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        FrameworkElement element = tb;
        if (boxed)
        {
            element = new Border
            {
                Child = tb,
                Background = (Brush)Application.Current.FindResource("AccentSoft"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 16),
            };
        }
        else
        {
            tb.Foreground = MutedBrush;
            tb.Margin = new Thickness(0, -8, 0, 16);
        }
        Panel.Children.Add(element);
        refreshers.Add(() =>
        {
            var t = text();
            tb.Text = t ?? "";
            element.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
        });
    }

    /// <summary>A row of chips, one per option; the current one is highlighted.</summary>
    public void Choice<T>(string label, IReadOnlyList<T> options, Func<T, string> name, Func<T> get, Action<T> set,
        Func<bool>? visible = null)
    {
        var group = Group(label);
        var wrap = new WrapPanel();
        var groupName = "g" + Guid.NewGuid().ToString("N");
        var chip = (Style)Application.Current.FindResource("Chip");
        var buttons = new List<(RadioButton Button, T Option)>();
        foreach (var option in options)
        {
            var rb = new RadioButton { Content = name(option), GroupName = groupName, Style = chip };
            rb.Checked += (_, _) =>
            {
                if (!refreshing) set(option);
            };
            wrap.Children.Add(rb);
            buttons.Add((rb, option));
        }
        group.Children.Add(wrap);
        Add(group, visible);
        refreshers.Add(() =>
        {
            var current = get();
            foreach (var (rb, option) in buttons) rb.IsChecked = EqualityComparer<T>.Default.Equals(option, current);
        });
    }

    /// <summary>Like <see cref="Choice{T}"/>, for a list that can change (e.g. the printer driver's own options).</summary>
    public void DynamicChoice(string label, Func<IReadOnlyList<string>> options, Func<string?> get, Action<string> set,
        Func<bool>? visible = null)
    {
        var group = Group(label);
        var wrap = new WrapPanel();
        group.Children.Add(wrap);
        Add(group, visible);
        var groupName = "g" + Guid.NewGuid().ToString("N");
        var chip = (Style)Application.Current.FindResource("Chip");
        var shown = new List<string>();
        var buttons = new List<(RadioButton Button, string Option)>();
        refreshers.Add(() =>
        {
            var now = options();
            if (!now.SequenceEqual(shown))
            {
                shown = now.ToList();
                wrap.Children.Clear();
                buttons.Clear();
                foreach (var option in shown)
                {
                    var rb = new RadioButton { Content = option, GroupName = groupName, Style = chip };
                    rb.Checked += (_, _) =>
                    {
                        if (!refreshing) set(option);
                    };
                    wrap.Children.Add(rb);
                    buttons.Add((rb, option));
                }
            }
            var current = get();
            foreach (var (rb, option) in buttons) rb.IsChecked = option == current;
        });
    }

    public void Switch(string label, Func<bool> get, Action<bool> set, string? hint = null,
        Func<bool>? visible = null, Func<bool>? enabled = null)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var cb = new CheckBox
        {
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        cb.Checked += (_, _) =>
        {
            if (!refreshing) set(true);
        };
        cb.Unchecked += (_, _) =>
        {
            if (!refreshing) set(false);
        };
        panel.Children.Add(cb);
        if (hint != null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = hint, TextWrapping = TextWrapping.Wrap, Foreground = MutedBrush, FontSize = 12, Margin = new Thickness(20, 2, 0, 0),
            });
        }
        Add(panel, visible);
        refreshers.Add(() =>
        {
            cb.IsChecked = get();
            if (enabled != null) panel.IsEnabled = enabled();
        });
    }

    public void Slider(string label, double min, double max, double step, Func<double> get, Action<double> set,
        Func<double, string> format, Func<bool>? visible = null)
    {
        var group = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        var header = new DockPanel();
        var value = new TextBlock { Foreground = MutedBrush };
        DockPanel.SetDock(value, Dock.Right);
        header.Children.Add(value);
        header.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
        var slider = new Slider
        {
            Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5,
            TickFrequency = step, IsSnapToTickEnabled = true, Margin = new Thickness(0, 6, 0, 0),
        };
        slider.ValueChanged += (_, e) =>
        {
            value.Text = format(e.NewValue);
            if (!refreshing) set(e.NewValue);
        };
        group.Children.Add(header);
        group.Children.Add(slider);
        Add(group, visible);
        refreshers.Add(() =>
        {
            var v = get();
            slider.Value = v;
            value.Text = format(v);
        });
    }

    /// <summary>− N + for a whole number.</summary>
    public void Stepper(string label, int min, int max, Func<int> get, Action<int> set, Func<bool>? visible = null)
    {
        var group = Group(label);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var minus = new Button { Content = "−", Width = 36, Padding = new Thickness(0) };
        var plus = new Button { Content = "+", Width = 36, Padding = new Thickness(0) };
        var value = new TextBlock { MinWidth = 44, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 15 };
        minus.Click += (_, _) => set(Math.Max(min, get() - 1));
        plus.Click += (_, _) => set(Math.Min(max, get() + 1));
        row.Children.Add(minus);
        row.Children.Add(value);
        row.Children.Add(plus);
        group.Children.Add(row);
        Add(group, visible);
        refreshers.Add(() =>
        {
            var v = get();
            value.Text = v.ToString(System.Globalization.CultureInfo.CurrentCulture);
            minus.IsEnabled = v > min;
            plus.IsEnabled = v < max;
        });
    }

    /// <summary>A one-line text field; <paramref name="error"/> shows under it in red, else <paramref name="hint"/>.</summary>
    public void Text(string label, Func<string> get, Action<string> set, Func<string?> error, string hint, Func<bool>? visible = null)
    {
        var group = Group(label);
        var box = new TextBox { Padding = new Thickness(6, 4, 6, 4) };
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        box.TextChanged += (_, _) =>
        {
            if (!refreshing) set(box.Text);
        };
        group.Children.Add(box);
        group.Children.Add(note);
        Add(group, visible);
        refreshers.Add(() =>
        {
            var v = get();
            if (box.Text != v) box.Text = v;
            var e = error();
            note.Text = e ?? hint;
            note.Foreground = e != null ? Brushes.Firebrick : MutedBrush;
        });
    }

    public Button Button(string text, Action onClick, Func<bool>? enabled = null, Func<bool>? visible = null)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) };
        button.Click += (_, _) => onClick();
        Add(button, visible);
        if (enabled != null) refreshers.Add(() => button.IsEnabled = enabled());
        return button;
    }

    /// <summary>Any other element, with its own refresh.</summary>
    public void Custom(FrameworkElement element, Action? refresh = null, Func<bool>? visible = null)
    {
        Add(element, visible);
        if (refresh != null) refreshers.Add(refresh);
    }
}
