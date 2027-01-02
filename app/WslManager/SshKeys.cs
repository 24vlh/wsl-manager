using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>What a key is used for, in its row and on its own page.</summary>
/// <param name="Goes">What stops working without the key.</param>
internal sealed record KeyUse(string Short, string Glyph, string Title, string Detail, string Goes, Func<Task> Go);

/// <summary>Keys: what the list says about one, and every page that changes one.</summary>
internal sealed partial class SshPage
{
    /// <summary>A name that nobody typed: "id_ed25519" is free in a new Linux, later one with the name of this Linux.</summary>
    private static string FreeName(Here here, string wish)
    {
        bool IsFree(string name) => here.Ssh.Keys.All(key => key.Name != name);
        if (IsFree(wish)) return wish;
        string longer = wish + "_" + Plain(here.Name);
        for (int number = 2; ; number++) { if (IsFree(longer)) return longer; longer = $"{wish}_{Plain(here.Name)}{number}"; }
    }
    private static string Plain(string name) => new([.. name.ToLowerInvariant().Select(sign => char.IsAsciiLetterOrDigit(sign) || sign is '-' or '_' ? sign : '-')]);

    internal static string Kind(string type, int bits) => type == "ED25519" ? "Ed25519" : type.Length == 0 ? Lang.Say("ssh.kind.old") : bits > 0 ? $"{type} {bits}" : type;

    private static (State State, string Words, string Detail) StateOf(KeyRow row)
    {
        if (row.Vault is { } vault) return vault.IsLoaded ? (State.Active, Lang.Say("ssh.key.loaded"), "") : (State.Inactive, Lang.Say("ssh.key.unloaded"), Lang.Say("ssh.key.vault.opens"));
        var key = row.File!;
        if (key.IsBroken) return (State.Error, Lang.Say("ssh.key.broken"), Wrong(key));
        if (key.HasTrouble && !key.IsLoaded) return (State.Caution, Lang.Say("ssh.key.unloaded"), Lang.Say("ssh.key.trouble"));
        if (key.IsLoaded) return (State.Active, Lang.Say("ssh.key.loaded"), key.Opens == KeyOpens.Start ? "" : Lang.Say("ssh.key.until"));
        return (State.Inactive, Lang.Say("ssh.key.unloaded"), key.IsLocked ? "" : Lang.Say("ssh.key.free"));
    }

    private static string Wrong(KeyFile key) => key.Half switch
    {
        PublicHalf.Missing => Lang.Say("ssh.half.missing"),
        PublicHalf.Broken => Lang.Say("ssh.half.broken"),
        PublicHalf.Other => Lang.Say("ssh.half.other"),
        _ => Lang.Say("ssh.half.open")
    };

    private static string Opening(KeyFile key) => key.Opens switch
    {
        KeyOpens.Start => Lang.Say("ssh.opens.start"),
        KeyOpens.Window => Lang.Say("ssh.opens.window"),
        KeyOpens.Use => Lang.Say("ssh.opens.use"),
        KeyOpens.Elsewhere => Lang.Say("ssh.opens.elsewhere"),
        _ => key.IsLocked ? Lang.Say("ssh.opens.each") : Lang.Say("ssh.opens.free")
    };

