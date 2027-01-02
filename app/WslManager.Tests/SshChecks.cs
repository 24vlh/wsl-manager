using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WslManager.App;

namespace WslManager.App.Tests;

internal static partial class Screens
{
    private static string Ssh(string key, params object[] values) => Lang.Say("ssh." + key, values).Replace("_", "");

    /// <summary>The page SSH of this Linux, from its sign in the list.</summary>
    internal static Screen Keys(Screen screen, string linux = "Shop")
    {
        screen.Wait(300).All<System.Windows.Controls.Button>().First(button => button.IsVisible && AutomationProperties.GetName(button).StartsWith(Lang.Say("ssh.row", linux))).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return screen.Wait(500);
    }

    /// <summary>What the menu of a key, a server or a tunnel leads to.</summary>
    private static Screen Of(Screen screen, string name, string item)
    {
        screen.All<MenuButton>().First(menu => AutomationProperties.GetName(menu) == Lang.Say("ssh.more", name)).Open();
        return screen.Wait(250).Item(Ssh(item)).Wait(400);
    }

    private static T Field<T>(Screen screen, int place = 0) where T : FrameworkElement => screen.All<SidePanel>().SelectMany(Parts<T>).Where(one => one.IsVisible && one.IsEnabled).ElementAt(place);
    private static Screen Git(Screen screen) { screen.All<LineButton>().First(line => line.IsVisible && line.Title == Lang.Say("ssh.git.as", "maria-pop")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); return screen.Wait(400); }
    private static Screen Next(Screen screen) => screen.Press(Lang.Say("guide.next").Replace("_", "")).Wait(500);

