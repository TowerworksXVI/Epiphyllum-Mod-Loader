using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EpiphyllumModLoader.App.ViewModels;

namespace EpiphyllumModLoader.App.Views;

/// <summary>
/// The question asked when GPU skinning is off, at first launch or when mods can use it: turn it on, not now, or
/// don't ask again. Code-built like <see cref="ConfirmWindow"/>. Enter turns it on; Esc and the title-bar X
/// are "Not now".
/// </summary>
public sealed class GpuSkinningPrompt : Window
{
    private GpuSkinningPrompt(string who)
    {
        Title = Strings.GpuPromptTitle;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (Application.Current?.TryFindResource("HudBgBrush", out var bg) == true && bg is IBrush b)
            Background = b;

        string body = Strings.GpuPromptQuestion(who);

        var turnOn = new Button { Content = Strings.GpuTurnOn, IsDefault = true, Padding = new Thickness(16, 6) };
        var notNow = new Button { Content = Strings.GpuNotNow, IsCancel = true, Padding = new Thickness(16, 6) };
        var never = new Button { Content = Strings.GpuDontAskAgain, Padding = new Thickness(16, 6) };
        turnOn.Classes.Add("primary");
        turnOn.Click += (_, _) => Close(GpuSkinningChoice.TurnOn);
        notNow.Click += (_, _) => Close(GpuSkinningChoice.NotNow);
        never.Click += (_, _) => Close(GpuSkinningChoice.DontAskAgain);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap },
                new DockPanel
                {
                    LastChildFill = false,
                    Children = { never, Right(notNow, turnOn) },
                },
            },
        };
    }

    private static StackPanel Right(params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        DockPanel.SetDock(row, Dock.Right);
        foreach (var b in buttons) row.Children.Add(b);
        return row;
    }

    /// <summary>Ask modally over <paramref name="owner"/> about the mods named. Closing the window any other
    /// way answers "Not now".</summary>
    public static Task<GpuSkinningChoice> Show(Window owner, GpuSkinningRequest request) =>
        Ask(owner, Describe(request));

    internal static string Describe(GpuSkinningRequest request)
    {
        var lines = new List<string>();
        if (request.Required is { Count: > 0 } required)
            lines.Add(required.Count == 1
                ? Strings.GpuPromptOne(required[0])
                : Strings.GpuPromptMany(required.Count, MainWindow.Quoted(required)));
        if (request.Optional is { Count: > 0 } optional)
            lines.Add(optional.Count == 1
                ? Strings.GpuPromptOptionalOne(optional[0])
                : Strings.GpuPromptOptionalMany(optional.Count, MainWindow.Quoted(optional)));
        return string.Join("\n\n", lines);
    }

    /// <summary>Ask modally over <paramref name="owner"/> the one-time launch question, which names no mods.</summary>
    public static Task<GpuSkinningChoice> ShowAtLaunch(Window owner) => Ask(owner, Strings.GpuPromptFirstRun);

    private static async Task<GpuSkinningChoice> Ask(Window owner, string who)
    {
        var answer = await new GpuSkinningPrompt(who).ShowDialog<GpuSkinningChoice?>(owner);
        return answer ?? GpuSkinningChoice.NotNow;
    }
}