    private List<KeyUse> Uses(Here here, string name)
    {
        List<KeyUse> uses = [];
        var key = here.Key(name);
        bool isSign = here.Signs(name);
        // Without an entry of its own, ssh tries the usual names, and only GitHub can say which one it takes.
        bool isHub = here.GitHub is { } hub ? hub.Key == name : key is not null && key.Name.StartsWith("id_", StringComparison.Ordinal) && GitHubKeys.Has(here.Hub?.Access, key.Public);
        string who = here.Hub?.Account ?? "";
        // The name of a server stays as it is written, words at the beginning get a capital letter.
        string First(string said) => uses.Count == 0 ? char.ToUpper(said[0], Lang.Culture) + said[1..] : said;
        if (isHub) uses.Add(new("GitHub", "code", "GitHub", who.Length > 0 ? Lang.Say("ssh.use.github.who", who) : Lang.Say("ssh.use.github"), Lang.Say("ssh.goes.github"), () => Git(here)));
        if (isSign) uses.Add(new(First(Lang.Say("ssh.use.signs")), "signature", Lang.Say("ssh.use.signature"), Lang.Say("ssh.use.signature.why", here.Login), Lang.Say("ssh.goes.signature"), () => Git(here)));
        foreach (var one in here.Sites.Where(one => one.Key == name && one.Name != GitHubSite)) uses.Add(new(SiteName(one.Name), "code", SiteName(one.Name), Lang.Say("ssh.use.github"), Lang.Say("ssh.goes.site", SiteName(one.Name)), () => Site(here, one.Name)));
        foreach (var one in here.Servers.Where(one => one.Key == name)) uses.Add(new(one.Name, "server", one.Name, StateOf(one) is var now && now.Detail.Length > 0 ? $"{now.Words}. {now.Detail}" : now.Words, Lang.Say("ssh.goes.server", one.Name), () => Show(here, one)));
        foreach (var one in here.Ssh.Accounts.Where(one => one.Key == name)) uses.Add(new(First(Lang.Say("ssh.use.folder", Short(here, one.Folder))), "folder", Lang.Say("ssh.use.folder.title", Short(here, one.Folder)), one.Address, Lang.Say("ssh.goes.folder", Short(here, one.Folder)), () => Account(here, one)));
        return uses;
    }

    /// <summary>A folder in the home of this login begins with ~.</summary>
    private static string Short(Here here, string folder) => folder == here.Ssh.Home ? "~" : folder.StartsWith(here.Ssh.Home + "/", StringComparison.Ordinal) ? "~" + folder[here.Ssh.Home.Length..] : folder;
    private static string About(Here here, KeyFile key) => Lang.Say("ssh.about", Kind(key.Type, key.Bits), here.Name, here.Login);

    private static bool CanLoad(KeyFile key) => key is { IsBroken: false, IsLoaded: false };
    /// <summary>A kept passphrase opens the key by itself, unless it failed at the start.</summary>
    private static bool Wants(KeyFile key) => key.IsLocked && (!key.IsKept || key.HasTrouble);

    private IEnumerable<Command?> Menu(KeyFile key)
    {
        var now = here!;
        return
        [
            key.IsBroken ? new Command(Lang.Say("ssh.key.repair"), () => Repair(now, key), "repair") : new Command(Lang.Say("ssh.key.show"), () => Show(now, key), "information"),
            key.Public.Length == 0 || key.IsBroken && key.Half != PublicHalf.There ? null : new Command(Lang.Say("ssh.key.copy"), () => CopyPublic(key), "copy"),
            key.IsBroken ? null : new Command(Lang.Say("ssh.key.opens"), () => Opens(now, key), "autoLoad"), null,
            key.IsBroken ? null : new Command(key.IsLocked ? Lang.Say("ssh.key.passphrase") : Lang.Say("ssh.key.passphrase.add"), () => Passphrase(now, key), "lock"),
            new Command(Lang.Say("ssh.key.rename"), () => Rename(now, key), "edit"), new Command(Lang.Say("ssh.key.remove"), () => Remove(now, key), "delete")
        ];
    }

    private static void CopyPublic(KeyFile key) => Command.Copy(key.Public, Lang.Say("ssh.key.copied", key.Name));

    private async Task Load(Here here, KeyFile key)
    {
        if (Wants(key)) { LoadSome(here, [key]); return; }
        await here.Way.LoadKey(key.Name);
        await Renew(here);
        Reopen(here, key.Name);
    }

    private async Task Unload(Here here, KeyFile key)
    {
        await here.Way.UnloadKey(key.Name);
        await Renew(here);
        Reopen(here, key.Name);
    }

    private async Task LoadAll(Here here)
    {
        KeyFile[] some = [.. here.Ssh.Keys.Where(CanLoad)];
        foreach (var key in some.Where(key => !Wants(key))) await here.Way.LoadKey(key.Name);
        here = some.Any(key => !Wants(key)) ? await Renew(here) : here;
        if (some.Where(Wants).ToArray() is { Length: > 0 } locked) LoadSome(here, locked);
    }

