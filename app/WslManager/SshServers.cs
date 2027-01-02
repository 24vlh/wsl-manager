using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>What a person types for a server: "deploy@example.com", with a port behind it, or the whole line that they use in a terminal.</summary>
/// <param name="Port">0 when none is named.</param>
internal sealed record ServerLine(string Login, string Address, int Port, string Key, string Through)
{
    /// <summary>Null when it names no server.</summary>
    public static ServerLine? Read(string text)
    {
        string login = "", key = "", through = "", address = "";
        int port = 0;
        var words = new Queue<string>(text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (words.Count > 1 && words.Peek() is "ssh" or "ssh.exe") words.Dequeue();
        while (words.TryDequeue(out var word))
        {
            if (word.Length > 1 && word[0] == '-')
            {
                // ssh takes "-p 22" and "-p22".
                string Value() => word.Length > 2 ? word[2..] : words.TryDequeue(out var next) ? next : "";
                switch (word[1])
                {
                    case 'p': if (!int.TryParse(Value(), NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535) return null; break;
                    case 'l': login = Value(); break;
                    case 'i': key = Value().Split('/', '\\')[^1]; break;
                    case 'J': through = Value(); break;
                    case 'o': case 'F': case 'c': case 'm': case 'L': case 'R': case 'D': case 'b': case 'e': case 'W': Value(); break;
                }
                continue;
            }
            // Behind the server stands a command for it, which doesn't belong to its name.
            address = word;
            break;
        }
        if (address.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)) address = address[6..].TrimEnd('/');
        int at = address.LastIndexOf('@');
        if (at == 0) return null;
        if (at > 0) (login, address) = (address[..at], address[(at + 1)..]);
        // An IPv6 address has more than one colon. With a port it stands in brackets.
        if (address.StartsWith('[') && address.IndexOf(']') is > 0 and var end)
        {
            string rest = address[(end + 1)..];
            address = address[1..end];
            if (rest.Length > 0 && (rest[0] != ':' || !int.TryParse(rest[1..], NumberStyles.None, CultureInfo.InvariantCulture, out port))) return null;
        }
        else if (address.Count(sign => sign == ':') == 1)
        {
            if (!int.TryParse(address[(address.IndexOf(':') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port)) return null;
            address = address[..address.IndexOf(':')];
        }
        if (port is < 0 or > 65535 || address.Length == 0 || address[0] == '-' || !address.All(sign => char.IsAsciiLetterOrDigit(sign) || sign is '.' or ':' or '_' or '-')) return null;
        return new(login, address, port, key, through);
    }
}

/// <summary>Servers and tunnels: what the lists say, and every page about them.</summary>
internal sealed partial class SshPage
{
    private static string Address(SshServer one) => (one.Login.Length > 0 ? one.Login + "@" : "") + (one.Port is 22 or 0 ? one.Address : one.Address.Contains(':') ? $"[{one.Address}]:{one.Port}" : $"{one.Address}:{one.Port}");

    private static (State State, string Words, string Detail) StateOf(SshServer one)
    {
        string when = one.Tested is { } tested ? Lang.Say("ssh.tested", When(tested)) : "", through = one.Through.Length > 0 ? Lang.Say("ssh.server.through", one.Through) : "";
        return one.Said switch { "" => (State.Normal, Lang.Say("ssh.server.untested"), through), "in" => (State.Active, Lang.Say("ssh.server.in"), when), _ => (State.Caution, Said(one.Said), when) };
    }

    /// <summary>Why a server didn't let anybody in, in a few words.</summary>
    private static string Said(string reason) => reason switch
    {
        "unknown" => Lang.Say("ssh.said.unknown"), "changed" => Lang.Say("ssh.said.changed"), "refused" => Lang.Say("ssh.said.refused"),
        "no-name" => Lang.Say("ssh.said.no-name"), "closed" => Lang.Say("ssh.said.closed"), "silent" => Lang.Say("ssh.said.silent"),
        "key-broken" => Lang.Say("ssh.said.key-broken"), "port-busy" => Lang.Say("ssh.said.port-busy"), _ => Lang.Say("ssh.said.other")
    };

    private IEnumerable<Command?> Menu(SshServer one)
    {
        var now = here!;
        return
        [
            new Command(Lang.Say("ssh.server.show"), () => Show(now, one), "information"), one.IsOwn ? new Command(Lang.Say("ssh.edit"), () => Edit(now, one), "edit") : null,
            new Command(Lang.Say("ssh.server.copy"), () => Edit(now, one, isCopy: true), "clone"), null, one.IsOwn ? new Command(Lang.Say("ssh.server.remove"), () => Remove(now, one), "delete") : null
        ];
    }

    private Task Show(Here here, SshServer one)
    {
        var key = here.Key(one.Key);
        List<UIElement> behind = [.. here.Servers.Where(other => other.Through == one.Name).Select(other => Leads("server", other.Name, Lang.Say("ssh.server.behind"), () => Show(here, other))),
            .. here.Ssh.Tunnels.Where(tunnel => tunnel.Server == one.Name).Select(tunnel => Leads("connection", tunnel.Name, tunnel.Now == TunnelNow.Stopped ? Lang.Say("ssh.tunnel.is.stopped") : Lang.Say("ssh.tunnel.is.running"), () => Show(here, tunnel)))];
        var (state, words, detail) = StateOf(one);
        var panel = Panel(one.Name, one.IsOwn ? Lang.Say("ssh.server.about", here.Name, here.Login) : one.IsManagers ? Lang.Say("ssh.server.vault", here.Name) : Lang.Say("ssh.server.yours", here.Name, here.Login), null,
            new Fact(Lang.Say("ssh.server.terminal"), "ssh " + one.Name) { CanCopy = true },
            new FactGrid(new Fact(Lang.Say("ssh.field.address"), one.Address), new Fact(Lang.Say("ssh.field.port"), (one.Port == 0 ? 22 : one.Port).ToString(CultureInfo.InvariantCulture)), one.Login.Length > 0 ? new Fact(Lang.Say("ssh.field.login"), one.Login) : null),
            key is not null ? Leads("key", key.Name, $"{StateOf(new KeyRow(key, null)).Words}. {OpensLong(key)}", () => Show(here, key)) : one.Key.Length > 0 ? new PanelLine("warning", one.Key, Lang.Say("ssh.server.nokey", here.Name)) { State = State.Caution } : new PanelLine("lock", Lang.Say("ssh.key.none"), Lang.Say("ssh.server.usual")),
            one.Through.Length > 0 && here.Server(one.Through) is { } gate ? Leads("server", Lang.Say("ssh.server.through", one.Through), Address(gate), () => Show(here, gate)) : null,
            one.IsManagers ? Leads("vault", Lang.Say("ssh.server.vault.go"), Lang.Say("ssh.server.vault.why"), OpenManager) : null,
            one.Trusted is { } since ? new PanelLine("trustedHost", Lang.Say("ssh.server.known"), Lang.Say("ssh.server.known.since", When(since))) : null,
            new Disclosure(Lang.Say("ssh.server.print"), Lang.Say("ssh.server.print.hide"), new Identified(here, one)),
            detail.Length > 0 && one.Said.Length > 0 ? Words.Small(detail + ".") : null,
            behind.Count > 0 ? Words.Section(Lang.Say("ssh.server.goes")) : null, new Stack([.. behind]));
        panel.Status = new RowState { State = state, Label = words };
        Buttons(panel, one.IsOwn ? new Command(Lang.Say("ssh.edit"), () => Edit(here, one), "edit").Button(Look.Quiet) : null, new Command(Lang.Say("ssh.server.test"), () => Test(here, one), "testAccess").Button(), new Command(Lang.Say("ssh.open"), () => here.Way.OpenServer(one.Name), "terminal").Button(Look.Main));
        return Show(panel);
    }

    /// <summary>The fingerprint of a server. It is asked for when somebody opens this part, because the question goes through the network.</summary>
    private sealed class Identified : ContentControl
    {
        private bool isAsked;

        public Identified(Here here, SshServer one)
        {
            Focusable = false;
            IsVisibleChanged += async (_, _) =>
            {
                if (!IsVisible || isAsked) return;
                isAsked = true;
                Content = new PanelLine("trustedHost", Lang.Say("ssh.identity.asks", one.Name), Lang.Say("ssh.identity.sent"));
                try
                {
                    var shows = await here.Way.Identity(one.Name, CancellationToken.None);
                    Content = shows.Shows.Length > 0 ? new Fingerprint(Lang.Say("ssh.server.fingerprint"), shows.Shows) { IsShort = true } : new PanelLine("warning", Said(shows.Answer.Reason), shows.Answer.Words) { State = State.Caution };
                }
                catch (Problem problem) { (isAsked, Content) = (false, new PanelLine("warning", Problems.Say(problem, here.Name)) { State = State.Caution }); }
            };
        }
    }

    /// <summary>A new server, a copy of one, or one that changes.</summary>
    private Task Edit(Here here, SshServer? old, bool isCopy = false)
    {
        string before = old is null || isCopy ? "" : old.Name;
        TextBox address = new() { Text = old is null ? "" : (old.Login.Length > 0 ? old.Login + "@" : "") + old.Address }, name = new() { Text = old is null ? "" : isCopy ? Free(old.Name) : old.Name }, port = new() { Text = (old is null or { Port: 0 } ? 22 : old.Port).ToString(CultureInfo.InvariantCulture) };
        string Free(string wish) { for (int number = 2; ; number++) if (here.Server($"{wish}-{number}") is null) return $"{wish}-{number}"; }
        var key = KeyPicker(here, old?.Key ?? Likely(here), canBeNone: true);
        var through = new Picker<string>("") { Options = [new Option<string>("", Lang.Say("ssh.directly")) { Glyph = "wired" }, .. here.Servers.Where(one => one.Name != before).Select(one => new Option<string>(one.Name, one.Name) { Glyph = "server", Detail = Address(one) })] };
        through.Choose(old?.Through ?? "");
        Field where = new(Lang.Say("ssh.field.address"), address, Lang.Say("ssh.field.address.why")),
            called = new(Lang.Say("ssh.field.short"), name, Lang.Say("ssh.field.short.why")), gate = new(Lang.Say("ssh.field.port"), port);
        string proposed = name.Text;
        // A whole line fills the other fields. Whatever the person typed there themself stays.
        address.TextChanged += (_, _) =>
        {
            if (ServerLine.Read(address.Text) is not { } line) return;
            if (line.Port > 0) port.Text = line.Port.ToString(CultureInfo.InvariantCulture);
            if (line.Key.Length > 0 && here.Key(line.Key) is not null) key.Choose(line.Key);
            if (line.Through.Length > 0 && here.Server(line.Through) is not null) through.Choose(line.Through);
            if (name.Text == proposed && before.Length == 0) name.Text = proposed = line.Address.All(sign => char.IsAsciiDigit(sign) || sign is '.' or ':') ? "" : line.Address.Split('.')[0];
        };
        var form = new Form(where, new FieldPair(called, gate), new Field(Lang.Say("ssh.key"), key), new Field(Lang.Say("ssh.field.through"), through, Lang.Say("ssh.field.through.why")));
        form.Check(where, () => address.Text.Trim().Length == 0 ? Lang.Say("ssh.address.missing") : ServerLine.Read(address.Text) is null ? Lang.Say("ssh.address.wrong") : null);
        form.Check(called, () => name.Text.Trim() is var text && text.Length == 0 ? Lang.Say("ssh.short.missing") : text[0] == '-' || !text.All(sign => char.IsAsciiLetterOrDigit(sign) || sign is '-' or '_' or '.') ? Lang.Say("ssh.short.wrong")
            : Engine.GitSites.ContainsKey(text) ? Lang.Say("ssh.short.site") : text != before && here.Server(text) is not null ? Lang.Say("ssh.short.taken", here.Name) : null);
        form.Check(gate, () => PortFault(port.Text));
        async Task<(Here Now, SshServer One)> Save()
        {
            var line = ServerLine.Read(address.Text)!;
            SshServer one = new(name.Text.Trim(), line.Address, line.Login, Port(port.Text), key.Chosen?.Value ?? "", through.Chosen?.Value ?? "");
            await here.Way.SaveServer(one, before);
            before = one.Name;
            here = await Renew(here);
            return (here, here.Server(one.Name) ?? one);
        }
        var panel = Panel(old is null ? Lang.Say("ssh.server.new") : isCopy ? Lang.Say("ssh.server.copy.title", old.Name) : Lang.Say("ssh.server.edit", old.Name), here.Where, null, form);
        panel.SetButtons(form.Submit(Lang.Say("ssh.server.save"), async () => { var (_, one) = await Save(); Ends(Lang.Say("ssh.server.saved", one.Name), Outcome.Information); }).Button(),
            form.Submit(Lang.Say("ssh.server.save.test"), async () => { var (now, one) = await Save(); await Test(now, one); }, "testAccess").Button(Look.Main));
        return Show(panel);
    }

    private static int Port(string text) => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is > 0 and < 65536 ? port : 0;
    private static string? PortFault(string text) => Port(text) > 0 ? null : Lang.Say("ssh.port.wrong");

    private async Task Remove(Here here, SshServer one)
    {
        string[] through = [.. here.Servers.Where(other => other.Through == one.Name).Select(other => other.Name), .. here.Ssh.Tunnels.Where(tunnel => tunnel.Server == one.Name).Select(tunnel => tunnel.Name)];
        if (through.Length > 0) { Problems.Tell(Lang.Say("ssh.server.used", string.Join(", ", through), one.Name)); return; }
        var panel = new ConfirmPanel(Lang.Say("ssh.server.remove.ask", one.Name), Lang.Say("ssh.server.remove"), Lang.Say("ssh.server.remove.why", one.Name));
        if (one.Key.Length > 0) panel.Stays(Lang.Say("ssh.server.remove.key", one.Key));
        if (!await window.Ask(panel)) return;
        await here.Way.RemoveServer(one.Name);
        await Renew(here);
        Ends(Lang.Say("ssh.server.removed", one.Name));
    }

    private async Task Test(Here here, SshServer one)
    {
        var answer = await here.Way.Test(one.Name);
        here = await Renew(here);
        await Tell(here, here.Server(one.Name) ?? one, answer);
    }

    /// <summary>What follows from the answer of a server. Three of them have a page of their own, because the person has to decide something there.</summary>
    private async Task Tell(Here here, SshServer one, SshAnswer answer)
    {
        if (answer.IsGood)
        {
            if (window.Panel is { HelpSubject: "ssh" }) await Show(here, one);
            Command.Tell(Outcome.Verified, Lang.Say("ssh.test.in", one.Name), new Command(Lang.Say("ssh.open"), () => here.Way.OpenServer(one.Name), "terminal"));
            return;
        }
        switch (answer.Reason)
        {
            case "unknown": await First(here, one, null); break;
            case "changed": await Changed(here, one); break;
            case "refused": await Refused(here, one, answer); break;
            default: TellFault(one.Name, answer); break;
        }
    }

    private void TellFault(string name, SshAnswer answer) =>
        (window.Panel?.Notices ?? window.Notices)?.Tell(Outcome.Failure, Lang.Say("ssh.test.fault", name, Said(answer.Reason)) + " " + (answer.Reason switch
        {
            "no-name" => Lang.Say("ssh.fault.no-name"),
            "closed" => Lang.Say("ssh.fault.closed"),
            "silent" => Lang.Say("ssh.fault.silent"),
            "key-broken" => Lang.Say("ssh.fault.key-broken"),
            "port-busy" => Lang.Say("ssh.fault.port-busy"),
            _ => Lang.Say("ssh.fault.other")
        }), details: answer.Words);

    /// <summary>The person compares who the server is. Only then the key goes there.</summary>
    private async Task First(Here here, SshServer one, ServerIdentity? known, Func<Here, Task>? then = null)
    {
        known ??= await here.Way.Identity(one.Name, closing);
        if (known.Shows.Length == 0) { TellFault(one.Name, known.Answer); return; }
        var print = new Fingerprint(Lang.Say("ssh.first.says", known.Kind), known.Shows) { MustCompare = true, ExpectedKind = Lang.Say("ssh.first.expected") };
        var trust = new Command(Lang.Say("ssh.first.go"), async () =>
        {
            var answer = await here.Way.Trust(one.Name, known.Shows);
            if (!answer.IsGood) { TellFault(one.Name, answer); return; }
            if (then is not null) { await then(here); return; }
            await Test(here, one);
        }, "trustedHost");
        void Say() => trust.Off = print.Match == FingerprintMatch.Same ? null : print.Match == FingerprintMatch.Different ? Lang.Say("ssh.first.different") : Lang.Say("ssh.first.compare");
        print.MatchChanged += Say;
        Say();
        var panel = Panel(Lang.Say("ssh.first", one.Name), Address(one), null,
            Words.Body(known.Known.Length > 0 ? Lang.Say("ssh.first.again")
                : Lang.Say("ssh.first.why", here.Name)),
            print, new PanelLine("information", Lang.Say("ssh.first.nothing"), Lang.Say("ssh.first.nothing.why")));
        panel.SetButtons(new Command(Lang.Say("ssh.first.later"), Close).Button(), trust.Button(Look.Main));
        window.Open(panel);
    }

    private async Task Changed(Here here, SshServer one)
    {
        var known = await here.Way.Identity(one.Name, closing);
        var answer = new ResultHeader();
        answer.Show(Answer.No, Lang.Say("ssh.changed.is", one.Name), Lang.Say("ssh.changed.why"));
        string since = one.Trusted is { } trusted ? Lang.Say("ssh.changed.since", When(trusted)) : Lang.Say("ssh.changed.before");
        var panel = Panel(Lang.Say("ssh.changed"), Address(one), null, answer,
            known.Known.Length > 0 ? new Fact(since, known.Known) : null, known.Shows.Length > 0 ? new Fact(Lang.Say("ssh.now"), known.Shows) { State = State.Error } : null,
            Words.Small(Lang.Say("ssh.changed.ask")),
            new Stack([.. here.Ssh.Tunnels.Where(tunnel => tunnel.Server == one.Name && tunnel.Now != TunnelNow.Runs).Select(tunnel => new PanelLine("connection", Lang.Say("ssh.changed.tunnel", tunnel.Name), Lang.Say("ssh.changed.tunnel.why", one.Name)))]));
        panel.SetButtons(new Command(Lang.Say("ssh.changed.compare"), () => First(here, one, known.Shows.Length > 0 ? known : null)).Button(), new Command(Lang.Say("ssh.changed.leave"), Close).Button(Look.Main));
        window.Open(panel);
    }

    private Task Refused(Here here, SshServer one, SshAnswer said)
    {
        var key = here.Key(one.Key);
        string login = one.Login.Length > 0 ? one.Login : here.Login;
        var answer = new ResultHeader();
        answer.Show(Answer.No, key is null ? Lang.Say("ssh.refused.nokey", one.Name) : Lang.Say("ssh.refused.is", one.Name, key.Name),
            key is null ? Lang.Say("ssh.refused.nokey.why") : key.IsLocked && !key.IsLoaded ? Lang.Say("ssh.refused.unloaded")
                : Lang.Say("ssh.refused.why", login));
        bool isShut = key is { IsLocked: true, IsLoaded: false };
        var panel = Panel(one.Name, Address(one), null, answer,
            key is null || isShut ? null : new Instructions().Add(Lang.Say("ssh.key.copy"), "", key.Public, Lang.Say("ssh.public"))
                .Add(Lang.Say("ssh.refused.put"), Lang.Say("ssh.refused.put.why", login))
                .Add(Lang.Say("ssh.test.again")),
            key is null || isShut || !one.IsOwn ? null : new PanelLine("textField", Lang.Say("ssh.refused.password"), Lang.Say("ssh.refused.password.why"), new Command(Lang.Say("ssh.refused.password.go"), async () =>
            {
                var then = await here.Way.PutKey(one);
                here = await Renew(here);
                await Tell(here, here.Server(one.Name) ?? one, then);
            }).Button(Look.Link)),
            said.Words.Length > 0 ? new Disclosure(Lang.Say("ssh.said"), Lang.Say("ssh.said.hide"), Words.Small(said.Words)) : null);
        panel.Status = new RowState { State = State.Caution, Label = Said("refused") };
        Buttons(panel, one.IsOwn ? new Command(Lang.Say("ssh.edit"), () => Edit(here, one), "edit").Button() : null,
            isShut ? new Command(Lang.Say("ssh.key.load"), () => Load(here, key!), "addToAgent").Button(Look.Main) : new Command(Lang.Say("ssh.test.again"), () => Test(here, one), "testAccess").Button(Look.Main));
        return Show(panel);
    }

    // ---- Tunnels

    private static string Way(SshTunnel one) => one.Kind switch { TunnelKind.Local => $"localhost:{one.Port} → {one.Goal}", TunnelKind.Remote => $"{one.Server}:{one.Port} → {one.Goal}", _ => $"SOCKS localhost:{one.Port}" };
    private static (State State, string Words) Running(SshTunnel one) => one.Now switch { TunnelNow.Runs => (State.Active, Lang.Say("ssh.tunnel.runs")), TunnelNow.Tries => (State.Caution, Lang.Say("ssh.tunnel.tries")), _ => (State.Inactive, Lang.Say("ssh.tunnel.stopped")) };
    private static string Starting(SshTunnel one) => one.Starts ? Lang.Say("ssh.tunnel.starts") : Lang.Say("ssh.tunnel.byhand");

    private IEnumerable<Command?> Menu(SshTunnel one)
    {
        var now = here!;
        return [new Command(Lang.Say("ssh.tunnel.show"), () => Show(now, one), "information"), new Command(Lang.Say("ssh.edit"), () => Edit(now, one), "edit"), null, new Command(Lang.Say("ssh.tunnel.remove"), () => Remove(now, one), "delete")];
    }

    private async Task Start(Here here, SshTunnel one)
    {
        var answer = await here.Way.StartTunnel(one.Number);
        here = await Renew(here);
        if (answer.IsGood)
        {
            if (window.Panel is { HelpSubject: "ssh" } && here.Ssh.Tunnels.FirstOrDefault(now => now.Number == one.Number) is { } runs) await Show(here, runs);
            Command.Tell(Outcome.Verified, Lang.Say("ssh.tunnel.started", one.Name, Way(one)));
        }
        else if (answer.Reason is "unknown" or "changed" or "refused" && here.Server(one.Server) is { } server) await Tell(here, server, answer);
        else TellFault(one.Name, answer);
    }

    private async Task Stop(Here here, SshTunnel one)
    {
        await here.Way.StopTunnel(one.Number);
        here = await Renew(here);
        if (window.Panel is { HelpSubject: "ssh" } panel && panel.Title == one.Name && here.Ssh.Tunnels.FirstOrDefault(now => now.Number == one.Number) is { } stopped) await Show(here, stopped);
    }

    private async Task Remove(Here here, SshTunnel one)
    {
        if (!await window.Ask(new ConfirmPanel(Lang.Say("ssh.tunnel.remove.ask", one.Name), Lang.Say("ssh.tunnel.remove"), Lang.Say("ssh.tunnel.remove.why", one.Kind == TunnelKind.Remote ? $"{one.Server}:{one.Port}" : $"localhost:{one.Port}")).Stays(Lang.Say("ssh.tunnel.remove.stays", one.Server)))) return;
        await here.Way.RemoveTunnel(one.Number);
        await Renew(here);
        Ends(Lang.Say("ssh.tunnel.removed", one.Name));
    }

    /// <summary>ADDRESS:PORT, where a port alone means this Linux. Empty when it is neither.</summary>
    internal static string Goal(string text)
    {
        text = text.Trim();
        if (Port(text) > 0) return "localhost:" + Port(text).ToString(CultureInfo.InvariantCulture);
        int end = text.LastIndexOf(':');
        return end > 0 && Port(text[(end + 1)..]) > 0 && text[0] != '-' && text[..end].All(sign => char.IsAsciiLetterOrDigit(sign) || sign is '.' or '-' or '_' or ':' or '[' or ']') ? text : "";
    }

    private Task Edit(Here here, SshTunnel? old)
    {
        SshServer[] servers = [.. here.Servers];
        if (servers.Length == 0)
        {
            Command.Tell(Outcome.Information, Lang.Say("ssh.tunnel.noserver"));
            return Edit(here, (SshServer?)null);
        }
        RadioButton Kind(TunnelKind kind, string words, string why) { var one = Choice.Pick("tunnel", words, why); one.IsChecked = (old?.Kind ?? TunnelKind.Local) == kind; return one; }
        RadioButton local = Kind(TunnelKind.Local, Lang.Say("ssh.tunnel.local"), Lang.Say("ssh.tunnel.local.why")),
            remote = Kind(TunnelKind.Remote, Lang.Say("ssh.tunnel.remote"), Lang.Say("ssh.tunnel.remote.why")),
            socks = Kind(TunnelKind.Socks, Lang.Say("ssh.tunnel.socks"), Lang.Say("ssh.tunnel.socks.why"));
        var through = new Picker<string>("") { Options = [.. servers.Select(one => new Option<string>(one.Name, one.Name) { Glyph = "server", Detail = Address(one) })] };
        through.Choose(old?.Server ?? servers[0].Name);
        string Of(TunnelKind kind, string value) => old?.Kind == kind ? value : "";
        string port = old?.Port.ToString(CultureInfo.InvariantCulture) ?? "";
        TextBox to = new() { Text = Of(TunnelKind.Local, old?.Goal ?? "") }, here1 = new() { Text = Of(TunnelKind.Local, port) }, mine = new() { Text = Of(TunnelKind.Remote, old?.Goal ?? "") }, there = new() { Text = Of(TunnelKind.Remote, port) }, proxy = new() { Text = old?.Kind == TunnelKind.Socks ? port : "1080" }, name = new() { Text = old?.Name ?? "" };
        Field goal = new(Lang.Say("ssh.field.to"), to, Lang.Say("ssh.field.to.why")), gate = new(Lang.Say("ssh.field.porthere"), here1),
            own = new(Lang.Say("ssh.field.mine", here.Name.Replace("_", "__")), mine, Lang.Say("ssh.field.mine.why")), far = new(Lang.Say("ssh.field.portthere"), there), browse = new(Lang.Say("ssh.field.porthere"), proxy), called = new(Lang.Say("ssh.field.name"), name);
        FrameworkElement first = new FieldPair(goal, gate), second = new FieldPair(own, far);
        var starts = Choice.Switch(Lang.Say("ssh.tunnel.auto", here.Name), here.Ssh.HasSystemd ? Lang.Say("ssh.tunnel.auto.why") : Lang.Say("ssh.tunnel.auto.window", here.Name));
        starts.IsChecked = old?.Starts ?? true;
        string proposed = name.Text;
        var form = new Form(Choice.Group(Lang.Say("ssh.tunnel.what"), local, remote, socks), new Field(Lang.Say("ssh.through"), through), first, second, browse, called, starts);
        void Say()
        {
            first.Visibility = Is(local) ? Visibility.Visible : Visibility.Collapsed;
            second.Visibility = Is(remote) ? Visibility.Visible : Visibility.Collapsed;
            browse.Visibility = Is(socks) ? Visibility.Visible : Visibility.Collapsed;
            if (name.Text == proposed && old is null) name.Text = proposed = Is(socks) ? Lang.Say("ssh.tunnel.name.socks", through.Chosen?.Value ?? "") : Goal(Is(local) ? to.Text : mine.Text) is { Length: > 0 } text ? text : "";
        }
        // The same number on both sides is what most people want.
        to.TextChanged += (_, _) => { if (here1.Text.Length == 0 || to.Tag as string == here1.Text) if (Goal(to.Text) is { Length: > 0 } text) { here1.Text = text[(text.LastIndexOf(':') + 1)..]; to.Tag = here1.Text; } Say(); };
        mine.TextChanged += (_, _) => Say();
        through.Changed += _ => Say();
        Hear(Say, local, remote, socks);
        Say();
        string wrongGoal = Lang.Say("ssh.goal.wrong");
        form.Check(goal, () => Is(local) && Goal(to.Text).Length == 0 ? wrongGoal : null);
        form.Check(gate, () => Is(local) ? PortFault(here1.Text) : null);
        form.Check(own, () => Is(remote) && Goal(mine.Text).Length == 0 ? wrongGoal : null);
        form.Check(far, () => Is(remote) ? PortFault(there.Text) : null);
        form.Check(browse, () => Is(socks) ? PortFault(proxy.Text) : null);
        form.Check(called, () => name.Text.Trim().Length == 0 ? Lang.Say("ssh.tunnel.name.missing") : null);
        var panel = Panel(old is null ? Lang.Say("ssh.tunnel.new") : Lang.Say("ssh.server.edit", old.Name), here.Where, null, form);
        panel.SetButtons(form.Submit(Lang.Say("ssh.tunnel.save"), async () =>
        {
            var kind = Is(local) ? TunnelKind.Local : Is(remote) ? TunnelKind.Remote : TunnelKind.Socks;
            SshTunnel one = new(old?.Number ?? 0, name.Text.Trim(), kind, through.Chosen!.Value, Port(kind == TunnelKind.Local ? here1.Text : kind == TunnelKind.Remote ? there.Text : proxy.Text), kind == TunnelKind.Socks ? "" : Goal(kind == TunnelKind.Local ? to.Text : mine.Text), Is(starts));
            old = one = one with { Number = await here.Way.SaveTunnel(one) };
            await Start(here, one);
        }, "start").Button(Look.Main));
        return Show(panel);
    }

    private Task Show(Here here, SshTunnel one)
    {
        var (state, words) = Running(one);
        string open = one.Kind == TunnelKind.Remote ? $"{one.Server}:{one.Port}" : $"localhost:{one.Port}";
        PanelLine from = new(one.Kind == TunnelKind.Remote ? "server" : "terminal", open, one.Kind == TunnelKind.Remote ? Lang.Say("ssh.route.server") : Lang.Say("ssh.route.here", here.Name)),
            to = new(one.Kind == TunnelKind.Remote ? "terminal" : "server", one.Kind == TunnelKind.Socks ? Lang.Say("ssh.route.web") : one.Goal, one.Kind == TunnelKind.Remote ? Lang.Say("ssh.route.mine", here.Name) : Lang.Say("ssh.route.seen", one.Server));
        var route = new Route(from, to) { State = one.Now switch { TunnelNow.Runs => RouteState.Connected, TunnelNow.Tries => RouteState.Running, _ => RouteState.Stopped }, Text = Lang.Say("ssh.server.through", one.Server) };
        var starts = Choice.Switch(Lang.Say("ssh.tunnel.auto", here.Name), Lang.Say("ssh.tunnel.auto.why"), () => one.Starts, async isOn =>
        {
            one = one with { Starts = isOn };
            await here.Way.SaveTunnel(one);
            // Saving stops a tunnel that runs, and this switch doesn't mean that.
            if (one.Now != TunnelNow.Stopped) await here.Way.StartTunnel(one.Number);
            here = await Renew(here);
        });
        var server = here.Server(one.Server);
        var panel = Panel(one.Name, Lang.Say("ssh.tunnel.about", here.Name, here.Login), null, route,
            new Fact(one.Kind == TunnelKind.Socks ? Lang.Say("ssh.tunnel.proxy") : one.Kind == TunnelKind.Remote ? Lang.Say("ssh.tunnel.there") : Lang.Say("ssh.tunnel.here"), one.Kind == TunnelKind.Remote ? $"localhost:{one.Port}" : open) { CanCopy = true },
            starts, server is null ? null : Leads("server", server.Name, $"{StateOf(server).Words}{(server.Key.Length > 0 ? ". " + Lang.Say("ssh.tunnel.key", server.Key) : "")}", () => Show(here, server)),
            new PanelLine("information", Lang.Say("ssh.tunnel.keeps", here.Name), Lang.Say("ssh.tunnel.keeps.why", here.Name)));
        panel.Status = new RowState { State = state, Label = one is { Now: TunnelNow.Runs, Since: { } since } ? Lang.Say("ssh.tunnel.since", When(since)) : words };
        panel.SetButtons(new Command(Lang.Say("ssh.tunnel.remove.open"), () => Remove(here, one), "delete").Button(Look.Quiet), new Command(Lang.Say("ssh.edit"), () => Edit(here, one), "edit").Button(),
            (one.Now == TunnelNow.Stopped ? new Command(Lang.Say("ssh.tunnel.start"), () => Start(here, one), "start") : new Command(Lang.Say("ssh.tunnel.stop"), () => Stop(here, one), "stop")).Button(Look.Main));
        return Show(panel);
    }
}
