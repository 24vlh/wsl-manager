using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Jsy.Desktop;

namespace WslManager.App.Tests;

/// <summary>Two runs of one version give the same pictures, whatever the day and the computer. So the invented PC has one day and one clock, and nothing moves while a picture is taken.</summary>
internal static class Steady
{
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(int what, int number, nint value, int how);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(int what, int number, out int value, int how);

    /// <summary>Everything that the sample says of a day counts from here. In January most of its copies of this year would lie in another one.</summary>
    public static void Day() => Lang.Clock = new DateTime(2026, 12, 24, 10, 0, 0);

    public static int Pictures(Func<int> take)
    {
        // WPF keeps the first answer that it got, so Windows is asked before there is a window. This is not written into the settings of Windows.
        bool moved = SystemParametersInfo(0x1042, 0, out int moves, 0) && moves != 0;
        if (moved) SystemParametersInfo(0x1043, 0, 0, 2);
        // The text cursor blinks, so it would be in one picture and not in the next.
        EventManager.RegisterClassHandler(typeof(TextBoxBase), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((field, _) => ((TextBoxBase)field).CaretBrush = Brushes.Transparent), true);
        EventManager.RegisterClassHandler(typeof(PasswordBox), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((field, _) => ((PasswordBox)field).CaretBrush = Brushes.Transparent), true);
        try { return take(); }
        finally { if (moved) SystemParametersInfo(0x1043, 0, 1, 2); }
    }

    /// <summary>
    /// How long work has run and how long it still takes come from the clock of the computer, so a busy one would say something else. For the picture every job has run a minute and a half, each finished step took twelve seconds, and two minutes are left.
    /// JSY Desktop has no way to set this, so it is set in its fields.
    /// </summary>
    public static void Times(Window window)
    {
        foreach (var view in Parts(window).OfType<JobView>())
        {
            var job = view.Job;
            if (job.Elapsed > TimeSpan.Zero) Ran(job, 90);
            foreach (var step in job.Steps.Where(step => step.State == Jsy.Desktop.StepState.Complete)) Ran(step, 12);
            object pace = Field(job, "pace").GetValue(job)!;
            // It looks again only after a second, and for it that second never comes.
            Field(pace, "first").SetValue(pace, 1L);
            Field(pace, "last").SetValue(pace, -1d);
            Field(pace, "time").SetValue(pace, long.MaxValue / 2);
            Field(pace, "<Left>k__BackingField").SetValue(pace, 120d);
            typeof(JobView).GetMethod("Refresh", Inside)!.Invoke(view, null);
        }
        window.UpdateLayout();
    }

    private const BindingFlags Inside = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void Ran(object work, int seconds)
    {
        Field(work, "began").SetValue(work, 1L);
        Field(work, "over").SetValue(work, 1L + seconds * 1000);
    }

    private static FieldInfo Field(object of, string name) => of.GetType().GetField(name, Inside) ?? throw new InvalidOperationException($"JSY Desktop has no {of.GetType().Name}.{name} any more, so the pictures would show the time of this computer.");

    private static IEnumerable<DependencyObject> Parts(DependencyObject from) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(from)).Select(place => VisualTreeHelper.GetChild(from, place)).SelectMany(part => Parts(part).Prepend(part));
}