    /// <summary>One field for each key. A wrong passphrase stops nothing of the others.</summary>
    private void LoadSome(Here here, KeyFile[] some)
    {
        bool isOne = some.Length == 1;
        var fields = some.Select(key => (Key: key, Field: new SecretField(isOne ? Lang.Say("ssh.field.passphrase.this") : Lang.Say("ssh.field.passphrase.of", key.Name.Replace("_", "__"))) { IsOptional = !isOne })).ToList();
        var form = new Form([.. fields.Select(one => one.Field)]);
        var panel = Panel(isOne ? Lang.Say("ssh.load.one", some[0].Name) : Lang.Say("ssh.load.title"), here.Where, null, form,
            Words.Small(Lang.Say("ssh.load.why", here.Name)));
        var doing = form.Submit(Lang.Say("ssh.key.load"), async () =>
        {
            bool isGood = true;
            foreach (var (key, field) in fields.ToArray())
            {
                if (field.IsEmpty) continue;
                if (await With(field, word => here.Way.LoadKey(key.Name, word))) { field.Clear(); field.IsEnabled = false; fields.RemoveAll(one => one.Key == key); }
                else isGood = false;
            }
            await Renew(here);
            if (isGood) Close();
        }, "addToAgent");
        panel.SetButtons(doing.Button(Look.Main));
        window.Open(panel);
    }

    /// <summary>The open page of a key shows how it is now.</summary>
    private void Reopen(Here old, string name)
    {
        if (window.Panel is { HelpSubject: "ssh" } panel && panel.Title == name && here is { } now && now.IsSame(old) && now.Key(name) is { } key) Show(now, key);
    }

    private Task Show(Here here, KeyFile key)
    {
        var uses = Uses(here, key.Name);
        var panel = Panel(key.Name, About(here, key), null,
            Leads("autoLoad", OpensLong(key), key.IsKept ? Lang.Say("ssh.one.kept", here.Name) : key.IsLocked ? Lang.Say("ssh.one.notkept") : Lang.Say("ssh.one.nolock"), () => Opens(here, key), key.IsLocked ? null : State.Caution),
            new Fact(Lang.Say("ssh.public"), key.Public) { CanCopy = true },
            Words.Small(Lang.Say("ssh.public.why")),
            Words.Section(Lang.Say("ssh.key.uses")),
            uses.Count == 0 ? Words.Small(Lang.Say("ssh.one.uses.none")) : new Stack([.. uses.Select(use => Leads(use.Glyph, use.Title, use.Detail, use.Go))]),
            Words.Section(Lang.Say("ssh.change")),
            Leads("lock", key.IsLocked ? Lang.Say("ssh.key.passphrase") : Lang.Say("ssh.key.passphrase.add"), key.IsKept ? Lang.Say("ssh.one.passphrase.kept", here.Name) : Lang.Say("ssh.one.passphrase", here.Name), () => Passphrase(here, key)),
            Leads("edit", Lang.Say("ssh.key.rename"), Lang.Say("ssh.one.rename"), () => Rename(here, key)),
            Leads("delete", Lang.Say("ssh.key.remove"), Lang.Say("ssh.one.remove"), () => Remove(here, key)),
            new Disclosure(Lang.Say("ssh.one.file"), Lang.Say("ssh.one.file.hide"), new Stack(new Fact(Lang.Say("ssh.one.file.where"), $"{here.Ssh.Home}/.ssh/{key.Name}") { CanCopy = true }, key.Comment.Length > 0 ? new Fact(Lang.Say("ssh.field.comment"), key.Comment) : null, new Fingerprint(Lang.Say("ssh.fingerprint"), key.Fingerprint))));
        var (state, words, _) = StateOf(new KeyRow(key, null));
        panel.Status = new RowState { State = state, Label = words };
        panel.SetButtons((key.IsLoaded ? new Command(Lang.Say("ssh.key.unload"), () => Unload(here, key), "removeFromAgent") : new Command(Lang.Say("ssh.key.load"), () => Load(here, key), "addToAgent")).Button(), new Command(Lang.Say("ssh.key.copy"), () => CopyPublic(key), "copy").Button(Look.Main));
        return Show(panel);
    }

