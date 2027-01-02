using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>GitHub, other Git sites, signed commits and accounts for folders.</summary>
internal sealed partial class SshPage
{
    /// <summary>Where a person pastes a public key.</summary>
    private static readonly Dictionary<string, (string Name, string Keys)> Sites = new()
    {
        [GitHubSite] = ("GitHub", "https://github.com/settings/keys"), ["gitlab.com"] = ("GitLab", "https://gitlab.com/-/user_settings/ssh_keys"),
        ["bitbucket.org"] = ("Bitbucket", "https://bitbucket.org/account/settings/ssh-keys/"), ["codeberg.org"] = ("Codeberg", "https://codeberg.org/user/settings/keys")
    };
    private static string SiteName(string address) => Sites.TryGetValue(address, out var site) ? site.Name : address;
    private static string Title(Here here) => $"{here.Login}@{Plain(here.Name)}";
    /// <summary>The key that GitHub gets from this login, as far as somebody can know it.</summary>
    private KeyFile? HubKey(Here here) => here.Ssh.Keys.FirstOrDefault(key => Uses(here, key.Name).Any(use => use.Glyph == "code" && use.Short == "GitHub"));

    private IEnumerable<UIElement> GitLines(Here here)
    {
        if (!here.Ssh.HasGit)
        {
            yield return new PanelLine("code", Lang.Say("ssh.git.none", here.Name), Lang.Say("ssh.git.none.why"), new Command(Lang.Say("ssh.git.none.go"), () => window.ShowTools(here.Row)).Button(Look.Link));
            yield break;
        }
        var key = HubKey(here);
        string signed = here.Git is { Signs: true } git ? git.Key : "";
        string who = here.Hub?.Account is { Length: > 0 } account ? Lang.Say("ssh.git.as", account) : "GitHub";
        bool lacks = Lacks(here);
        string what = here.Git is null ? Lang.Say("ssh.git.looks") : key is null && signed.Length == 0 ? Lang.Say("ssh.git.nothing")
            : key is not null && signed == key.Name ? Lang.Say("ssh.git.both", signed) : key is null ? Lang.Say("ssh.git.signs", signed) : signed.Length > 0 ? Lang.Say("ssh.git.two", key.Name, signed) : Lang.Say("ssh.git.pushes", key.Name);
        yield return Leads("code", who, lacks ? $"{what}. {Lang.Say("ssh.git.unverified")}" : what, () => Git(here), lacks ? State.Caution : null);
        foreach (var one in here.Sites.Where(one => one.Name != GitHubSite)) yield return Leads("globe", SiteName(one.Name), one.Key.Length > 0 ? Lang.Say("ssh.git.pushes", one.Key) : StateOf(one).Words, () => Site(here, one.Name));
        foreach (var one in here.Ssh.Accounts) yield return Leads("profile", Lang.Say("ssh.account.in", Short(here, one.Folder)), Lang.Say("ssh.account.line", one.Name, one.Address, one.Key), () => Account(here, one));
    }

    /// <summary>Commits are signed, and GitHub was asked and doesn't know this key for signatures.</summary>
    private static bool Lacks(Here here) => here is { Git: { Signs: true } git, Hub: { Account.Length: > 0, Signing: { } list } } && here.Key(git.Key) is { } key && !GitHubKeys.Has(list, key.Public);

