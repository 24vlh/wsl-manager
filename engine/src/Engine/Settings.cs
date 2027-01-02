using System.Globalization;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>What .wslconfig says, which holds for every Linux. Null leaves it to WSL. Memory and the swap file in GB.</summary>
/// <param name="PcMemory">What this PC has, in GB.</param>
/// <param name="Before">Where the file of before is kept, or the folder for it.</param>
public sealed record WslConfig(string File, bool IsThere, int? Memory, int? Processors, int? Swap, string Network, int PcMemory, int PcProcessors, string Before);

/// <summary>What /etc/wsl.conf says, which holds for one Linux.</summary>
/// <param name="Services">systemd runs, so services start with Linux.</param>
/// <param name="Computer">Its name in the network. Null leaves the one that it has.</param>
/// <param name="Drives">The drives of Windows are there as /mnt/c.</param>
/// <param name="Programs">Linux can start programs of Windows, and with FindsPrograms by their name alone.</param>
public sealed record LinuxConfig(bool Services, string? Computer, bool Drives, bool Programs, bool FindsPrograms);

public sealed partial class Engine
{
    /// <summary>The settings for all Linux systems. It starts nothing.</summary>
    public WslConfig Settings()
    {
        var (bytes, text) = ReadSettings();
        string? Of(string key) => Idle.Get(text, "wsl2", key);
        return new(WslSettings, bytes is not null, Gigabytes(Of("memory")), int.TryParse(Of("processors"), NumberStyles.None, CultureInfo.InvariantCulture, out int some) && some > 0 ? some : null, Gigabytes(Of("swap")),
            Of("networkingMode")?.ToLowerInvariant() ?? "nat", (int)Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (double)(1L << 30)), Environment.ProcessorCount, Data);
    }

    /// <summary>Only what differs from the file is written, so a value that says more than a whole number of GB stays. It counts from the next start of WSL.</summary>
    public void SetSettings(WslConfig wanted)
    {
        if (wanted.Memory is < 1 || wanted.Processors is < 1 || wanted.Swap is < 0 || !Word().IsMatch(wanted.Network)) throw new ArgumentOutOfRangeException(nameof(wanted));
        var now = Settings();
        List<(string, string, string?)> changed = [];
        if (wanted.Memory != now.Memory) changed.Add(("wsl2", "memory", wanted.Memory is { } memory ? $"{memory}GB" : null));
        if (wanted.Processors != now.Processors) changed.Add(("wsl2", "processors", wanted.Processors?.ToString(CultureInfo.InvariantCulture)));
        if (wanted.Swap != now.Swap) changed.Add(("wsl2", "swap", wanted.Swap is { } swap ? swap == 0 ? "0" : $"{swap}GB" : null));
        if (wanted.Network != now.Network) changed.Add(("wsl2", "networkingMode", wanted.Network == "nat" ? null : wanted.Network));
        if (changed.Count > 0) WriteSettings(text => Idle.Set(text, [.. changed]) is var after && string.IsNullOrWhiteSpace(after.TrimStart('\uFEFF')) ? "" : after);
    }

    /// <summary>"8GB", "8192MB" or a number of bytes, as a whole number of GB. Null for everything else.</summary>
    internal static int? Gigabytes(string? text)
    {
        if (text is null || Size().Match(text) is not { Success: true } size || !decimal.TryParse(size.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out decimal number)) return null;
        decimal bytes = number * size.Groups[2].Value.ToUpperInvariant() switch { "K" or "KB" => 1L << 10, "M" or "MB" => 1L << 20, "G" or "GB" => 1L << 30, "T" or "TB" => 1L << 40, _ => 1 } / (1L << 30);
        return bytes == decimal.Truncate(bytes) && bytes <= 1 << 20 ? (int)bytes : null;
    }

    [GeneratedRegex(@"\A([0-9]{1,15})\s*([KMGT]?B?)\z", RegexOptions.IgnoreCase)] private static partial Regex Size();
    [GeneratedRegex(@"\A[A-Za-z]{1,32}\z")] private static partial Regex Word();
    [GeneratedRegex(@"\A(?!-)[A-Za-z0-9-]{1,63}(?<!-)\z")] private static partial Regex ComputerName();

    public static bool IsComputerName(string name) => ComputerName().IsMatch(name);

    /// <summary>The settings of one Linux. It starts when it is closed.</summary>
    public async Task<LinuxConfig> SettingsOf(Target target, CancellationToken stop = default)
    {
        string said = await Ask(Known(target).Id, "root", Script("config.sh"), ["look"], stop).ConfigureAwait(false);
        var facts = said.Split('\n').Select(line => line.TrimEnd('\r').Split('\t')).Where(part => part.Length == 2).ToDictionary(part => part[0], part => part[1]);
        if (said.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) != "ready") throw new Problem(Problem.LinuxFailed, said);
        bool Is(string name) => facts.GetValueOrDefault(name) == "on";
        return new(Is("services"), facts.GetValueOrDefault("computer", ""), Is("drives"), Is("programs"), Is("finds"));
    }

    /// <summary>Write them and close this Linux, because it reads them only when it starts. One that ran starts again.</summary>
    /// <param name="seen">What the person knew when they agreed that it closes.</param>
    public async Task SetSettingsOf(Target target, LinuxConfig wanted, LinuxUse? seen = null, CancellationToken stop = default)
    {
        if (wanted.Computer is not null && !IsComputerName(wanted.Computer)) throw new Problem(Problem.NameWrong, "", ("name", wanted.Computer));
        var linux = Known(target);
        NotBusy(linux.Id.ToString(), linux.Name);
        bool ran = (await Wsl.Running(stop).ConfigureAwait(false)).Contains(linux.Id);
        var use = await Close(linux, seen?.Yes, stop).ConfigureAwait(false);
        static string Said(bool on) => on ? "true" : "false";
        await Ask(linux.Id, "root", Script("config.sh"), ["set", Said(wanted.Services), wanted.Computer ?? "", Said(wanted.Drives), Said(wanted.Programs), Said(wanted.FindsPrograms)], stop).ConfigureAwait(false);
        await Wsl.Stop(linux.Name, stop).ConfigureAwait(false);
        if (!ran) return;
        await Ask(linux.Id, "", "true", [], stop).ConfigureAwait(false);
        if (use is { IsHeld: true }) await Hold(linux, stop).ConfigureAwait(false);
    }

    /// <summary>The file with the settings of one Linux in an editor of its own, in a window. Only its administrator may write it, and no program of Windows can.</summary>
    public async Task EditSettingsOf(Target target, CancellationToken stop = default)
    {
        var linux = Known(target);
        string editor = (await Ask(linux.Id, "", "command -v nano || command -v vim || command -v vi || true", [], stop).ConfigureAwait(false)).Trim();
        if (editor.Length == 0) throw new Problem(Problem.ToolMissing, "", ("name", linux.Name), ("tool", "nano"));
        await Wsl.Type(linux.Id, "root", [editor, "/etc/wsl.conf"], stop).ConfigureAwait(false);
    }

    /// <summary>A new login with a folder of its own. It has no password yet, so nobody can use it with one before a person sets it.</summary>
    /// <param name="isAdministrator">It may change the system with sudo after its password.</param>
    public async Task AddLogin(Target target, string name, bool isAdministrator, bool isUsual, CancellationToken stop = default)
    {
        CheckLogin(name);
        var linux = Known(target);
        NotBusy(linux.Id.ToString(), linux.Name);
        await People(linux, name, ["add", name, isAdministrator ? "asks" : "none"], stop).ConfigureAwait(false);
        if (isUsual) await MakeUsual(target, name, stop).ConfigureAwait(false);
    }

    /// <summary>Its programs end. Its files stay unless "withFiles", and then only its own folder in /home goes.</summary>
    public async Task RemoveLogin(Target target, string name, bool withFiles, CancellationToken stop = default)
    {
        var linux = Known(target);
        NotBusy(linux.Id.ToString(), linux.Name);
        await People(linux, name, ["remove", name, linux.Uid.ToString(CultureInfo.InvariantCulture), .. withFiles ? (string[])["files"] : []], stop).ConfigureAwait(false);
    }

    /// <summary>Linux opens with this login from its next start.</summary>
    public async Task MakeUsual(Target target, string name, CancellationToken stop = default) => await Ask(Known(target).Id, "root", Script("login.sh"), [name], stop).ConfigureAwait(false);

    private async Task People(Linux linux, string name, IReadOnlyList<string> order, CancellationToken stop)
    {
        try { await Ask(linux.Id, "root", Script("people.sh"), order, stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code == Problem.LinuxFailed && problem.Detail.Contains("taken ", StringComparison.Ordinal)) { throw new Problem(Problem.NameTaken, "", ("name", name)); }
        catch (Problem problem) when (problem.Code == Problem.LinuxFailed && problem.Detail.Contains("missing user", StringComparison.Ordinal)) { throw new Problem(Problem.TargetChanged, "", ("name", linux.Name)); }
    }

    /// <summary>Another name for a Linux. Its disk stays where it is. What this app keeps about it goes by its number, so that comes along. Its backups say the old name, and this is written down for them.</summary>
    public Job Rename(Target target, string name, LinuxUse? seen = null)
    {
        var now = Known(target);
        CheckName(name);
        CheckName(name, now.Disk);
        return Add("rename", [.. Of(now), .. Yes(seen), ("newName", name)]);
    }
}

/// <summary>Windows gives another name only to a closed Linux. When it doesn't start afterwards, it gets the old one again.</summary>
internal sealed class Rename(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make()
    {
        string from = this["name"], to = this["newName"];
        async Task Call(string name)
        {
            var now = ById("id") ?? throw new Problem(Problem.TargetChanged, "", ("now", "gone"));
            await Wsl.Stop(now.Name, default).ConfigureAwait(false);
            if (now.Name != name) await Wsl.Rename(now.Id, name, default).ConfigureAwait(false);
        }
        return
        [
            Pause(_ => Engine.CheckName(to, ById("id")!.Disk)),
            Switch(async () => { if (ById("id")?.Name != to) await CloseUnchanged(Same(Old), default).ConfigureAwait(false); await Call(to).ConfigureAwait(false); },
                () => Starts(ById("id")!, "", default), () => Call(from), () => ById("id")?.Name == to),
            new("backups", _ => { Engine.KeepName(Note.Id, from, to); Learn("backups", "1"); return Task.CompletedTask; }, _ => Task.FromResult(this["backups"] == "1"), CanStop: false)
        ];
    }

    protected override Task Settle() => StartAgain(CancellationToken.None);
    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;
}
