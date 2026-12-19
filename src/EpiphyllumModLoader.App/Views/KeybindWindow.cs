using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using EpiphyllumModLoader.App.ViewModels;

namespace EpiphyllumModLoader.App.Views;

internal sealed class KeybindWindow : Window
{
    public KeybindWindow(KeybindRow row, MainWindowViewModel vm)
    {
        Title = Strings.KeybindChange;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (Application.Current?.TryFindResource("HudBgBrush", out var bg) == true && bg is IBrush b)
            Background = b;

        string? shortcut = null;
        var value = new TextBlock { FontSize = 18, FontWeight = FontWeight.SemiBold, Text = row.Keys };
        var warning = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#FFAC66"), IsVisible = false };
        var save = new Button { Content = Strings.KeybindSave, Classes = { "primary" }, IsEnabled = false };
        var cancel = new Button { Content = Strings.CancelButton, IsCancel = true };
        cancel.Click += (_, _) => Close();
        save.Click += (_, _) => Close(shortcut);
        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 12,
            Children =
            {
                new TextBlock { Text = Strings.KeybindPress(row.Keys), TextWrapping = TextWrapping.Wrap },
                value, warning,
                new TextBlock { Text = Strings.KeybindLocal, FontSize = 12, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { cancel, save },
                },
            },
        };

        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
            if (e.Key == Key.Tab || (e.Key == Key.Enter && (cancel.IsFocused || save.IsFocused))) return;
            if (e.Key == Key.F4 && e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
            e.Handled = true;
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

            shortcut = Capture(e.Key, e.KeyModifiers);
            var choice = shortcut is null ? null : vm.PreviewKeybind(row, shortcut);
            value.Text = choice?.Keys ?? row.Keys;
            save.IsEnabled = choice is { InUse: false };
            warning.Text = shortcut is null ? Strings.KeybindUnsupported :
                choice is { InUse: true } ? Strings.KeybindTaken :
                choice is not null ? KeybindRow.AlsoUsedBy(choice.SharedWith, choice.UsedByApp) : "";
            warning.IsVisible = !string.IsNullOrEmpty(warning.Text);
        }, RoutingStrategies.Tunnel);
    }

    internal static string? Capture(Key key, KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Meta)) return null;
        string? name = key switch
        {
            >= Key.A and <= Key.Z or >= Key.F1 and <= Key.F24 or >= Key.NumPad0 and <= Key.NumPad9
                => key.ToString().ToUpperInvariant(),
            >= Key.D0 and <= Key.D9 => (key - Key.D0).ToString(),
            Key.Space or Key.Home or Key.End or Key.Insert or Key.Delete or Key.Up or Key.Down or Key.Left
                or Key.Right or Key.Add or Key.Subtract or Key.Multiply or Key.Divide or Key.Decimal
                => key.ToString().ToUpperInvariant(),
            Key.Enter => "ENTER", Key.Back => "BACKSPACE", Key.PageUp => "PRIOR", Key.PageDown => "NEXT",
            Key.OemSemicolon => "SEMICOLON", Key.OemPlus => "EQUALS", Key.OemComma => "COMMA",
            Key.OemMinus => "MINUS", Key.OemPeriod => "PERIOD", Key.OemQuestion => "SLASH",
            Key.OemTilde => "VK_OEM_3", Key.OemOpenBrackets => "VK_OEM_4", Key.OemPipe => "BACKSLASH",
            Key.OemCloseBrackets => "VK_OEM_6", Key.OemQuotes => "QUOTE", Key.OemBackslash => "VK_OEM_102",
            _ => null,
        };
        if (name is null) return null;
        return (modifiers.HasFlag(KeyModifiers.Control) ? "CTRL " : "")
             + (modifiers.HasFlag(KeyModifiers.Alt) ? "ALT " : "")
             + (modifiers.HasFlag(KeyModifiers.Shift) ? "SHIFT " : "") + name;
    }
}