    private static string OpensLong(KeyFile key) => key.Opens switch
    {
        KeyOpens.Start => Lang.Say("ssh.way.start"), KeyOpens.Window => Lang.Say("ssh.way.window"),
        KeyOpens.Use => Lang.Say("ssh.way.use"), KeyOpens.Elsewhere => Lang.Say("ssh.opens.elsewhere"), _ => key.IsLocked ? Lang.Say("ssh.way.each") : Lang.Say("ssh.opens.free")
    };

    // ---- New ones

    private static readonly (string Type, int Bits)[] Kinds = [("ed25519", 256), ("rsa", 4096), ("rsa", 3072), ("ecdsa", 256), ("ecdsa", 384), ("ecdsa", 521)];

    private Task Create(Here here)
    {
        string Detail(int place) => place switch { 0 => Lang.Say("ssh.kind.ed"), 1 => Lang.Say("ssh.kind.rsa"), 2 => Lang.Say("ssh.kind.rsa.short"), _ => Lang.Say("ssh.kind.ecdsa") };
        var kind = new Picker<int>("") { Options = [.. Kinds.Select((one, place) => new Option<int>(place, one.Type == "ed25519" ? "Ed25519" : one.Type == "ecdsa" ? $"ECDSA P-{one.Bits}" : $"RSA {one.Bits}") { Glyph = "key", Detail = Detail(place) })] };
        var file = new TextBox { Text = FreeName(here, "id_ed25519") };
        var comment = new TextBox { Text = $"{here.Login}@{Plain(here.Name)}" };
        string usual = file.Text;
        kind.Changed += one => { if (file.Text == usual) file.Text = usual = FreeName(here, "id_" + Kinds[one.Value].Type); };
        kind.Choose(0);
        var (word, again) = (new SecretField(Lang.Say("ssh.field.passphrase"), SecretMode.New) { IsOptional = true }, new SecretField(Lang.Say("ssh.field.again"), SecretMode.Repeat) { IsOptional = true });
        again.Of = word;
        var ready = Choice.Switch(Lang.Say("ssh.way.start"), Lang.Say("ssh.new.ready", here.Name));
        Field name = new(Lang.Say("ssh.field.file"), file, Lang.Say("ssh.field.file.why", here.Ssh.Home)), said = new(Lang.Say("ssh.field.comment"), comment, Lang.Say("ssh.field.comment.why"));
        var form = new Form(new Field(Lang.Say("ssh.field.kind"), kind, Lang.Say("ssh.field.kind.why")), name, said, word, again, ready);
        form.Check(name, () => NameFault(here, file.Text));
        var panel = Panel(Lang.Say("ssh.new"), here.Where, null, form);
        panel.SetButtons(form.Submit(Lang.Say("ssh.new.go"), async () =>
        {
            var (type, bits) = Kinds[kind.Chosen?.Value ?? 0];
            using var secret = word.Read();
            await here.Way.MakeKey(type, bits, file.Text.Trim(), comment.Text.Trim(), Is(ready) ? KeyOpens.Start : secret.ToText().Length > 0 ? KeyOpens.Use : KeyOpens.Each, secret.ToText());
            var now = await Renew(here);
            if (now.Key(file.Text.Trim()) is { } made) await Show(now, made);
            Command.Tell(Outcome.Verified, Lang.Say("ssh.new.done", file.Text.Trim()));
        }, "generateKey").Button(Look.Main));
        return Show(panel);
    }

    private static string? NameFault(Here here, string name, string before = "")
    {
        name = name.Trim();
        return name.Length == 0 ? Lang.Say("ssh.name.missing")
            : name is "config" or "known_hosts" or "authorized_keys" or "environment" or "rc" || name.EndsWith(".pub", StringComparison.Ordinal) || name[0] is '-' or '.' || !name.All(sign => char.IsAsciiLetterOrDigit(sign) || sign is '-' or '_' or '.') ? Lang.Say("ssh.name.wrong")
            : name != before && here.Ssh.Keys.Any(key => key.Name == name) ? Lang.Say("ssh.name.taken", here.Name) : null;
    }

