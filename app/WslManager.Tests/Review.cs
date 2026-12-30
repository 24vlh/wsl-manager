using System.IO;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace WslManager.App.Tests;

/// <summary>
/// The pictures for the review of the screens: every screen in every look and language that a person can choose in the app, and narrow in every language.
/// Each shows only the window, and beside it stands where every button is, so that the reviewer can press them. Which button leads to which screen is written outside the program.
/// </summary>
internal static class Review
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>What the app offers, the first being what it starts with. A look or a language that comes to the library later has its pictures by itself.</summary>
    private static readonly (Appearance Look, string Name)[] Offered = [.. Enum.GetValues<Appearance>().Where(look => look != Appearance.System).Select(look => (look, look switch { Appearance.Contrast => "high-contrast", _ => look.ToString().ToLowerInvariant() }))];

    /// <summary>The sizes. Large text only where the words need the most room.</summary>
    private static readonly (string Name, Sizes Opened, bool IsInEveryLook, string[]? Only)[] Rooms = [("wide", Sizes.Wide, true, null), ("narrow", Sizes.Narrow, false, null), ("large-text", Sizes.LargeText, false, ["New", "GoBack"])];

    /// <summary>Every colour that a person can choose, the first being what the app starts with, and the three screens that show all of them: the first page, the one with the most controls, and where it is chosen.</summary>
    private static readonly Accent[] Colours = Enum.GetValues<Accent>();
    private static readonly string[] InColour = ["ListCalm", "Details", "Settings"];
    private static string Called(Accent colour) => colour.ToString().ToLowerInvariant();

    // A menu may close when the colours change, so these screens are opened again for each look.
    private static readonly string[] Menus = ["More", "AllMenu", "BackupMenu"];
    // Settings names the look and the colour when it opens.
    private static readonly string[] Again = [.. Menus, "Settings"];
    // As high as beside another window on a usual screen. A menu has room then, because only the window is in the picture.
    private const double Tall = 900, TallMenu = 960;

    private sealed record Place(string Name, string Kind, double X, double Y, double W, double H);
    private sealed record Shot(string Key, string Screen, string Size, string Look, string Language, string? Color, int Width, int Height, Place[] Places, Named[] Buttons);
    /// <summary>What stands on a button, and the words of the app that it comes from when a part of them changes. The list of functions finds its buttons by it. The rows of a list are content.</summary>
    private sealed record Named(string Text, string? From);

    /// <param name="make">Makes the pictures tool with a new window.</param>
    public static int Take(string folder, string part, AppStarted app, IEnumerable<(string Name, Func<Pictures> Make, Action<Screen> Open)> screens)
    {
        List<Shot> shots = [];
        int wrong = 0;
        foreach (var (name, make, open) in screens)
            foreach (string language in Lang.Known)
                foreach (var (size, opened, isInEveryLook, only) in Rooms.Where(size => size.Only?.Contains(name) != false))
                {
                    (Appearance Look, string Name, Accent? Colour)[] looks = [.. (isInEveryLook ? Offered : Offered[..1]).Select(look => (look.Look, look.Name, (Accent?)null))];
                    if (size == "wide" && language == Lang.Known[0] && InColour.Contains(name))
                        looks = [.. looks, .. Colours[1..].SelectMany(colour => Offered.Where(look => look.Look is Appearance.Light or Appearance.Dark).Select(look => (look.Look, look.Name, (Accent?)colour)))];
                    // A window that opens has a minute, and one with every colour needs longer.
                    foreach (var together in looks.Chunk(Again.Contains(name) ? 1 : 5))
                    {
                        app.LanguageCode = language;
                        List<(string Key, Int32Rect Cut)> taken = [];
#if !IN_WINE
                        string Whole(string key) => Path.Combine(folder, key + ".whole.png");
#endif
                        // The library opens the screen, checks it and photographs it as it is left here. The looks before the last one are done meanwhile, in the same open window.
                        int failed = make().Add(name, screen =>
                        {
                            if (size == "narrow" || Menus.Contains(name)) screen.Window.Height = Math.Min(Menus.Contains(name) ? TallMenu : Tall, SystemParameters.WorkArea.Height - 30);
                            (app.Look, app.Accent) = (together[0].Look, together[0].Colour ?? Colours[0]);
                            open(screen);
                            foreach (var (look, called, colour) in together)
                            {
                                (app.Look, app.Accent) = (look, colour ?? Colours[0]);
                                screen.Wait(450);
#if !IN_WINE
                                Alone(screen);
                                // On a busy PC the screen can still show the look from before then.
                                for (int tries = 0; IsLight(screen.Window, folder) != (look == Appearance.Light); tries++)
                                {
                                    if (tries == 40) { wrong++; Console.WriteLine($"LOOK    {name}, {called}: the screen still shows another look"); break; }
                                    screen.Wait(150);
                                }
#endif
                                string? color = colour is { } one ? Called(one) : null;
                                string key = string.Join("-", new[] { name, size, called, language, color }.OfType<string>().Except(["wide", "light", "en"]));
                                var (cut, places) = Places(screen.Window);
                                taken.Add((key, cut));
                                if (Below(screen.Window) is { Length: > 0 } below) { wrong++; Console.WriteLine($"CUT     {key}: the menu goes on below the window with {string.Join(" | ", below)}"); }
                                shots.Add(new(key, name, size, called, language, color, cut.Width, cut.Height, places, [.. Pressable.In(screen.Window).Where(one => !one.Row && one.Kind != "row").Select(one => new Named(one.On ?? one.Text, one.From)).Distinct()]));
#if IN_WINE
                                // A photograph of the screen stays black there.
                                Drawn.Save(screen.Window, Path.Combine(folder, key + ".png"));
#endif
#if !IN_WINE
                                if ((look, called, colour) == together[^1]) Alone(screen);
#endif
                                if ((look, called, colour) == together[^1]) return;
                                if (Pictures.Cut(screen.Window) is { Length: > 0 } hidden) { wrong++; Console.WriteLine($"CUT     {key}: {string.Join(" | ", hidden)}"); }
#if !IN_WINE
                                Pictures.Save(screen.Window, Whole(key));
                                Alone(screen);
#endif
                            }
                        }, opened).Run(folder, "1/1", Looks.Light, Sizes.All, language);
                        if (failed > 0) Console.WriteLine($"        {name}, {size}, {language}");
                        wrong += failed;
                        string last = Path.Combine(folder, new Jsy.Desktop.Testing.Shot(name, opened, Looks.Light, language) + ".png");
                        File.Delete(Path.ChangeExtension(last, null) + Pressable.Ending);
#if IN_WINE
                        if (taken.All(one => Path.Combine(folder, one.Key + ".png") != last)) File.Delete(last);
#else
                        if (File.Exists(last) && taken.Count == together.Length) File.Move(last, Whole(taken[^1].Key), true);
                        foreach (var (key, cut) in taken)
                            if (File.Exists(Whole(key))) Cut(Whole(key), Path.Combine(folder, key + ".png"), cut);
                            else shots.RemoveAll(shot => shot.Key == key);
#endif
                    }
                }
        (app.LanguageCode, app.Accent) = ("en", Colours[0]);
        File.WriteAllText(Path.Combine(folder, $"places-{part.Replace('/', '-')}.json"), JsonSerializer.Serialize(shots, Readable));
        // What the set needs to know of the app: what a person can choose, the words of each button, and the backup in the examples, whose day depends on today.
        File.WriteAllText(Path.Combine(folder, "app.json"), JsonSerializer.Serialize(new { Looks = Offered.Select(look => look.Name), Languages = Lang.Known, Colors = Colours.Select(Called), ColorScreens = InColour, Words = Spoken.All.Values, Backup = Lang.Known.ToDictionary(code => code, code => { Lang.Use(code); return Screens.BeforeUpdate; }) }, Readable));
        Lang.Use("en");
        return wrong;
    }

    /// <summary>Where the window lies in its picture, and the visible part of each control that can be pressed, in percent of the window. A menu is a window of its own above it.</summary>
    private static (Int32Rect Cut, Place[] Places) Places(Window window)
    {
        // The picture begins 20 before the window, or at the edge of the screen.
        Point around = window.PointToScreen(new Point(-20, -20)), corner = window.PointToScreen(default), end = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
        var cut = new Int32Rect((int)(corner.X - Math.Max(0, around.X)), (int)(corner.Y - Math.Max(0, around.Y)), (int)(end.X - corner.X), (int)(end.Y - corner.Y));
        double Round(double part) => Math.Round(part * 100, 2);
        List<Place> places = [];
        foreach (var root in PresentationSource.CurrentSources.OfType<HwndSource>().Select(source => source.RootVisual).OfType<FrameworkElement>())
            foreach (var control in Parts<Control>(root).Where(control => control.IsVisible && control is ButtonBase or MenuItem or ListBoxItem or TabItem))
            {
                if (UIElementAutomationPeer.CreatePeerForElement(control)?.GetName() is not { Length: > 0 } name || Seen(control) is not { } seen) continue;
                seen.Intersect(new Rect(corner, end));
                if (seen.IsEmpty || seen.Width < 4 || seen.Height < 4) continue;
                places.Add(new(name, control.GetType().Name, Round((seen.X - corner.X) / cut.Width), Round((seen.Y - corner.Y) / cut.Height), Round(seen.Width / cut.Width), Round(seen.Height / cut.Height)));
            }
        return (cut, [.. places]);
    }

    /// <summary>What of an open menu lies outside of the window. Only the window is in the picture, so the menu would look as if it ended there.</summary>
    private static string[] Below(Window window)
    {
        double end = window.PointToScreen(new Point(0, window.ActualHeight)).Y;
        return [.. PresentationSource.CurrentSources.OfType<HwndSource>().Select(source => source.RootVisual).OfType<FrameworkElement>().SelectMany(Parts<MenuItem>)
            .Where(item => item.IsVisible && item.PointToScreen(new Point(0, item.ActualHeight)).Y > end).Select(item => UIElementAutomationPeer.CreatePeerForElement(item)?.GetName() ?? "")];
    }

    /// <summary>What a control shows of itself on the screen. A list or a page that scrolls hides the rest.</summary>
    private static Rect? Seen(FrameworkElement control)
    {
        static Rect On(FrameworkElement part) => new(part.PointToScreen(default), part.PointToScreen(new Point(part.ActualWidth, part.ActualHeight)));
        var seen = On(control);
        for (DependencyObject? above = System.Windows.Media.VisualTreeHelper.GetParent(control); above is not null; above = System.Windows.Media.VisualTreeHelper.GetParent(above))
            if (above is ScrollContentPresenter view) seen.Intersect(On(view));
        return seen.IsEmpty ? null : seen;
    }