    /// <summary>The guided path in Test, up to its third step.</summary>
    private static Screen Guided(Screen screen)
    {
        Keys(screen, "Test");
        screen.All<LineButton>().First(line => line.IsVisible && line.Title == Ssh("guide.card")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        screen.Wait(400);
        foreach (int place in (int[])[0, 1]) Parts<PasswordBox>(Field<SecretField>(screen, place)).First().Password = SampleSsh.Passphrase;
        return screen.Wait(150);
    }
    private static Screen Registers(Screen screen) => Next(Guided(screen)).Press(Ssh("new.go")).Wait(700);
    private static SampleManager Hub() => With(SampleManager.Four(isMissing: false), manager =>
    {
        var test = manager.SshOf("Test");
        test.Hub = new("maria-pop", [], []);
        test.About = new("Maria Pop", "maria@example.com", false, "", [new(SampleManager.Home + "/notes", "https://github.com/maria-pop/notes.git"), new(SampleManager.Home + "/invoices", "https://github.com/maria-pop/invoices.git"), new(SampleManager.Home + "/shop-website", "https://github.com/maria-pop/shop-website.git")]);
    });
    /// <summary>Ubuntu has one key of its own and one that Shop has too.</summary>
    internal static void Elsewhere(SampleManager manager) => manager.SshOf("Ubuntu").Now = manager.SshOf("Shop").Now with
    {
        Keys = [.. manager.SshOf("Shop").Now.Keys.Where(key => key.Name is "deploy" or "id_ed25519").Select(key => key.Name == "deploy" ? key with { Name = "ubuntu_key", Fingerprint = "SHA256:UbuntuOnlyExampleOnlyExampleOnlyExampleOnlyE" } : key)], Servers = [], Tunnels = [], Accounts = [], Vault = []
    };
    /// <summary>The key for backup-box is loaded, so the server really refuses it.</summary>
    internal static void Loaded(SampleManager manager) => manager.SshOf("Shop").Now = manager.SshOf("Shop").Now with { Keys = [.. manager.SshOf("Shop").Now.Keys.Select(key => key.Name == "deploy" ? key with { IsLoaded = true } : key)] };
    internal static SampleManager Calm() => SampleManager.Four(isMissing: false);
    private static SampleManager Says(string server, string why) => With(Calm(), manager => manager.SshOf("Shop").Says[server] = why);

    private static (string Name, Func<SampleManager> Manager, Action<Screen> Open)[] SshOnes =>
    [
        ("Ssh", Calm, screen => Keys(screen)),
        ("SshBelow", Calm, screen =>
        {
            Keys(screen);
            screen.All<LineButton>().Last(line => line.IsVisible && line.Title.Contains("work")).BringIntoView();
            screen.Wait(300);
        }),
        ("SshEmpty", Calm, screen => Keys(screen, "Test")),
        ("SshGuide", Calm, screen => Guided(screen)),
        ("SshGuideStart", Calm, screen => Next(Guided(screen))),
        ("SshGuideGitHub", Hub, screen => Registers(screen)),
        ("SshGuideDone", Hub, screen => Next(Next(Registers(screen))).Wait(1500)),
        ("SshNewKey", Calm, screen => Keys(screen).Press(Ssh("new.open")).Wait(400)),
        ("SshBringIn", () => With(Calm(), Elsewhere), screen =>
        {
            Keys(screen).Press(Ssh("bring.go")).Wait(600);
            Field<CheckBox>(screen).IsChecked = true;
            screen.Wait(200);
        }),
        ("SshKey", Calm, screen => Of(Keys(screen), "id_ed25519", "key.show")),
        ("SshOpens", Calm, screen => Of(Keys(screen), "id_ed25519", "key.opens")),
        ("SshPassphrase", Calm, screen => Of(Keys(screen), "id_ed25519", "key.passphrase")),
        ("SshRename", Calm, screen => Of(Keys(screen), "id_ed25519", "key.rename")),
        ("SshRemove", Calm, screen => Of(Keys(screen), "id_ed25519", "key.remove")),
        ("SshRepair", Calm, screen => Of(Keys(screen), "old_laptop", "key.repair")),
        ("SshServer", Calm, screen => Of(Keys(screen), "web-1", "server.show")),
        ("SshServerNew", Calm, screen =>
        {
            Keys(screen).Press(Ssh("server.add")).Wait(400);
            Field<System.Windows.Controls.TextBox>(screen).Text = "ssh -p 2222 deploy@shop.example.com";
            screen.Wait(200);
        }),
        ("SshServerFirst", Calm, screen => Of(Keys(screen), "web-2", "server.show").Press(Ssh("server.test")).Wait(500)),
        ("SshServerChanged", () => With(Says("web-1", "changed"), manager => manager.SshOf("Shop").Shows = SampleSsh.Other), screen => Of(Keys(screen), "web-1", "server.show").Press(Ssh("server.test")).Wait(500)),
        ("SshServerRefused", () => With(Calm(), Loaded), screen => Of(Keys(screen), "backup-box", "server.show").Press(Ssh("server.test")).Wait(500)),
        ("SshTunnelNew", Calm, screen => Keys(screen).Press(Ssh("tunnel.add")).Wait(400)),
        ("SshTunnel", Calm, screen => Of(Keys(screen), "Shop database", "tunnel.show")),
        ("SshGit", Calm, screen => Git(Keys(screen))),
        ("SshGitSite", Calm, screen => Git(Keys(screen)).Press(Ssh("site.open")).Wait(400)),
        ("SshProjects", Calm, screen =>
        {
            Git(Keys(screen));
            Parts<LineButton>(screen.All<SidePanel>().First(panel => panel.IsVisible)).First(line => line.IsVisible && line.Title.Any(char.IsDigit)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            screen.Wait(400);
        }),
        ("SshAccount", Calm, screen =>
        {
            Keys(screen).All<LineButton>().Last(line => line.IsVisible && line.Title.Contains("work")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            screen.Wait(400);
        })
    ];
}

/// <summary>SSH as a person uses it: each order of the page reaches Linux with the right values, and each refusal says what to do.</summary>
internal static class SshChecks
{
    private static string Said(Way way) => string.Join("\n", way.Manager.Done);
    private static void Came(Way way, string order) => way.Until(() => way.Manager.Done.Contains("ssh Shop: " + order) || way.Manager.Done.Contains(order), $"\"{order}\" did not reach Linux, but {Said(way)}");
    private static void Secret(Way way, int place, string words)
    {
        SecretField[] All() => [.. Parts<SecretField>(way.Shell.Panel!).Where(one => one.IsVisible && one.IsEnabled)];
        way.Until(() => All().Length > place, "There is no field for the passphrase.");
        Parts<PasswordBox>(All()[place]).First().Password = words;
    }
    private static void Radio(Way way, string words)
    {
        RadioButton? Seen() => Parts<RadioButton>(way.Shell.Panel!).FirstOrDefault(one => one.IsVisible && one.IsEnabled && (AutomationProperties.GetName(one).StartsWith(words) || Parts<System.Windows.Controls.TextBlock>(one).Any(text => text.Text == words)));
        way.Until(() => Seen() is not null, $"There is no choice \"{words}\".");
        Seen()!.IsChecked = true;
    }
    private static Way Item(Way way, string name, string item) => way.Press("More for " + name).Press(item);
    /// <summary>A button of the open panel. The lists behind it have some with the same words.</summary>
    private static Way Do(Way way, string words)
    {
        System.Windows.Controls.Button? Seen() => way.Shell.Panel is { } panel ? Parts<System.Windows.Controls.Button>(panel).FirstOrDefault(one => one.IsVisible && one.IsEnabled && (AutomationProperties.GetName(one) == words || one.Content as string == words || Parts<TextBlock>(one).Any(text => text.Text == words))) : null;
        way.Until(() => Seen() is not null, $"The panel has no button \"{words}\".");
        Seen()!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Wait(way);
        return way;
    }
    /// <summary>The first button with these words in the lists.</summary>
    private static Way Row(Way way, string words)
    {
        System.Windows.Controls.Button? Seen() => Parts<System.Windows.Controls.Button>(way.Window.Window).FirstOrDefault(one => one.IsVisible && one.IsEnabled && one.Content as string == words);
        way.Until(() => Seen() is not null, $"No list has a button \"{words}\".");
        Seen()!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return way;
    }
    /// <summary>Choose in the list of a field, as a click on it does.</summary>
    private static void Take(Picker<string> field, string value) => typeof(Picker<string>).GetMethod("Choose", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(object)])!.Invoke(field, [field.Options.First(one => one.Value == value)]);
    private static void Wait(Way way) => way.Window.Wait(TimeSpan.FromMilliseconds(150));

    public static (string, Action)[] Checks(Func<Action<SampleManager>?, Way> begin)
    {
        Way Begin(string linux = "Shop", Action<SampleManager>? with = null)
        {
            var way = begin(with);
            way.Press("SSH of " + linux);
            return way.See(linux == "Shop" ? "old_laptop can't be used." : "Set up SSH in " + linux);
        }
        return
        [
            ("SSH is reached from the row, the details, Developer programs and the settings", () =>
            {
                using var way = Begin();
                way.Shell.Page = way.Shell.Pages[0];
                way.Menu("Shop", "Backups and details").See("2 of 5 keys are loaded").Line("Manage SSH").See("old_laptop can't be used.");
                way.Press("Settings").Press("Manage…").See("old_laptop can't be used.");
                way.Shell.Page = way.Shell.Pages[0];
                way.Menu("Shop", "Developer tools…").Line("Your name in Git…").Line("Keys in Shop").See("old_laptop can't be used.");
            }),
            ("SSH: a Linux that is stopped is started before its keys are shown, and another login has its own", () =>
            {
                using var way = Begin("Test");
                way.Shell.Page = way.Shell.Pages[0];
                way.Press("SSH of Test").See("Set up SSH in Test");
                Came(way, "start Test");
                way.Shell.Page = way.Shell.Pages[0];
                way.Press("SSH of Shop").See("old_laptop can't be used.");
                var who = Parts<Picker<string>>(way.Window.Window).First(one => one.IsVisible);
                Take(who, who.Options.First(one => one.Value.EndsWith("/deploy")).Value);
                way.See("Set up SSH in Shop");
                Take(who, who.Options.First(one => one.Value.EndsWith("/maria") && one.Title.StartsWith("Shop")).Value);
                way.See("old_laptop can't be used.");
            }),
            ("SSH: a key is loaded and unloaded, alone and all together, and a wrong passphrase stays at its field", () =>
            {
                using var way = Begin();
                Row(way, "Load").Title("Load deploy");
                Secret(way, 0, "wrong one");
                Do(way, "Load").See("This key doesn't open with it");
                Secret(way, 0, SampleSsh.Passphrase);
                Do(way, "Load");
                Came(way, "load deploy");
                way.Until(() => way.Shell.Panel is null, "The question stays open.");
                Row(way, "Unload");
                Came(way, "unload deploy");
                way.Press("Unload all");
                Came(way, "unload all");
                way.Press("Load all").Title("Load all keys");
                Secret(way, 1, SampleSsh.Passphrase); Secret(way, 0, SampleSsh.Passphrase);
                Do(way, "Load");
                Came(way, "load id_ed25519"); Came(way, "load deploy"); Came(way, "load work");
            }),
            ("SSH: a key is made with the chosen kind, name and comment, and its passphrase is only kept when somebody says so", () =>
            {
                using var way = Begin();
                way.Press("Create a key…").Title("Create a key");
                Secret(way, 0, SampleSsh.Passphrase); Secret(way, 1, SampleSsh.Passphrase);
                Check(Parts<CheckBox>(way.Shell.Panel!).Where(one => one.IsVisible).All(one => one.IsChecked != true), "The passphrase is kept before anybody said so.");
                way.Box(0).Text = "id_ed25519";
                way.Press("Create the key").See("Shop has a key with this name already");
                way.Box(0).Text = "shop_key";
                way.Box(1).Text = "maria@desk";
                way.Press("Create the key");
                Came(way, "make ed25519 256 shop_key maria@desk Use");
                way.See("shop_key");
            }),
            ("SSH: keys come in from Windows, from another Linux and from a file", () =>
            {
                using var way = Begin("Shop", Screens.Elsewhere);
                way.Press("Bring in a key…").Title("Bring in a key").See("github_2024").See("ubuntu_key").See("Shop has the same key already");
                way.Tick("github_2024").IsChecked = true;
                way.Tick("ubuntu_key").IsChecked = true;
                Secret(way, 1, SampleSsh.Passphrase); Secret(way, 0, SampleSsh.Passphrase);
                way.Press("Bring in 2 keys");
                way.Until(() => way.Manager.Done.Any(one => one.StartsWith("ssh Shop: bring github_2024 from " + SampleManager.Profile)), "The key of Windows did not come: " + Said(way));
                way.Until(() => way.Manager.Done.Any(one => one.StartsWith("ssh Shop: bring ubuntu_key from Ubuntu")), "The key of Ubuntu did not come: " + Said(way));
                way.Shell.ClosePanel();
                Pick.Answer = () => SampleManager.Profile + @"\Downloads\lost.key";
                try { way.Press("Bring in a key…").Press("Another file…").See("lost.key"); } finally { Pick.Answer = null; }
                way.Press("Bring in 1 key");
                way.Until(() => way.Manager.Done.Any(one => one.StartsWith("ssh Shop: bring lost.key from")), "The file did not come: " + Said(way));
            }),
            ("SSH: how a key opens changes, and staying ready needs a yes to the kept passphrase", () =>
            {
                using var way = Begin();
                Item(way, "work", "How it opens…").Title("How the key work opens");
                Radio(way, "Ready after every start");
                Secret(way, 0, SampleSsh.Passphrase);
                Check(Parts<System.Windows.Controls.Button>(way.Shell.Panel!).Where(one => one.IsVisible && one.Content as string == "Save").All(one => !one.IsEnabled), "It would be kept before anybody said so.");
                way.Tick("Keep the passphrase in this Linux").IsChecked = true;
                Do(way, "Save");
                Came(way, "opens work Start");
                Item(way, "id_ed25519", "How it opens…");
                Radio(way, "Every time");
                Do(way, "Save");
                Came(way, "opens id_ed25519 Each");
            }),
            ("SSH: a passphrase changes, a name changes with everything that uses it, and a broken key is repaired", () =>
            {
                using var way = Begin();
                Item(way, "id_ed25519", "Change the passphrase…");
                Secret(way, 0, "wrong one"); Secret(way, 1, "battery staple"); Secret(way, 2, "battery staple");
                way.Press("Change it").See("This key doesn't open with it");
                Secret(way, 0, SampleSsh.Passphrase);
                way.Press("Change it");
                Came(way, "change id_ed25519");
                Item(way, "id_ed25519", "Rename…").See("web-1, web-2");
                way.Box().Text = "id_shop";
                way.Press("Rename");
                Came(way, "rename id_ed25519 id_shop");
                way.See("id_shop");
                Item(way, "old_laptop", "Repair…").See("Its public half is missing").See("Others in this Linux can read it");
                Secret(way, 0, SampleSsh.Passphrase);
                way.Press("Repair both");
                Came(way, "repair old_laptop");
                way.Until(() => !way.Says("old_laptop can't be used."), "It still counts as broken.");
            }),
            ("SSH: removing a key shows first what stops, and Cancel removes nothing", () =>
            {
                using var way = Begin();
                Item(way, "id_ed25519", "Remove this key…").See("Access to web-1").See("Push and pull at GitHub").See("The passphrase that Shop keeps").Press("Cancel");
                Check(!Said(way).Contains("remove"), "It was removed after Cancel.");
                Item(way, "deploy", "Remove this key…").Press("Remove this key");
                Came(way, "remove deploy");
            }),
            ("SSH: a whole line of ssh becomes a server, which is tested and compared before it is trusted", () =>
            {
                using var way = Begin("Shop", manager => manager.SshOf("Shop").Says["shop"] = "unknown");
                way.Press("Add a server…").Title("Add a server");
                way.Box(0).Text = "ssh -p 2222 -J web-1 deploy@shop.example.com";
                way.Press("Save and test").Title("Is this really shop?");
                Came(way, "server shop deploy@shop.example.com:2222 id_ed25519 web-1 was ");
                way.Box().Text = SampleSsh.Other;
                way.Until(() => way.Window.Find("Trust this server") is { Enabled: false }, "It can be trusted with another fingerprint.");
                Check(!Said(way).Contains("trust shop"), "It is trusted with another fingerprint.");
                way.Box().Text = SampleSsh.Print;
                way.Press("Trust this server");
                Came(way, "trust shop " + SampleSsh.Print);
                way.See("shop lets you in.");
            }),
            ("SSH: a server is shown, opened, changed, copied and removed, and one that others need stays", () =>
            {
                using var way = Begin();
                Item(way, "web-1", "Show this server").Title("web-1").Unfold("Show its fingerprint").See("SHA256:");
                way.Press("Open");
                Came(way, "open web-1");
                way.Press("Edit…").Title("Edit web-1");
                way.Box(1).Text = "shop-1";
                way.Press("Only save");
                way.Until(() => Said(way).Contains("server shop-1 deploy@203.0.113.10:22 id_ed25519  was web-1"), "The change did not come: " + Said(way));
                Item(way, "backup-box", "Make a copy…").Press("Only save");
                way.Until(() => Said(way).Contains("server backup-box-2 maria@192.0.2.40:22 deploy  was "), "The copy did not come: " + Said(way));
                Item(way, "backup-box", "Remove this name").Press("Remove this name");
                Came(way, "remove server backup-box");
            }),
            ("SSH: a server with another fingerprint gets nothing, and one that refuses the key says how the key gets there", () =>
            {
                using var way = Begin("Shop", manager => { manager.SshOf("Shop").Says["web-1"] = "changed"; manager.SshOf("Shop").Shows = SampleSsh.Other; Screens.Loaded(manager); });
                Item(way, "web-1", "Show this server").Press("Test access").See("web-1 is not the server you know.").Press("Don't connect");
                Check(!Said(way).Contains("trust"), "It is trusted without a question.");
                Item(way, "backup-box", "Show this server").Press("Test access").See("backup-box doesn't accept the key deploy.").Unfold("What ssh said").See("Permission denied");
                way.Press("Put it there…");
                Came(way, "put key on backup-box");
                way.See("backup-box lets you in.");
            }),
            ("SSH: a server that doesn't answer says why", () =>
            {
                using var way = Begin("Shop", manager => manager.SshOf("Shop").Says["web-1"] = "silent");
                Item(way, "web-1", "Show this server").Press("Test access").See("No answer");
            }),
            ("SSH: a tunnel is made, started, stopped and removed", () =>
            {
                using var way = Begin();
                way.Press("Add a tunnel…").Title("Add a tunnel");
                var boxes = Parts<TextBox>(way.Shell.Panel!).Where(one => one.IsVisible && one.IsEnabled).ToArray();
                boxes[0].Text = "db.internal:3306"; boxes[1].Text = "3307"; boxes[2].Text = "Second database";
                way.Press("Save and start");
                way.Until(() => Said(way).Contains("tunnel 4 Second database Local web-1 3307 db.internal:3306"), "The tunnel did not come: " + Said(way));
                Came(way, "start tunnel 4");
                way.Shell.ClosePanel();
                Item(way, "Second database", "Show this tunnel").Title("Second database").Press("Stop");
                Came(way, "stop tunnel 4");
                way.Shell.ClosePanel();
                Item(way, "Second database", "Remove this tunnel").Press("Remove this tunnel");
                Came(way, "remove tunnel 4");
            }),
            ("SSH: Git signs in, chooses a key, registers it for signatures and switches every commit to signed", () =>
            {
                using var way = Begin();
                way.Line("GitHub, as maria-pop").Title("GitHub and signed commits").See("3 of 4 projects push over SSH").See("GitHub doesn't show Verified yet").Press("Register");
                way.Until(() => Said(way).Contains("register id_ed25519 maria@shop signing"), "Nothing was registered: " + Said(way));
                way.Until(() => !way.Says("GitHub doesn't show Verified yet"), "It is still asked for.");
                way.Press("Another…");
                Came(way, "sign in");
                way.Title("GitHub and signed commits");
                Wait(way);
                way.Window.Toggle("Sign every commit");
                Came(way, "sign id_ed25519 False");
            }),
            ("SSH: everything about Git is tried at once without a change", () =>
            {
                using var way = Begin();
                way.Line("GitHub, as maria-pop").Press("Test everything").See("Everything works in Shop.").See("A push would work").See("A commit gets its signature");
                Check(Said(way).Contains("test github.com git") && Said(way).Contains("try push") && Said(way).Contains("try signing"), "Not everything was tried: " + Said(way));
                Check(!Said(way).Contains("register"), "A test changed something at GitHub.");
            }),
            ("SSH: projects go over SSH, and one that can't keeps its address", () =>
            {
                using var way = Begin();
                way.Line("GitHub, as maria-pop").Line("3 of 4 projects push over SSH").Title("Projects over SSH").Press("Switch notes to SSH");
                way.Until(() => Said(way).Contains($"lead {SampleManager.Home}/notes git@github.com:maria-pop/notes.git"), "The address did not change: " + Said(way));
            }),
            ("SSH: another site, the name in commits and an account for a folder", () =>
            {
                using var way = Begin();
                way.Line("GitHub, as maria-pop").Press("Another Git site…").Title("Another Git site");
                Do(way, "Test access");
                way.Until(() => Said(way).Contains("server gitlab.com git@gitlab.com:22 id_ed25519") && Said(way).Contains("trust site gitlab.com") && Said(way).Contains("test gitlab.com git"), "GitLab was not tested: " + Said(way));
                way.Shell.ClosePanel();
                way.Line("GitHub, as maria-pop").Press("Another account for a folder…").Title("Account for a folder");
                way.Box(0).Text = "~/blog"; way.Box(1).Text = "Maria Blog"; way.Box(2).Text = "maria@blog.example";
                way.Press("Save and test").See("Choose a key");
                Parts<Picker<string>>(way.Shell.Panel!).First(one => one.IsVisible).Choose("work");
                way.Press("Save and test");
                Came(way, $"account {SampleManager.Home}/blog Maria Blog maria@blog.example work True");
                way.Shell.ClosePanel();
                way.Line("Another account in ~/work");
                Do(way, "Remove").See("Remove the account for ~/work?");
                Do(way, "Remove");
                Came(way, $"remove account {SampleManager.Home}/work");
            }),
            ("SSH: the name in commits is saved from its own small panel", () =>
            {
                using var way = Begin("Shop", manager => manager.SshOf("Shop").Hub = new("maria-pop", [], []));
                way.Line("GitHub, as maria-pop");
                way.See("maria@example.com, everywhere else");
                var change = Parts<System.Windows.Controls.Button>(way.Shell.Panel!).Last(button => button.IsVisible && (AutomationProperties.GetName(button).StartsWith("Change…") || button.Content as string == "Change…" || Parts<System.Windows.Controls.TextBlock>(button).Any(text => text.Text == "Change…")));
                change.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                way.Title("Name in your commits");
                way.Box(0).Text = "Maria P.";
                way.Press("Save");
                Came(way, "author Maria P. maria@example.com");
            }),
            ("SSH: the guided path makes the key, registers it, signs and proves all of it with a start", () =>
            {
                using var way = Begin("Test", manager =>
                {
                    var test = manager.SshOf("Test");
                    test.Hub = new("maria-pop", [], []);
                    test.About = new("", "", false, "", [new(SampleManager.Home + "/notes", "https://github.com/maria-pop/notes.git")]);
                });
                way.Line("Set up everything in one go").Title("Set up SSH in Test");
                way.Press("Next").See("The passphrase needs at least");
                Secret(way, 0, SampleSsh.Passphrase); Secret(way, 1, SampleSsh.Passphrase);
                way.Press("Next").See("Should the key be ready after every start of Linux?");
                way.Tick("Keep the passphrase in this Linux").IsChecked = true;
                way.Press("Create the key").See("Signed in as maria-pop");
                Came(way, "ssh Test: make ed25519 256 id_ed25519 maria@test Start");
                way.Press("Next").See("Sign every commit");
                Came(way, "ssh Test: register id_ed25519 maria@test access");
                Came(way, "ssh Test: register id_ed25519 maria@test signing");
                way.Until(() => Said(way).Contains("lead " + SampleManager.Home + "/notes"), "The project did not change.");
                way.Box(0).Text = "Maria Pop"; way.Box(1).Text = "maria@example.com";
                way.Press("Next").See("Everything works in Test.").See("It comes back after a start");
                Came(way, "ssh Test: sign id_ed25519 True");
                way.Press("Close");
            }),
            ("SSH: a refusal of Linux stands in the panel in plain words, and the form keeps what was typed", () =>
            {
                using var way = Begin();
                Item(way, "deploy", "Rename…");
                way.Box().Text = "deploy_2";
                way.Manager.SshOf("Shop").Refuses = "not-changed";
                way.Press("Rename").See("Shop couldn't change the key. It is as it was before.");
                Check(way.Box().Text == "deploy_2", "What was typed is gone.");
            }),
            ("SSH: every refusal of SSH has its own words", () =>
            {
                foreach (string key in Spoken.All.Keys.Where(key => key.StartsWith("problem.ssh-refused.")))
                {
                    string said = Lang.Say(key, "Shop", "work");
                    Check(said.Length > 10 && !said.Contains('{'), key + ": " + said);
                }
            }),
            ("SSH Manager opens its own keys, and the folder of SSH opens in Windows", () =>
            {
                using var way = Begin();
                Item(way, "camera", "Open it");
                Came(way, "open SSH Manager");
                way.Press("More").Press("Open the SSH folder");
                way.Until(() => way.Manager.Done.Any(one => one.StartsWith("files Shop") && one.Contains(".ssh")), "The folder did not open: " + Said(way));
            })
        ];
    }
}