    /// <summary>A key that can be brought in, from Windows or from another Linux.</summary>
    private sealed record Found(string Name, string Type, int Bits, string Fingerprint, bool IsLocked, string From, string File, LinuxRow? Linux, string Login, bool HasPublic = true)
    {
        public CheckBox? Tick { get; set; }
        public SecretField? Field { get; set; }
    }

    /// <summary>Only Linux systems that run are looked through. A stopped one starts when the person presses its button.</summary>
    /// <param name="then">What goes on with the names of the keys that came. Otherwise the list says it.</param>
    private async Task Bring(Here here, Func<Here, string, Task>? then = null)
    {
        List<Found> found = [];
        Stack windows = new(), others = new(), secrets = new();
        Command go = null!;
        var form = new Form(windows, others, secrets);
        bool IsHere(Found one) => one.Fingerprint.Length > 0 && here.Ssh.Keys.Any(key => key.Fingerprint == one.Fingerprint);
        void Count()
        {
            int count = found.Count(one => one.Tick?.IsChecked == true);
            go.Words = count == 0 ? Lang.Say("ssh.bring.none") : Lang.Count("ssh.bring.count", count);
            go.Off = count == 0 ? Lang.Say("ssh.bring.choose") : null;
            foreach (var one in found.Where(one => one.Field is not null))
                if (one.Tick?.IsChecked == true != secrets.Children.Contains(one.Field)) { if (one.Tick?.IsChecked == true) secrets.Children.Add(one.Field); else secrets.Children.Remove(one.Field); }
        }
        PanelLine Line(Found one)
        {
            string from = one.Linux is { } row ? Lang.Say("ssh.bring.from.linux", Kind(one.Type, one.Bits), one.From, row.Name) : Lang.Say("ssh.bring.from", Kind(one.Type, one.Bits), one.From);
            if (!one.HasPublic) from = Lang.Say("ssh.bring.half", from);
            if (IsHere(one)) return new PanelLine("check", one.Name, Lang.Say("ssh.bring.same", from, here.Name));
            string name = FreeName(here, one.Name);
            one.Tick = Choice.Tick(one.Name, name == one.Name ? from : Lang.Say("ssh.bring.other", from, here.Name, name));
            one.Tick.Checked += (_, _) => Count();
            one.Tick.Unchecked += (_, _) => Count();
            if (one.IsLocked) one.Field = new SecretField(Lang.Say("ssh.field.passphrase.of", one.Name.Replace("_", "__")), SecretMode.Enter, one.HasPublic ? "" : Lang.Say("ssh.bring.passphrase"));
            return new PanelLine(one.Tick);
        }
        void Add(Stack place, Found one, bool isChosen) { found.Add(one); place.Children.Add(Line(one)); if (isChosen && one.Tick is { } tick) tick.IsChecked = true; }

        windows.Children.Add(Words.Section(Lang.Say("ssh.bring.windows")));
        var some = await manager.KeysInWindows();
        foreach (var key in some) Add(windows, Outside(key), false);
        if (some.Count == 0) windows.Children.Add(Words.Small(Lang.Say("ssh.bring.windows.none")));

        LinuxRow[] systems = [.. (pc?.Linux ?? []).Where(row => row is { IsMine: true, NeedsYou: false } && row.Id != here.Row.Id)];
        if (systems.Length > 0) others.Children.Add(Words.Section(Lang.Say("ssh.bring.linux")));
        async Task LookIn(LinuxRow row, UIElement? line)
        {
            var ssh = await manager.Ssh(row.Target).Look(closing);
            if (line is not null) others.Children.Remove(line);
            var keys = ssh.Keys.Where(key => !key.IsOpenToOthers).ToArray();
            foreach (var key in keys) Add(others, new Found(key.Name, key.Type, key.Bits, key.Fingerprint, key.IsLocked, ssh.Home + "/.ssh", key.Name, row, ssh.Login), false);
            if (keys.Length == 0) others.Children.Add(new PanelLine("terminal", row.Name, Lang.Say("ssh.bring.linux.none", ssh.Login)));
        }
        foreach (var row in systems)
        {
            if (row.Now == RowNow.Running)
            {
                try { await LookIn(row, null); }
                catch (Problem problem) { others.Children.Add(new PanelLine("warning", row.Name, Problems.Say(problem, row.Name))); }
                continue;
            }
            PanelLine line = null!;
            line = new PanelLine("terminal", row.Name, Lang.Say("ssh.bring.linux.stopped"), new Command(Lang.Say("ssh.bring.linux.look"), () => LookIn(row, line)).Button(Look.Link));
            others.Children.Add(line);
        }

        var file = new Command(Lang.Say("ssh.bring.file"), async () =>
        {
            if (Pick.File("ssh-key", new FileKind(Lang.Say("ssh.bring.file.kind"))) is not { } path) return;
            if (await manager.KeyIn(path) is not { } key) { Problems.Tell(Lang.Say("ssh.bring.file.wrong", Path.GetFileName(path))); return; }
            if (found.All(one => one.File != path)) Add(windows, Outside(key), true);
        }, "file");
        List<string> came = [];
        go = form.Submit(Lang.Say("ssh.bring.none"), async () =>
        {
            foreach (var one in found.Where(one => one.Tick is { IsChecked: true, IsEnabled: true }).ToArray())
            {
                string name = FreeName(here, one.Name);
                // Without a passphrase nothing is asked anyway.
                var opens = one.IsLocked ? KeyOpens.Use : KeyOpens.Each;
                if (!await With(one.Field, word => one.Linux is { } row ? here.Way.BringKeyFrom(row.Target, one.Login, one.File, name, opens, word) : here.Way.BringKey(name, one.File, opens, word))) return;
                came.Add(name);
                here = await Renew(here);
                one.Tick!.IsEnabled = false;
                one.Field?.Clear();
            }
            if (then is not null) { await then(here, came[0]); return; }
            Ends(Lang.Count("ssh.bring.done", came.Count, string.Join(", ", came), here.Name));
        }, "importFile");
        Count();
        var panel = Panel(Lang.Say("ssh.bring"), here.Where, null, Words.Body(Lang.Say("ssh.bring.why", here.Ssh.Home)), form);
        panel.SetButtons(file.Button(), go.Button(Look.Main));
        window.Open(panel);
    }