    private async Task Git(Here here)
    {
        if (here.Git is null || here.Hub is null) here = await Renew(here, git: true);
        if (here.Git is not { } git) { await window.ShowTools(here.Row); return; }
        var hub = here.Hub!;
        var key = HubKey(here);
        var entry = here.GitHub;
        GitProject[] pushed = [.. git.Projects.Where(one => one.Address.Length > 0)], web = [.. pushed.Where(one => one.OverSsh.Length > 0)];
        string signer = git.Key.Length > 0 ? git.Key : key?.Name ?? Likely(here);
        var signing = here.Key(signer);
        PanelLine account = hub.Account switch
        {
            { Length: > 0 } name => new("check", Lang.Say("ssh.git.signedin", name), Lang.Say("ssh.git.cli"), new Command(Lang.Say("ssh.git.another"), () => SignIn(here)).Button(Look.Link)),
            null => new("information", Lang.Say("ssh.git.nocli", here.Name), Lang.Say("ssh.git.nocli.why")),
            _ => new("profile", Lang.Say("ssh.git.signedout"), Lang.Say("ssh.git.signedout.why"), new Command(Lang.Say("ssh.git.signin"), () => SignIn(here)).Button(Look.Link))
        };
        string said = entry is null ? Lang.Say("ssh.git.key.untested") : StateOf(entry) is var (_, words, detail) && detail.Length > 0 ? $"{words}. {detail}" : words;
        PanelLine access = key is null ? new("key", Lang.Say("ssh.git.nokey"), Lang.Say("ssh.git.nokey.why"), new Command(Lang.Say("ssh.git.choose"), () => Site(here, GitHubSite)).Button(Look.Link))
            : new(entry is { Said: not "" and not "in" } ? "warning" : "check", Lang.Say("ssh.git.key", key.Name), GitHubKeys.Has(hub.Access, key.Public) ? Lang.Say("ssh.git.key.known", said) : said, new Command(Lang.Say("ssh.git.change"), () => Site(here, GitHubSite)).Button(Look.Link)) { State = entry is { Said: not "" and not "in" } ? State.Caution : State.Normal };
        bool isOn = git.Signs;
        CheckBox signs = Choice.Switch(Lang.Say("ssh.sign"), signing is null ? Lang.Say("ssh.sign.nokey") : signing.IsLoaded || !signing.IsLocked ? Lang.Say("ssh.sign.loaded", signer) : Lang.Say("ssh.sign.asks", signer), () => isOn, async on =>
        {
            await here.Way.SignWith(signer, on);
            isOn = on;
            await Git(await Renew(here, git: true));
        });
        signs.IsEnabled = signing is { IsBroken: false } && !here.Ssh.ManagerSigns;
        var panel = Panel(Lang.Say("ssh.git.title"), here.Where, null, account, access,
            pushed.Length == 0 ? new PanelLine("code", Lang.Say("ssh.projects.none"), Lang.Say("ssh.projects.none.why"))
                : Leads("code", Lang.Count("ssh.projects.some", pushed.Length, pushed.Length - web.Length),
                    web.Length == 0 ? Lang.Say("ssh.projects.all") : Lang.Count("ssh.projects.web", web.Length, Names(web)), () => Projects(here), web.Length > 0 ? State.Caution : null),
            Words.Section(Lang.Say("ssh.signature")), signs,
            here.Ssh.ManagerSigns ? new PanelLine("vault", Lang.Say("ssh.sign.manager"), Lang.Say("ssh.sign.manager.why")) : null,
            Lacks(here) ? new PanelLine("warning", Lang.Say("ssh.git.unverified"), Lang.Say("ssh.sign.list"), new Command(Lang.Say("ssh.sign.register"), async () =>
            {
                await here.Way.Register(git.Key, Title(here), true);
                await Git(await Renew(here, git: true));
                Command.Tell(Outcome.Verified, Lang.Say("ssh.sign.registered", git.Key));
            }).Button(Look.Link)) { State = State.Caution } : null,
            Words.Section(Lang.Say("ssh.accounts")),
            new PanelLine("profile", git.Name.Length > 0 ? git.Name : Lang.Say("ssh.author.none"), git.Address.Length > 0 ? Lang.Say("ssh.author.rest", git.Address) : Lang.Say("ssh.author.none.why"), new Command(Lang.Say("ssh.git.change"), () => Author(here)).Button(Look.Link)),
            new Stack([.. here.Ssh.Accounts.Select(one => Leads("folder", Short(here, one.Folder), Lang.Say("ssh.account.short", one.Address, one.Key), () => Account(here, one)))]),
            new Cluster(new Command(Lang.Say("ssh.account.add"), () => Account(here, null), "add").Button(Look.Quiet), new Command(Lang.Say("ssh.site.open"), () => Site(here), "globe").Button(Look.Quiet)));
        panel.SetButtons(new Command(Lang.Say("ssh.test.all"), () => TestAll(here), "testAccess").Button(Look.Main));
        window.Open(panel);
    }

    /// <summary>A few names, and how many more there are.</summary>
    private static string Names(IReadOnlyList<GitProject> some) => string.Join(", ", some.Take(2).Select(NameOf)) + (some.Count > 2 ? Lang.Say("ssh.names.more", some.Count - 2) : "");
    private static string NameOf(GitProject one) => one.Folder[(one.Folder.LastIndexOf('/') + 1)..];

    private async Task SignIn(Here here)
    {
        bool isIn = await here.Way.SignIn();
        await Git(await Renew(here, git: true));
        if (!isIn) Command.Tell(Outcome.Cancelled, Lang.Say("ssh.git.notin"));
    }

