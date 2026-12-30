using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>
/// The page Linux: the list, or the one thing that this PC needs before there is something to list, for example the first installation.
/// Both stand in the same page, so Settings, Help, questions and messages open beside them from the first minute. The Front of the library is for a lock: it hides every panel.
/// </summary>
internal sealed class LinuxPage : DockPanel, IHasNotices
{
    private readonly ListPage list;
    private readonly NoticeBar said = new() { Margin = new Thickness(24, 12, 24, 0) };
    private TaskPage? task;
    private UIElement? first;

    public LinuxPage(ListPage list) => Children.Add(this.list = list);

    /// <summary>What stands in place of the list. Null shows the list.</summary>
    public UIElement? First
    {
        get => first;
        set
        {
            if (first == value) return;
            bool held = IsKeyboardFocusWithin || Keyboard.FocusedElement is null or Window;
            first = value;
            if (value is not null && task is not null) task.Content = value; // It knows where the keyboard goes.
            else
            {
                Children.Clear();
                said.Clear();
                task = value is null ? null : new TaskPage(value);
                if (task is not null)
                {
                    SetDock(said, Dock.Top);
                    Children.Add(said);
                }
                Children.Add((UIElement?)task ?? list);
            }
            Changed?.Invoke();
            if (!held || IsKeyboardFocusWithin) return;
            UpdateLayout();
            MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    /// <summary>The first thing came, changed or went.</summary>
    public event Action? Changed;

    public NoticeBar Notices => first is null ? list.Notices : said;
}