    private static Found Outside(KeyOutside key) => new(Path.GetFileName(key.File), key.Type, key.Bits, key.Fingerprint, key.IsLocked, Path.GetDirectoryName(key.File) ?? "", key.File, null, "", key.HasPublic);

    // ---- Changes

    /// <summary>The clear yes before a passphrase is kept.</summary>
    private static CheckBox KeepTick() => Choice.Tick(Lang.Say("ssh.keep"), Lang.Say("ssh.keep.why"));

    private Task Opens(Here here, KeyFile key)
    {
        var word = new SecretField(Lang.Say("ssh.field.passphrase.this"));
        var keep = KeepTick();
        RadioButton Way(KeyOpens opens, string words, string why) { var one = Choice.Pick("opens", words, why); one.IsChecked = key.Opens == opens; return one; }
        RadioButton start = Way(KeyOpens.Start, Lang.Say("ssh.way.start"), Lang.Say("ssh.way.start.why")),
            first = Way(KeyOpens.Window, Lang.Say("ssh.way.window"), Lang.Say("ssh.way.window.why", here.Name)),
            use = Way(KeyOpens.Use, Lang.Say("ssh.way.use"), Lang.Say("ssh.way.use.why", here.Name)),
            each = Way(KeyOpens.Each, Lang.Say("ssh.way.each"), Lang.Say("ssh.way.each.why"));
        bool isReady = key is { Opens: KeyOpens.Start, HasTrouble: false };
        // Without a passphrase nothing has to be kept, and the key is only loaded at the start.
        UIElement begins = key.IsLocked && !isReady ? Choice.With(start, new Stack(word, keep)) : start;
        var form = new Form(Choice.Group(Lang.Say("ssh.opens.ask", here.Name), key.IsLocked ? [begins, first, use, each] : [begins, each]));
        form.Check(word, () => Is(start) && key.IsLocked && !isReady && word.IsEmpty ? Lang.Say("ssh.passphrase.missing") : null);
        var panel = Panel(Lang.Say("ssh.opens.title", key.Name), About(here, key), null, form,
            key.Opens == KeyOpens.Elsewhere ? new PanelLine("information", Lang.Say("ssh.opens.elsewhere"), Lang.Say("ssh.opens.elsewhere.why")) : null,
            key.IsLocked ? Words.Small(Lang.Say("ssh.opens.why", here.Name)) : Words.Small(Lang.Say("ssh.opens.free.why")));
        var save = form.Submit(Lang.Say("ssh.save"), async () =>
        {
            var opens = Is(start) ? KeyOpens.Start : Is(first) ? KeyOpens.Window : Is(use) ? KeyOpens.Use : KeyOpens.Each;
            if (opens == key.Opens && !key.HasTrouble) { Close(); return; }
            if (!await With(opens == KeyOpens.Start && key.IsLocked ? word : null, text => here.Way.SetOpens(key.Name, opens, text))) return;
            await Renew(here);
            Ends(opens == KeyOpens.Start ? Lang.Say("ssh.opens.done.start", key.Name) : Lang.Say("ssh.opens.done", key.Name));
        });
        void Say() => save.Off = key.Opens == KeyOpens.Elsewhere ? Lang.Say("ssh.opens.elsewhere.off") : Is(start) && key.IsLocked && !isReady && !Is(keep) ? Lang.Say("ssh.keep.first") : null;
        Hear(Say, start, first, use, each, keep);
        Say();
        panel.SetButtons(save.Button(Look.Main));
        return Show(panel);
    }