    private Task Author(Here here)
    {
        TextBox name = new() { Text = here.Git?.Name ?? "" }, address = new() { Text = here.Git?.Address ?? "" };
        Field called = new(Lang.Say("ssh.field.name"), name), mail = new(Lang.Say("ssh.field.mail"), address, Lang.Say("ssh.field.mail.why"));
        var form = new Form(called, mail);
        CheckPerson(form, called, name, mail, address);
        var panel = Panel(Lang.Say("ssh.author"), here.Where, null, form, Words.Small(Lang.Say("ssh.author.why")));
        panel.SetButtons(form.Submit(Lang.Say("ssh.save"), async () => { await here.Way.NameAuthor(name.Text, address.Text); await Git(await Renew(here, git: true)); }).Button(Look.Main));
        return Show(panel);
    }

    private static void CheckPerson(Form form, Field called, TextBox name, Field mail, TextBox address)
    {
        form.Check(called, () => name.Text.Trim().Length > 0 ? null : Lang.Say("dev.git.name.missing"));
        form.Check(mail, () => IsMail(address.Text) ? null : Lang.Say("dev.git.address.wrong"));
    }
    private static bool IsMail(string text) => text.Trim() is { Length: > 2 } mail && mail.IndexOf('@') is > 0 and var at && at < mail.Length - 1 && !mail.Any(char.IsWhiteSpace);

    /// <summary>Another name, address and key for every project in a folder.</summary>
    private Task Account(Here here, FolderAccount? old)
    {
        TextBox folder = new() { Text = old?.Folder ?? here.Ssh.Home + "/" }, name = new() { Text = old?.Name ?? here.Git?.Name ?? "" }, address = new() { Text = old?.Address ?? "" };
        var key = KeyPicker(here, old?.Key ?? "");
        var signs = Choice.Switch(Lang.Say("ssh.sign"), Lang.Say("ssh.account.signs"));
        signs.IsChecked = old?.Signs ?? true;
        Field where = new(Lang.Say("ssh.field.folder"), folder, Lang.Say("ssh.field.folder.why")), called = new(Lang.Say("ssh.field.name"), name), mail = new(Lang.Say("ssh.field.mail"), address), with = new(Lang.Say("ssh.key"), key, Lang.Say("ssh.account.key"));
        var form = new Form(where, called, mail, with, signs);
        string Folder() { string text = folder.Text.Trim(); if (text == "~" || text.StartsWith("~/", StringComparison.Ordinal)) text = here.Ssh.Home + text[1..]; return text.TrimEnd('/'); }
        form.Check(where, () => Folder() is var text && (text.Length == 0 || text[0] != '/' || text == here.Ssh.Home) ? Lang.Say("ssh.folder.wrong") : null);
        CheckPerson(form, called, name, mail, address);
        form.Check(with, () => key.Chosen is null ? Lang.Say("ssh.key.missing") : null);
        string rest = here.Git is { Name.Length: > 0 } git ? Lang.Say("ssh.account.rest", git.Name, git.Address) : "";
        var panel = Panel(Lang.Say("ssh.account"), here.Where, null, form, rest.Length > 0 ? Words.Small(rest) : null);
        Buttons(panel, old is null ? null : new Command(Lang.Say("ssh.account.remove"), async () =>
        {
            if (!await window.Ask(new ConfirmPanel(Lang.Say("ssh.account.remove.ask", Short(here, old.Folder)), Lang.Say("ssh.account.remove"), Lang.Say("ssh.account.remove.why")).Stays(Lang.Say("ssh.account.remove.stays", old.Key)))) return;
            await here.Way.RemoveAccount(old.Folder);
            await Renew(here, git: true);
            Ends(Lang.Say("ssh.account.removed", Short(here, old.Folder)));
        }, "delete").Button(Look.Quiet), form.Submit(Lang.Say("ssh.server.save.test"), async () =>
        {
            FolderAccount one = new(Folder(), name.Text.Trim(), address.Text.Trim(), key.Chosen!.Value, Is(signs));
            await here.Way.SaveAccount(one);
            if (old is not null && old.Folder != one.Folder) await here.Way.RemoveAccount(old.Folder);
            old = one;
            here = await Renew(here, git: true);
            if (one.Signs && await here.Way.TrySigning(one.Folder) is { IsGood: false } fault) { Command.Tell(Outcome.Warning, Lang.Say("ssh.account.unsigned", fault.Words)); return; }
            Ends(Lang.Say("ssh.account.done", Short(here, one.Folder), one.Address, one.Key));
        }).Button(Look.Main));
        return Show(panel);
    }

