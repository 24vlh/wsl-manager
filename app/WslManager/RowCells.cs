using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>What a Linux does now. Where it can be started or stopped the whole state is a button, and the sign behind the words says which of both a press does.</summary>
internal sealed class StateCell : Grid
{
    private readonly Button press = new() { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(-9, 0, 0, 0) };
    private readonly Symbol next = new() { Width = 16, Height = 16, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel inside = new() { Orientation = Orientation.Horizontal };
    public RowState State { get; } = new() { VerticalAlignment = VerticalAlignment.Center };

    public StateCell(Command change)
    {
        press.SetResourceReference(StyleProperty, "Quiet");
        press.FontWeight = FontWeights.Normal;
        press.Click += async (_, _) => await change.Run(press);
        press.Content = inside;
        Children.Add(press);
    }

    public void Show(LinuxRow row)
    {
        bool can = row.Now is RowNow.Running or RowNow.Ready;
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
}

/// <summary>The terminal, a backup and SSH as signs, or the one button with words that a Linux needs which can't start.</summary>
internal sealed class ActCell : Grid
{
    private readonly Button words;
    private readonly Grid named = new();
    private readonly StackPanel signs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

    public ActCell(Command act, Command backup, Command ssh)
    {
        words = act.Button();
        foreach (var button in (Button[])[act.SymbolButton(Look.Usual), backup.SymbolButton(), ssh.SymbolButton()])
        {
            button.Margin = new Thickness(signs.Children.Count == 0 ? 0 : 4, 0, 0, 0);
            signs.Children.Add(button);
        }
        named.Children.Add(words);
        Children.Add(named);
        Children.Add(signs);
    }

    public void Show(LinuxRow row, bool isMain)
    {
        bool needs = States.Act(row) != Lang.Say("do.open");
        named.Visibility = needs && row.IsMine ? Visibility.Visible : Visibility.Collapsed;
        signs.Visibility = !needs && row.IsMine ? Visibility.Visible : Visibility.Collapsed;
        words.SetResourceReference(StyleProperty, isMain ? "Primary" : typeof(Button));
    }
}