    private Task Passphrase(Here here, KeyFile key)
    {
        SecretField now = new(Lang.Say("ssh.field.now")), next = new(Lang.Say("ssh.field.new"), SecretMode.New), again = new(Lang.Say("ssh.field.again"), SecretMode.Repeat);
        again.Of = next;
        var form = new Form(key.IsLocked ? now : null, next, again);
        var panel = Panel(key.IsLocked ? Lang.Say("ssh.passphrase") : Lang.Say("ssh.passphrase.add", key.Name), Lang.Say("ssh.of", key.Name, here.Name), null, form,
            key.IsKept ? new PanelLine("autoLoad", Lang.Say("ssh.passphrase.kept"), Lang.Say("ssh.passphrase.kept.why"), new Command(Lang.Say("ssh.passphrase.forget"), async () =>
            {
                await here.Way.SetOpens(key.Name, KeyOpens.Use);
                await Renew(here);
                Ends(Lang.Say("ssh.passphrase.forgotten", here.Name));
            }).Button(Look.Link)) : null,
            new PanelLine("information", Lang.Say("ssh.passphrase.copies"), Lang.Say("ssh.passphrase.copies.why")));
        panel.SetButtons(form.Submit(Lang.Say("ssh.passphrase.go"), async () =>
        {
            using var fresh = next.Read();
            if (!await With(key.IsLocked ? now : null, word => here.Way.ChangePassphrase(key.Name, word, fresh.ToText()))) return;
            await Renew(here);
            Ends(Lang.Say("ssh.passphrase.done", key.Name));
        }).Button(Look.Main));
        return Show(panel);
    }