    /// <summary>A key for a site: the entry for ssh, the real fingerprint of the site, and where the person pastes the public half.</summary>
    private Task Site(Here here, string chosen = "gitlab.com")
    {
        string key = here.Server(chosen)?.Key ?? "";
        var site = new Picker<string>("") { Options = [.. Sites.Select(one => new Option<string>(one.Key, one.Value.Name) { Glyph = one.Key == GitHubSite ? "code" : "globe", Detail = one.Key }), new Option<string>("", Lang.Say("ssh.site.other")) { Glyph = "server", Detail = Lang.Say("ssh.site.other.why") }] };
        site.Choose(chosen);
        var with = KeyPicker(here, key.Length > 0 ? key : Likely(here));
        var address = new TextBox();
        Field where = new(Lang.Say("ssh.field.site"), address, Lang.Say("ssh.field.site.why")), pick = new(Lang.Say("ssh.key"), with);
        var how = new ContentControl { Focusable = false };
        var form = new Form(new Field(Lang.Say("ssh.site"), site), where, pick);
        form.Check(where, () => site.Chosen?.Value == "" && ServerLine.Read(address.Text) is null ? Lang.Say("ssh.address.wrong.site") : null);
        form.Check(pick, () => with.Chosen is null ? Lang.Say("ssh.key.missing") : null);
        var page = new Command(Lang.Say("ssh.site.page", "GitLab"), () => { if (site.Chosen?.Value is { Length: > 0 } one) return Jsy.Desktop.Outside.Web(Sites[one].Keys); return Task.CompletedTask; }, "globe");
        var test = form.Submit(Lang.Say("ssh.server.test"), async () =>
        {
            string name = site.Chosen!.Value;
            bool isOther = name.Length == 0;
            var line = ServerLine.Read(isOther ? address.Text : name)!;
            if (isOther) name = line.Address;
            SshServer one = new(name, line.Address, line.Login.Length > 0 ? line.Login : "git", line.Port > 0 ? line.Port : 22, with.Chosen!.Value, "");
            await here.Way.SaveServer(one, here.Server(name) is { IsOwn: true } ? name : "");
            here = await Renew(here);
            if (!isOther && await here.Way.TrustSite(name) is { IsGood: false } fault)
            {
                // The site publishes its fingerprints. Another one is never offered for a comparison.
                if (fault.Reason == "changed") Problems.Tell(Lang.Say("ssh.site.false", SiteName(name)));
                else TellFault(SiteName(name), fault);
                return;
            }
            await TestSite(here, name);
        }, "testAccess");
        void Say()
        {
            string one = site.Chosen?.Value ?? "", name = one.Length > 0 ? SiteName(one) : Lang.Say("ssh.site.it");
            where.Visibility = one.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            (page.IsHidden, page.Words) = (one.Length == 0, Lang.Say("ssh.site.page", name));
            string place = one switch
            {
                GitHubSite => Lang.Say("ssh.site.github"),
                "gitlab.com" => Lang.Say("ssh.site.gitlab"), _ => Lang.Say("ssh.site.any")
            };
            how.Content = new Instructions().Add(Lang.Say("ssh.key.copy"), "", with.Chosen is { } now ? here.Key(now.Value)?.Public ?? "" : "", Lang.Say("ssh.public"))
                .Add(Lang.Say("ssh.site.paste", name), place, one.Length > 0 ? Sites[one].Keys : "", Lang.Say("ssh.field.address"))
                .Add(Lang.Say("ssh.site.test"), one.Length > 0 ? Lang.Say("ssh.site.knows", name) : Lang.Say("ssh.site.compares"));
        }
        site.Changed += one => { if (here.Server(one.Value)?.Key is { Length: > 0 } used) with.Choose(used); Say(); };
        with.Changed += _ => Say();
        Say();
        var panel = Panel(chosen == GitHubSite ? Lang.Say("ssh.site.key") : Lang.Say("ssh.site.title"), here.Where, null, form, how);
        panel.SetButtons(page.Button(), test.Button(Look.Main));
        return Show(panel);
    }

    private async Task TestSite(Here here, string name)
    {
        var answer = await here.Way.Test(name, isGit: true);
        here = await Renew(here, git: true);
        var one = here.Server(name)!;
        if (answer.IsGood) { Ends(answer.Account.Length > 0 ? Lang.Say("ssh.site.in.who", SiteName(name), answer.Account) : Lang.Say("ssh.test.in", SiteName(name))); return; }
        if (answer.Reason == "unknown") await First(here, one, null, now => TestSite(now, name));
        else if (answer.Reason == "changed") await Changed(here, one);
        else if (answer.Reason == "refused") Problems.Tell(Lang.Say("ssh.site.refused", SiteName(name)));
        else TellFault(SiteName(name), answer);
    }

