using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>Everything that opens this Linux or may change it, in one list: logins, passwords, SSH keys and the SSH server. Each one can be taken away here.</summary>
internal sealed class AccessPanel : AskedPanel
{
    private readonly MainWindow window;
    private readonly IManager manager;
    private readonly LinuxRow row;

    public AccessPanel(MainWindow window, IManager manager, LinuxRow row)
    {
        (this.window, this.manager, this.row) = (window, manager, row);
        (Title, Detail) = (Lang.Say("access.title", row.Name), row.System);
    }

    public void Fill(Access access)
    {
        List<UIElement> lines = [Words.Small(Lang.Say("access.lead")), Words.Section(Lang.Say("access.logins"))];
        foreach (var login in access.Logins)
        {
            string may = Lang.Say("access.right." + login.Right.ToString().ToLowerInvariant());
            var asks = Choice.Switch(Lang.Say("access.asks"), Lang.Say("access.asks.why"));
            asks.IsChecked = login.Right == AdminRight.Asks;
            asks.IsEnabled = login.Password == PasswordState.Set || login.Right == AdminRight.Asks;
            if (!asks.IsEnabled) Choice.Explain(asks, Lang.Say("access.asks.first"));
            // Not the click alone: a screen reader turns a switch without one.
            asks.Checked += Set;
            asks.Unchecked += Set;
            async void Set(object? sender, RoutedEventArgs e)
            {
                // Afterwards everything is read again, so the switch shows what is true.
                try { try { await manager.SetAsks(row.Target, login.Name, asks.IsChecked == true); } finally { await window.ShowAccess(row, this); } }
                catch (Problem problem) { Problems.Tell(Problems.Say(problem, row.Name)); }
            }
            var word = new Command(Lang.Say(login.Password == PasswordState.Set ? "access.password.new" : "access.password.set"), async () => { await manager.ChoosePassword(row.Target, login.Name); await window.ShowAccess(row, this); }, "lock");
            word.Off = access.CanChoosePassword ? null : Lang.Say("access.password.cant");
            var usual = new Command(Lang.Say("login.make"), async () => { await manager.MakeUsual(row.Target, login.Name); await window.ShowAccess(row, this); }, "setDefault") { IsHidden = login.IsDefault };
            var remove = new Command(Lang.Say("login.remove"), async () =>
            {
                var files = LoginPanel.Files(login.Name);
                if (await window.Ask(LoginPanel.Remove(row, login.Name, files))) await manager.RemoveLogin(row.Target, login.Name, files.IsChecked == true);
                await window.ShowAccess(row, this);
            }, "delete") { IsDanger = true, IsHidden = login.Uid < 1000, Off = login.IsDefault ? Lang.Say("login.remove.usual") : null };
            // An empty one opens the login for everybody who can type in this Linux, which is something else than none.
            string has = Lang.Say(login.Password switch { PasswordState.Set => "access.password.is", PasswordState.Empty => "access.password.empty", _ => "access.password.none" });
            lines.Add(new LineDisclosure("profile", login.IsDefault ? Lang.Say("access.usual", login.Name) : login.Name, may + ". " + has,
                new Stack(asks, new Cluster(word.Button(), usual.Button(), remove.Button(Look.Quiet)), new FactGrid(new Fact(Lang.Say("access.number"), login.Uid.ToString(Lang.Culture)), new Fact(Lang.Say("access.shell"), login.Shell)), Rules(login.Rules)))
                { DetailState = login.Password == PasswordState.Empty ? State.Caution : State.Normal });
        }
        lines.Add(new LineButton(new Command(Lang.Say("login.add"), () => { window.Open(new LoginPanel(row, async (name, may, usual) =>
        {
            await manager.AddLogin(row.Target, name, may, usual);
            await manager.ChoosePassword(row.Target, name);
            await window.ShowAccess(row);
        }) { Previous = this }); }, "addMember"), Lang.Say("login.add.why")));
        if (access.Rules.Count > 0)
        {
            // Exactly as they stand in Linux, with the file of each, for whoever knows them.
            var all = new Stack([.. access.Rules.GroupBy(rule => rule.File).Select(file => new Fact(file.Key, string.Join("\n", file.Select(rule => rule.Text))) { CanCopy = true })]);
            lines.Add(new Disclosure(Lang.Count("access.rules.show", access.Rules.Count), Lang.Say("access.rules.hide"), all));
        }
        var opens = access.Keys.Where(key => key.OpensThis).ToArray();
        lines.Add(Words.Section(Lang.Say("access.keys")));
        if (opens.Length == 0) lines.Add(Words.Small(Lang.Say("access.keys.none")));
        foreach (var key in opens)
        {
            var forget = new Command(Lang.Say("access.forget"), async () =>
            {
                if (await window.Ask(new ConfirmPanel(Lang.Say("access.forget.title", Whose(key)), Lang.Say("access.forget"), Lang.Say("access.forget.message", row.Name)).Goes(Lang.Say("access.forget.goes", key.Login)).Stays(Lang.Say("access.forget.stays"))))
                    await manager.Forget(row.Target, key);
                await window.ShowAccess(row, this);
            }, "delete");
            lines.Add(new LineDisclosure("key", Whose(key), Lang.Say("access.key.opens", key.Login), new Stack(Known(key), new Cluster(forget.Button()))));
        }
        lines.Add(new PanelLine("server", Lang.Say("access.server"), Lang.Say(access.Server switch { null => "access.server.none", true => "access.server.on", _ => "access.server.off" })));
        var locked = access.Keys.Where(key => !key.OpensThis).ToArray();
        if (locked.Length > 0)
        {
            lines.Add(Words.Section(Lang.Say("access.own")));
            lines.AddRange(locked.Select(key => new LineDisclosure("key", Whose(key), Lang.Say(key.IsLocked ? "access.own.locked" : "access.own.open"), Known(key)) { DetailState = key.IsLocked ? State.Normal : State.Caution }));
        }
        Body = new Stack([.. lines]);
    }

    /// <summary>What sudo itself says that this login may do.</summary>
    private static UIElement? Rules(IReadOnlyList<string> rules) => rules.Count == 0 ? null : new Fact(Lang.Say("access.may"), string.Join("\n", rules)) { CanCopy = true };

    /// <summary>Everything about a key that is not secret.</summary>
    private static Stack Known(SshKey key) => new(new Fact(Lang.Say("access.key.kind"), key.Type), new Fingerprint(Lang.Say("access.key.print"), key.Fingerprint),
        key.Options.Length > 0 ? new Fact(Lang.Say("access.key.limits"), key.Options) : null, new Fact(Lang.Say("access.key.file"), key.File) { CanCopy = true },
        key.Changed is { } time ? new Fact(Lang.Say("access.key.changed"), Lang.When(time.ToLocalTime())) : null);

    private static string Whose(SshKey key) => key.Comment.Length > 0 ? key.Comment : System.IO.Path.GetFileName(key.File);
}
