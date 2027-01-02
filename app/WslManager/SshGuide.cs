using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>Everything from no key to a signed push, on one path.</summary>
internal sealed partial class SshPage
{
    /// <summary>Each part of it is really tried, one after the other, and every line says how it ended. Nothing changes at GitHub.</summary>
    private sealed class Proof : ContentControl
    {
        private readonly SshPage page;
        private readonly string key;
        private readonly bool isStarted;
        private readonly ResultHeader result = new();
        private readonly Stack lines = new();
        private readonly GitProject? tried;
        private Here here;

        /// <param name="isStarted">Stop and start this Linux once, when nobody uses it.</param>
        public Proof(SshPage page, Here here, string key, bool isStarted)
        {
            (this.page, this.here, this.key, this.isStarted) = (page, here, key, isStarted);
            tried = here.Git?.Projects.FirstOrDefault(one => one.OverSsh.Length == 0 && one.Host == GitHubSite);
            (Focusable, Content) = (false, new Stack(result, lines));
        }

        public async Task Run()
        {
            result.Run(Lang.Say("ssh.proof.runs"));
            lines.Children.Clear();
            int wrong = 0, open = 0;
            void Say(bool? isGood, string words, string detail)
            {
                if (isGood == false) wrong++;
                if (isGood is null) open++;
                lines.Children.Add(new PanelLine(isGood == true ? "check" : isGood == false ? "warning" : "information", words, detail) { State = isGood == false ? State.Caution : State.Normal });
            }
            if (isStarted && here.Key(key) is { } before) await Start(before, Say);
            var now = here.Key(key);
            if (now is null) Say(false, Lang.Say("ssh.proof.nokey"), Lang.Say("ssh.proof.nokey.why"));
            else if (!isStarted || now.IsLoaded) Say(now.IsLoaded || !now.IsLocked, now.IsLoaded ? Lang.Say("ssh.proof.loaded") : now.IsLocked ? Lang.Say("ssh.proof.unloaded") : Lang.Say("ssh.proof.free"), key);
            if (here.Ssh.HasGit)
            {
                if (here.GitHub is not null || page.HubKey(here) is not null)
                {
                    var hub = here.GitHub is null ? null : await here.Way.Test(GitHubSite, isGit: true);
                    if (hub is null) Say(null, Lang.Say("ssh.proof.hub.open"), Lang.Say("ssh.proof.hub.open.why"));
                    else Say(hub.IsGood, hub.IsGood ? Lang.Say("ssh.proof.hub") : Lang.Say("ssh.proof.hub.no"), hub.IsGood ? hub.Account.Length > 0 ? Lang.Say("ssh.proof.as", hub.Account) : "" : hub.Reason == "refused" ? Lang.Say("ssh.proof.hub.key") : Said(hub.Reason));
                    if (hub is { IsGood: true } && tried is not null)
                    {
                        var push = await here.Way.TryPush(tried.Folder);
                        Say(push.IsGood, push.IsGood ? Lang.Say("ssh.proof.push") : Lang.Say("ssh.proof.push.no"), push.IsGood ? Lang.Say("ssh.proof.push.why", NameOf(tried)) : $"{NameOf(tried)}: {(push.Words.Length > 0 ? push.Words : SshPage.Said(push.Reason))}");
                    }
                    else if (hub is { IsGood: true }) Say(null, Lang.Say("ssh.proof.push.open"), Lang.Say("ssh.proof.push.none"));
                }
                if (here.Git is { Signs: true })
                {
                    var sign = await here.Way.TrySigning();
                    Say(sign.IsGood, sign.IsGood ? Lang.Say("ssh.proof.sign") : Lang.Say("ssh.proof.sign.no"), sign.IsGood ? Lang.Say("ssh.proof.sign.why") : sign.Words);
                }
                else Say(null, Lang.Say("ssh.proof.sign.off"), Lang.Say("ssh.proof.sign.off.why"));
            }
            string tail = Lang.Say("ssh.proof.why");
            if (wrong > 0) result.Show(Answer.Partly, Lang.Count("ssh.proof.no", wrong), tail, new Command(Lang.Say("ssh.test.again"), Run, "refresh"));
            else result.Show(Answer.Yes, open > 0 ? Lang.Say("ssh.proof.tried", here.Name) : Lang.Say("ssh.proof.yes", here.Name), tail);
        }