    /// <summary>Lead projects from HTTPS to SSH.</summary>
    private Task Projects(Here here, IReadOnlyList<GitProject>? some = null, string place = "")
    {
        some ??= here.Git?.Projects ?? [];
        var web = some.Where(one => one.OverSsh.Length > 0).Select(one => (Project: one, Tick: Choice.Tick(NameOf(one), Lang.Say("ssh.projects.becomes", Short(here, one.Folder), one.OverSsh)))).ToList();
        foreach (var (_, tick) in web) tick.IsChecked = true;
        GitProject[] good = [.. some.Where(one => one.OverSsh.Length == 0 && one.Address.Length > 0)];
        var panel = Panel(Lang.Say("ssh.projects"), place.Length > 0 ? Lang.Say("ssh.projects.in", here.Name, Short(here, place)) : here.Where, null,
            Words.Body(Lang.Say("ssh.projects.why")),
            web.Count > 0 ? Words.Section(Lang.Say("ssh.projects.https")) : null, new Stack([.. web.Select(one => new PanelLine(one.Tick))]),
            good.Length > 0 ? Words.Section(Lang.Say("ssh.projects.ssh")) : null,
            new Stack([.. good.Select(one => new PanelLine("check", NameOf(one), here.Ssh.Accounts.FirstOrDefault(account => one.Folder.StartsWith(account.Folder + "/", StringComparison.Ordinal)) is { } own ? Lang.Say("ssh.projects.key", Short(here, one.Folder), own.Key) : Short(here, one.Folder)))]),
            some.Count == 0 ? Words.Small(Lang.Say("ssh.projects.nothing")) : null,
            new PanelLine("information", Lang.Say("ssh.projects.tried"), Lang.Say("ssh.projects.tried.why")));
        var go = new Command(Lang.Say("ssh.projects"), async () =>
        {
            List<string> done = [], left = [];
            string why = "";
            foreach (var (one, _) in web.Where(one => Is(one.Tick)).ToArray())
            {
                if (await here.Way.LeadProject(one.Folder, one.OverSsh) is { IsGood: false } fault) { left.Add(NameOf(one)); why = $"{Said(fault.Reason)}. {fault.Words}"; }
                else done.Add(NameOf(one));
            }
            here = await Renew(here, git: true);
            await Projects(here);
            if (left.Count > 0) (window.Panel?.Notices ?? window.Notices)?.Tell(Outcome.Warning, Lang.Say("ssh.projects.left", string.Join(", ", left)), details: why);
            else Command.Tell(Outcome.Verified, Lang.Say("ssh.projects.done", string.Join(", ", done)));
        });
        void Say()
        {
            var ticked = web.Where(one => Is(one.Tick)).ToArray();
            go.Words = ticked.Length == 1 ? Lang.Say("ssh.projects.one", NameOf(ticked[0].Project)) : Lang.Count("ssh.projects.go", ticked.Length);
            (go.Off, go.IsHidden) = (ticked.Length == 0 ? Lang.Say("ssh.projects.choose") : null, web.Count == 0);
        }
        Hear(Say, [.. web.Select(one => one.Tick)]);
        Say();
        panel.SetButtons(new Command(Lang.Say("ssh.projects.folder"), async () =>
        {
            if (Pick.Folder("git-projects", Lang.Say("ssh.projects.folder.title"), $@"\\wsl.localhost\{here.Name}{here.Ssh.Home.Replace('/', '\\')}") is not { } chosen) return;
            if (InLinux(chosen, here.Name) is not { } inside) { Problems.Tell(Lang.Say("ssh.projects.outside", here.Name)); return; }
            await Projects(here, (await here.Way.Git(inside, closing)).Projects, inside);
        }, "folder").Button(), go.Button(Look.Main));
        return Show(panel);
    }

    /// <summary>A folder that Windows chose in this Linux, as Linux calls it. Null when it lies elsewhere.</summary>
    internal static string? InLinux(string path, string linux)
    {
        string[] parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return path.StartsWith(@"\\", StringComparison.Ordinal) && parts.Length > 1 && parts[0].ToLowerInvariant() is "wsl.localhost" or "wsl$" && parts[1].Equals(linux, StringComparison.OrdinalIgnoreCase) ? "/" + string.Join('/', parts[2..]) : null;
    }

    private async Task TestAll(Here here)
    {
        var proof = new Proof(this, here, HubKey(here)?.Name ?? here.Git?.Key ?? "", isStarted: false);
        var panel = Panel(Lang.Say("ssh.test.all"), here.Where, null, proof);
        window.Open(panel);
        await proof.Run();
        await Renew(here, git: true);
    }
}
