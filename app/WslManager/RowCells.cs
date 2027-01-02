using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>What a Linux does now. Where it can be started or stopped the whole state is a button, and the sign behind the words says which of both a press does.
/// While work runs on it, the state shows that work with its own button to stop it. Then the state around it is no button, or one press would do both.</summary>
internal sealed class StateCell : Grid
{
    private readonly Button press = new() { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(-9, 0, 0, 0) };
    private readonly Symbol next = new() { Width = 16, Height = 16, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel inside = new() { Orientation = Orientation.Horizontal };
    public RowState State { get; } = new() { VerticalAlignment = VerticalAlignment.Center };

    private LinuxRow? shown;

    public StateCell(Command change)
    {
        press.SetResourceReference(StyleProperty, "Quiet");
        press.FontWeight = FontWeights.Normal;
        press.Click += async (_, _) => await change.Run(press);
        press.Content = inside;
        Children.Add(press);
    }

    private Jsy.Desktop.Job? waitsFor;

    /// <param name="job">The work on this Linux, whether it runs still or not.</param>
    public void Show(LinuxRow row, Jsy.Desktop.Job? job)
    {
        bool works = job is { IsActive: true };
        if (works && waitsFor != job) _ = After(job!);
        waitsFor = works ? job : null;
        shown = row;
        bool can = !works && row.Now is (RowNow.Running or RowNow.Ready);
        (State.Parent as Panel)?.Children.Remove(State);
        inside.Children.Clear();
        press.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        if (!can) { Children.Add(State); return; }
        inside.Children.Add(State);
        inside.Children.Add(next);
        next.Glyph = row.Now == RowNow.Running ? "stop" : "start";
        string words = Lang.Say(row.Now == RowNow.Running ? "do.stop" : "do.start", row.Name);
        press.ToolTip = words;
        AutomationProperties.SetName(press, State.Label + ", " + words);
    }

    /// <summary>The button comes back with the end of the work, also when the list does not change then.</summary>
    private async Task After(Jsy.Desktop.Job job)
    {
        await job.Ended;
        if (waitsFor == job && shown is { } row) Show(row, null);
    }
}

/// <summary>The terminal and a backup as signs, or the one button with words that a Linux needs which can't start.</summary>
internal sealed class ActCell : Grid
{
    private readonly Button words;
    private readonly Command backup;
    private readonly Grid named = new();
    private readonly StackPanel signs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

    public ActCell(Command act, Command backup, Command ssh)
    {
        (this.backup, words) = (backup, act.Button());
        foreach (var button in (Button[])[act.SymbolButton(Look.Usual), backup.SymbolButton(), ssh.SymbolButton()])
        {
            button.Margin = new Thickness(signs.Children.Count == 0 ? 0 : 4, 0, 0, 0);
            signs.Children.Add(button);
        }
        named.Children.Add(words);
        Children.Add(named);
        Children.Add(signs);
    }

    public void Show(LinuxRow row, bool isMain, string? whyNoBackup)
    {
        (backup.Words, backup.Off) = (Lang.Say("do.backup.row", row.Name), whyNoBackup);
        bool needs = row.Now is RowNow.DiskMissing or RowNow.DiskMoved or RowNow.Broken or RowNow.OldKind;
        named.Visibility = needs && row.IsMine ? Visibility.Visible : Visibility.Collapsed;
        signs.Visibility = !needs && row.IsMine ? Visibility.Visible : Visibility.Collapsed;
        words.SetResourceReference(StyleProperty, isMain ? "Primary" : typeof(Button));
    }
}