    private Task Rename(Here here, KeyFile key)
    {
        var file = new TextBox { Text = key.Name };
        var name = new Field(Lang.Say("ssh.field.file"), file);
        void Tell() => name.Help = Lang.Say("ssh.rename.help", key.Name, file.Text.Trim());
        file.TextChanged += (_, _) => Tell();
        Tell();
        var form = new Form(name);
        form.Check(name, () => NameFault(here, file.Text, key.Name));
        string[] servers = [.. here.Ssh.Servers.Where(one => one.Key == key.Name).Select(one => one.Name)];
        List<UIElement> follows = [];
        if (servers.Length > 0) follows.Add(new PanelLine("server", string.Join(", ", servers), Lang.Say("ssh.rename.servers")));
        if (here.Signs(key.Name)) follows.Add(new PanelLine("signature", Lang.Say("ssh.rename.signature"), Lang.Say("ssh.rename.signature.why", here.Login)));
        foreach (var one in here.Ssh.Accounts.Where(one => one.Key == key.Name)) follows.Add(new PanelLine("folder", Short(here, one.Folder), Lang.Say("ssh.rename.folder")));
        if (key.Opens != KeyOpens.Each) follows.Add(new PanelLine("autoLoad", OpensLong(key), key.IsKept ? Lang.Say("ssh.rename.kept") : Lang.Say("ssh.rename.opens")));
        var panel = Panel(Lang.Say("ssh.rename", key.Name), here.Where, null, form, follows.Count > 0 ? Words.Section(Lang.Say("ssh.rename.with")) : null, new Stack([.. follows]),
            Words.Small(Lang.Say("ssh.rename.why")));
        panel.SetButtons(form.Submit(Lang.Say("ssh.rename.go"), async () =>
        {
            string next = file.Text.Trim();
            if (next != key.Name) { await here.Way.RenameKey(key.Name, next); await Renew(here, git: true); }
            Ends(Lang.Say("ssh.rename.done", next));
        }).Button(Look.Main));
        return Show(panel);
    }

    private async Task Remove(Here here, KeyFile key)
    {
        string[] servers = [.. here.Ssh.Servers.Where(one => one.Key == key.Name).Select(one => one.Name)];
        string[] goes = [.. Uses(here, key.Name).Select(use => use.Goes), .. key.IsKept ? [Lang.Say("ssh.goes.kept", here.Name)] : (string[])[]];
        var panel = new ConfirmPanel(Lang.Say("ssh.remove", key.Name), Lang.Say("ssh.remove.go"), Lang.Say("ssh.remove.why", here.Name));
        if (goes.Length > 0) panel.Goes(goes);
        panel.Stays([.. servers.Length > 0 ? [Lang.Say("ssh.stays.servers", string.Join(", ", servers))] : (string[])[], Lang.Say("ssh.stays.public")]);
        if (here.Row.Last is { } last)
        {
            // A key that is newer than the backup isn't in it.
            bool isIn = last.Made.ToUniversalTime() > key.Changed.ToUniversalTime();
            panel.Backup(isIn ? Lang.Say("ssh.remove.backup", here.Name, Lang.When(last.Made)) : Lang.Say("ssh.remove.newer", here.Name), isIn ? State.Active : State.Caution);
        }
        else panel.Backup(Lang.Say("ssh.remove.nobackup", here.Name), State.Caution);
        if (!await window.Ask(panel)) return;
        await here.Way.RemoveKey(key.Name);
        await Renew(here, git: true);
        Ends(Lang.Say("ssh.remove.done", key.Name, here.Name));
    }

    private Task Repair(Here here, KeyFile key)
    {
        bool half = key.Half != PublicHalf.There, asks = half && key.IsLocked;
        var word = new SecretField(Lang.Say("ssh.field.passphrase.this"));
        var form = new Form(
            half ? new PanelLine("keyPair", Wrong(key), Lang.Say("ssh.repair.half")) { State = State.Error } : null,
            key.IsOpenToOthers ? new PanelLine("lock", Lang.Say("ssh.half.open"), Lang.Say("ssh.repair.open", here.Login)) { State = State.Caution } : null,
            asks ? word : null, Words.Small(Lang.Say("ssh.repair.why")),
            key is { Type: "RSA", Bits: > 0 and < 3072 } ? new PanelLine("information", Lang.Say("ssh.repair.old", Kind(key.Type, key.Bits)), Lang.Say("ssh.repair.old.why")) : null);
        var panel = Panel(Lang.Say("ssh.repair", key.Name), About(here, key), null, form);
        panel.SetButtons(new Command(Lang.Say("ssh.key.remove"), () => Remove(here, key), "delete").Button(Look.Quiet), form.Submit(half && key.IsOpenToOthers ? Lang.Say("ssh.repair.both") : Lang.Say("ssh.repair.go"), async () =>
        {
            if (!await With(asks ? word : null, text => here.Way.RepairKey(key.Name, text))) return;
            await Renew(here);
            Ends(Lang.Say("ssh.repair.done", key.Name));
        }, "repair").Button(Look.Main));
        return Show(panel);
    }
}