#if !IN_WINE
    /// <summary>The end code when a window of another program lies over the one that is photographed. pictures.ps1 keeps a picture of the whole screen then and stops.</summary>
    private const int IsCovered = 98;
    [StructLayout(LayoutKind.Sequential)] private readonly record struct Spot(int X, int Y);
    [DllImport("user32")] private static extern nint WindowFromPoint(Spot spot);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
    [DllImport("user32")] private static extern int GetWindowThreadProcessId(nint window, out int process);

    /// <summary>
    /// A photograph of the screen shows whatever lies on top there. So Windows is asked before and after each one which program is seen at every place of the window, and which one has the keyboard.
    /// A message of Windows goes away by itself. What stays ends the whole run at once, because every later picture would show it too.
    /// </summary>
    private static void Alone(Screen screen)
    {
        // By the clock and not by tries: the library ends a picture after 30 seconds, and then nobody would hear the name.
        bool told = false;
        for (var since = System.Diagnostics.Stopwatch.StartNew(); Foreign(screen.Window) is { } foreign;)
        {
            if (since.Elapsed.TotalSeconds > 10) { Console.WriteLine($"COVERED {foreign}"); Environment.Exit(IsCovered); }
            // Windows lets a program come to the front only when it had the last input. A key that means nothing goes to the program that has the keyboard now, and then it is so.
            if (since.Elapsed.TotalSeconds > 1)
            {
                if (!told) Console.WriteLine($"TAKES   the keyboard back, {foreign}");
                told = true; keybd_event(0xE8, 0, 0, 0); keybd_event(0xE8, 0, 2, 0);
            }
            screen.Window.Activate();
            screen.Wait(250);
        }
    }

    private static string? Foreign(Window window)
    {
        static string? Other(nint found)
        {
            if (found == 0 || GetWindowThreadProcessId(found, out int id) == 0 || id == Environment.ProcessId) return null;
            try { using var process = System.Diagnostics.Process.GetProcessById(id); return process.ProcessName; }
            catch (ArgumentException) { return "a program that has ended"; }
        }
        Point corner = window.PointToScreen(default), end = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
        for (int y = (int)corner.Y + 2; y < end.Y - 2; y += 12)
            for (int x = (int)corner.X + 2; x < end.X - 2; x += 12)
                if (Other(WindowFromPoint(new Spot(x, y))) is { } over) return $"{over} lies over the window at {x}, {y}";
        return Other(GetForegroundWindow()) is { } holder ? $"{holder} has the keyboard" : null;
    }

    /// <summary>Whether the upper edge of the window is light on the screen now.</summary>
    private static bool IsLight(Window window, string folder)
    {
        string file = Path.Combine(folder, "look.tmp");
        Pictures.Save(window, file);
        BitmapFrame whole;
        using (var picture = File.OpenRead(file)) whole = BitmapFrame.Create(picture, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        File.Delete(file);
        var cut = Places(window).Cut;
        var row = new FormatConvertedBitmap(new CroppedBitmap(whole, new Int32Rect(cut.X, cut.Y + 8, cut.Width, 1)), System.Windows.Media.PixelFormats.Gray8, null, 0);
        byte[] light = new byte[cut.Width];
        row.CopyPixels(light, light.Length, 0);
        return light.Average(one => (int)one) > 128;
    }

    private static void Cut(string from, string to, Int32Rect part)
    {
        BitmapFrame whole;
        using (var file = File.OpenRead(from)) whole = BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        File.Delete(from);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(new CroppedBitmap(whole, part)) } };
        using var target = File.Create(to);
        encoder.Save(target);
    }
#endif
}