        /// <summary>A start is only tried where it stops nothing of the person. Otherwise the line says that it wasn't.</summary>
        private async Task Start(KeyFile before, Action<bool?, string, string> say)
        {
            if (before.Opens != KeyOpens.Start) { say(null, Lang.Say("ssh.proof.asks"), Lang.Say("ssh.proof.asks.why")); return; }
            var use = await page.manager.Uses(here.Row.Target, page.closing);
            if (!use.IsFree) { say(null, Lang.Say("ssh.proof.start.open"), Lang.Say("ssh.proof.start.used", here.Name)); return; }
            await page.manager.Stop(here.Row.Target, use);
            here = await page.Renew(here);
            bool isBack = false;
            // The key comes a moment after the start, as a service of Linux.
            for (int tries = 0; !isBack && tries < 8; tries++)
            {
                if (tries > 0) { await Task.Delay(TimeSpan.FromSeconds(1), page.closing); here = await page.Renew(here); }
                isBack = here.Key(key)?.IsLoaded == true;
            }
            say(isBack, isBack ? Lang.Say("ssh.proof.start") : Lang.Say("ssh.proof.start.no"), Lang.Say("ssh.proof.start.why", here.Name));
        }
    }

    /// <param name="brought">A key that was brought in on the way. The path goes on with it.</param>
    private Task Guide(Here here, string brought = "")
    {
        var key = here.Key(brought);
        bool hasAny = here.Ssh.Keys.Any(one => !one.IsBroken);
        string made = "";

        // 1. Which key
        var fresh = Choice.Card("which", "generateKey", Lang.Say("ssh.guide.new"), Lang.Say("ssh.guide.new.why"));
        var mine = Choice.Card("which", "importFile", Lang.Say("ssh.guide.mine"), hasAny ? Lang.Say("ssh.guide.mine.here", here.Name) : Lang.Say("ssh.guide.mine.why"));
        (key is null ? fresh : mine).IsChecked = true;
        SecretField word = new(Lang.Say("ssh.field.passphrase"), SecretMode.New), again = new(Lang.Say("ssh.field.again"), SecretMode.Repeat), old = new(Lang.Say("ssh.field.passphrase.this"));
        again.Of = word;
        var have = KeyPicker(here, brought.Length > 0 ? brought : Likely(here));
        var bring = new Command(Lang.Say("ssh.bring.go"), () => Bring(here, (now, name) => Guide(now, name)), "importFile");
        Form newForm = new(word, again), oldForm = new(hasAny ? new Field(Lang.Say("ssh.key"), have) : null, old, new Cluster(bring.Button(Look.Quiet)));
        KeyFile? Chosen() => have.Chosen is { } one ? here.Key(one.Value) : null;
        oldForm.Check(old, () => Is(mine) && Chosen() is { } one && Wants(one) && old.IsEmpty ? Lang.Say("ssh.passphrase.missing") : null);
        void SayKey()
        {
            newForm.Visibility = Is(fresh) ? Visibility.Visible : Visibility.Collapsed;
            oldForm.Visibility = Is(mine) ? Visibility.Visible : Visibility.Collapsed;
            old.Visibility = Chosen() is { } one && Wants(one) ? Visibility.Visible : Visibility.Collapsed;
        }
        Hear(SayKey, fresh, mine);
        have.Changed += _ => SayKey();
        SayKey();

        var guide = new Guide(new Command(Lang.Say("ssh.close"), Close)) { StepsAbove = true, HasSummary = false };
        guide.AddStep(Lang.Say("ssh.key"), new Stack(
            Words.Body(Lang.Say("ssh.guide.why", here.Name)),
            Choice.Cards(Lang.Say("ssh.guide.which"), fresh, mine), newForm, oldForm), () =>
            {
                if (Is(mine)) return Chosen() is not { } one ? Lang.Say("ssh.guide.bring") : Wants(one) && old.IsEmpty ? Lang.Say("ssh.passphrase.missing") : null;
                if (made.Length > 0) return null;
                if (word.Length < word.Least) return Lang.Say("ssh.guide.short", word.Least);
                using var first = word.Read();
                using var second = again.Read();
                return first.ToText() == second.ToText() ? null : Lang.Say("ssh.guide.differs");
            });

        // 2. How it opens. Leaving this step makes the key.
        var keep = KeepTick();
        keep.IsChecked = key?.Opens == KeyOpens.Start;
        var start = guide.AddStep(Lang.Say("ssh.guide.start"), new Stack(Words.Body(Lang.Say("ssh.guide.start.why", here.Name)), keep), async () =>
        {
            var opens = Is(keep) ? KeyOpens.Start : KeyOpens.Use;
            try
            {
                if (Is(fresh) && made.Length == 0)
                {
                    string name = FreeName(here, "id_ed25519");
                    using var secret = word.Read();
                    await here.Way.MakeKey("ed25519", 256, name, Title(here), opens, secret.ToText());
                    made = name;
                    here = await Renew(here);
                    if (here.Key(name) is { IsLoaded: false }) { await here.Way.LoadKey(name, secret.ToText()); here = await Renew(here); }
                    mine.IsEnabled = false;
                }
                else if ((Is(fresh) ? here.Key(made) : Chosen()) is { } one)
                {
                    using var secret = Is(fresh) ? word.Read() : old.Read();
                    if (one.Opens != opens && one.Opens != KeyOpens.Elsewhere && (one.IsLocked || opens == KeyOpens.Start)) await here.Way.SetOpens(one.Name, opens, secret.ToText());
                    if (!one.IsLoaded) await here.Way.LoadKey(one.Name, secret.ToText());
                    made = one.Name;
                    here = await Renew(here);
                }
                return null;
            }
            catch (Problem problem) when (Reason(problem) == "passphrase-wrong") { return Lang.Say("ssh.passphrase.wrong"); }
            catch (Problem problem) { return Problems.Say(problem, here.Name); }
        });
        start.NextWords = key is null ? Lang.Say("ssh.new.go") : "";
        Hear(() => start.NextWords = Is(fresh) && made.Length == 0 ? Lang.Say("ssh.new.go") : "", fresh, mine);

        // 3. GitHub
        var hubPlace = new ContentControl { Focusable = false };
        CheckBox access = Choice.Tick(Lang.Say("ssh.guide.access"), Lang.Say("ssh.guide.as", Title(here))), signing = Choice.Tick(Lang.Say("ssh.guide.signing"), Lang.Say("ssh.guide.signing.why")), lead = Choice.Tick("SSH");
        foreach (var tick in (CheckBox[])[access, signing, lead]) tick.IsChecked = true;
        GitProject[] web = [];
        var hub = guide.AddStep("GitHub", hubPlace, async () =>
        {
            if (!here.Ssh.HasGit) return null;
            try
            {
                var one = here.Key(made)!;
                bool isIn = here.Hub?.Account is { Length: > 0 };
                if (isIn && Is(access) && !GitHubKeys.Has(here.Hub!.Access, one.Public)) await here.Way.Register(made, Title(here), false);
                if (isIn && Is(signing) && !GitHubKeys.Has(here.Hub!.Signing, one.Public)) await here.Way.Register(made, Title(here), true);
                // Without the key at GitHub nothing would get in. The last step then says so.
                if (!isIn || Is(access))
                {
                    await here.Way.SaveServer(new(GitHubSite, GitHubSite, "git", 22, made, ""), here.GitHub is { IsOwn: true } ? GitHubSite : "");
                    if (await here.Way.TrustSite(GitHubSite) is { IsGood: false } fault) return $"GitHub: {Said(fault.Reason)}";
                    if (Is(lead)) foreach (var project in web) await here.Way.LeadProject(project.Folder, project.OverSsh);
                }
                here = await Renew(here, git: true);
                return null;
            }
            catch (Problem problem) { return Problems.Say(problem, here.Name); }
        });
        async Task ShowHub()
        {
            if (!here.Ssh.HasGit) { hubPlace.Content = new PanelLine("code", Lang.Say("ssh.git.none", here.Name), Lang.Say("ssh.guide.nogit")); return; }
            hubPlace.Content = new PanelLine("code", Lang.Say("ssh.git.looks"), Lang.Say("ssh.guide.asks", here.Name));
            here = await Renew(here, git: true);
            web = [.. here.Git!.Projects.Where(one => one.OverSsh.Length > 0 && one.Host == GitHubSite)];
            string account = here.Hub?.Account ?? "";
            lead.Content = null;
            var line = Choice.Tick(Lang.Count("ssh.guide.lead", web.Length), Lang.Say("ssh.guide.lead.why"));
            line.IsChecked = Is(lead);
            lead = line;
            (signing.Visibility, access.Visibility) = (Visibility.Visible, Visibility.Visible);
            UIElement why = Words.Body(Lang.Say("ssh.guide.hub"));
            UIElement other = new Command(Lang.Say("ssh.guide.site"), () => Site(here)).Button(Look.Link);
            var sign = new Command(account.Length > 0 ? Lang.Say("ssh.git.another") : Lang.Say("ssh.git.signin"), async () => { await here.Way.SignIn(); await ShowHub(); });
            Detach(access); Detach(signing);
            hubPlace.Content = account.Length > 0
                ? new Stack(why, new PanelLine("check", Lang.Say("ssh.git.signedin", account), Lang.Say("ssh.guide.cli", here.Name), sign.Button(Look.Link)), access, signing, web.Length > 0 ? lead : null, other)
                : new Stack(why, here.Hub?.Account is null ? null : new PanelLine("profile", Lang.Say("ssh.git.signedout"), Lang.Say("ssh.git.signedout.why"), sign.Button(Look.Link)),
                    new Instructions().Add(Lang.Say("ssh.key.copy"), "", here.Key(made)?.Public ?? "", Lang.Say("ssh.public"))
                        .Add(Lang.Say("ssh.site.paste", "GitHub"), Lang.Say("ssh.site.github"), Sites[GitHubSite].Keys, Lang.Say("ssh.field.address"))
                        .Add(Lang.Say("ssh.guide.next"), Lang.Say("ssh.guide.next.why")), web.Length > 0 ? lead : null, other);
        }
        hub.Opened += () => window.Dispatcher.InvokeAsync(async () =>
        {
            await ShowHub();
            // What can be pressed came later than the step, so the keyboard goes there now.
            if (hubPlace.IsVisible) _ = window.Dispatcher.InvokeAsync(() => hubPlace.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First)), System.Windows.Threading.DispatcherPriority.Input);
        });

        // 4. Signature
        TextBox name = new(), address = new();
        Field called = new(Lang.Say("ssh.field.name"), name), mail = new(Lang.Say("ssh.field.mail"), address);
        var signs = Choice.Switch(Lang.Say("ssh.sign"), Lang.Say("ssh.guide.sign"));
        signs.IsChecked = true;
        var who = new Form(called, mail, signs);
        CheckPerson(who, called, name, mail, address);
        var signature = guide.AddStep(Lang.Say("ssh.signature"), who, async () =>
        {
            if (!here.Ssh.HasGit) return null;
            if (name.Text.Trim().Length == 0) return Lang.Say("dev.git.name.missing");
            if (!IsMail(address.Text)) return Lang.Say("dev.git.address.wrong");
            try
            {
                await here.Way.NameAuthor(name.Text, address.Text);
                if (!here.Ssh.ManagerSigns) await here.Way.SignWith(made, Is(signs));
                here = await Renew(here, git: true);
                return null;
            }
            catch (Problem problem) { return Problems.Say(problem, here.Name); }
        });
        signature.Opened += () =>
        {
            if (name.Text.Length == 0) name.Text = here.Git?.Name ?? "";
            if (address.Text.Length == 0) address.Text = here.Git?.Address ?? "";
            Choice.Explain(signs, here.Ssh.ManagerSigns ? Lang.Say("ssh.sign.manager") : Lang.Say("ssh.account.with", made));
            signs.IsEnabled = !here.Ssh.ManagerSigns;
            who.IsEnabled = here.Ssh.HasGit;
        };

        // 5. Test
        var testPlace = new ContentControl { Focusable = false };
        var last = guide.AddStep(Lang.Say("ssh.guide.test"), testPlace);
        last.Opened += () => window.Dispatcher.InvokeAsync(async () =>
        {
            var proof = new Proof(this, here, made, isStarted: true);
            testPlace.Content = proof;
            await proof.Run();
        });

        var panel = new SidePanel { Title = Lang.Say("ssh.empty", here.Name), Detail = Lang.Say("ssh.guide.detail", here.Row.System, here.Login), IsWide = true, Body = guide, HelpSubject = "ssh" };
        guide.PutInto(panel);
        guide.Later = Close;
        return Show(panel);
    }

    /// <summary>A part can stand in one place only.</summary>
    private static void Detach(FrameworkElement part) { if (part.Parent is Panel parent) parent.Children.Remove(part); }
}
