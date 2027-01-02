namespace WslManager;

/// <summary>
/// The boundary to WSL. The engine does everything else itself, so the tests put a WSL of their own here and end the program before, in the middle of and after each call.
/// A command that fails throws a <see cref="Problem"/> with a code that does not depend on the language of Windows.
/// </summary>
public interface IWsl
{
    /// <summary>The version of WSL, or null when it is not there.</summary>
    Task<Version?> Version(CancellationToken stop);
    /// <summary>The part of Windows in which Linux runs. After it was installed, it is there only from the next start of Windows on. The version says nothing about it.</summary>
    bool HasPlatform { get; }
    /// <summary>Install WSL with the part of Windows that it needs, or update it. Windows asks for permission. When it has to restart first, that is the problem <see cref="Problem.RestartNeeded"/>.</summary>
    Task Update(CancellationToken stop);
    /// <summary>Put the files and settings of the WSL that is there back in their places, with the same version. Windows asks for permission. It never restarts Windows.</summary>
    Task<Repaired> Repair(CancellationToken stop);
    /// <summary>Start the service of Windows again that makes the network of WSL. Windows asks for permission. Other virtual machines and containers lose their network for a moment.</summary>
    Task RenewNetwork(CancellationToken stop);
    /// <summary>What an installer on a drive holds, or null when it is not one of Microsoft for WSL.</summary>
    WslPackage? Look(string file);
    /// <summary>Put in the WSL of this installer, also an earlier one. It is looked at again right before. Windows asks for permission.</summary>
    Task<Repaired> Install(string file, CancellationToken stop);
    /// <summary>Whether the part of Windows in which Linux runs was started with Windows. It can be there and still be turned off.</summary>
    bool IsPlatformOn { get; }
    /// <summary>Turn on this part of Windows, and have Windows start it. Windows asks once for permission and has to restart afterwards.</summary>
    Task TurnOn(CancellationToken stop);

    /// <summary>What Windows has in its list. It starts nothing.</summary>
    IReadOnlyList<Linux> List();
    /// <summary>The IDs of those that run now. It starts nothing.</summary>
    Task<IReadOnlySet<Guid>> Running(CancellationToken stop);

    /// <summary>Install a system from the file of its publisher. It does not start.</summary>
    /// <param name="made">Called as soon as WSL has made a file in the folder, and again for more. The one who calls can then recognise them later.</param>
    Task Create(string name, string folder, string image, Action made, CancellationToken stop);
    /// <summary>Make a Linux from the files of another one.</summary>
    Task Import(string name, string folder, Stream files, Action made, CancellationToken stop);
    /// <summary>All files of a Linux. It is stopped for it.</summary>
    Task Export(string name, Stream files, CancellationToken stop);

    Task Stop(string name, CancellationToken stop);
    /// <summary>Keep it running until somebody stops it, also after this program has ended. Without a window WSL ends a Linux that nobody uses after a few seconds.</summary>
    Task Hold(Guid id, CancellationToken stop);
    /// <summary>End every Linux and the machine in which they run.</summary>
    Task ShutDown(CancellationToken stop);
    /// <summary>Remove the entry and its disk for good.</summary>
    Task Unregister(string name, CancellationToken stop);
    /// <summary>Another name. The Linux has to be stopped.</summary>
    Task Rename(Guid id, string name, CancellationToken stop);
    /// <summary>Another place of its disk. The Linux has to be stopped, and nothing is moved.</summary>
    Task Relocate(Guid id, string disk, CancellationToken stop);
    /// <summary>Add a disk to the list where it lies.</summary>
    Task Adopt(string name, string disk, CancellationToken stop);
    /// <summary>Make the disk as small as its files. It is stopped for it.</summary>
    Task Shrink(string name, CancellationToken stop);
    /// <summary>Make a folder of files, the first generation, into a Linux with a disk. It is stopped for it.</summary>
    /// <param name="made">Called again and again while the disk grows.</param>
    Task ConvertOld(string name, Action made, CancellationToken stop);
    Task MakeDefault(string name, CancellationToken stop);

    /// <summary>The app has asked for the login already. So the questions of the publisher at the first start do not come. It can run again.</summary>
    Task SkipFirstQuestions(Guid id, CancellationToken stop);

    /// <summary>Run a script in Linux and give back what it says. The script comes as text through its input, never as a part of the command.</summary>
    /// <param name="user">Empty is the login of this Linux.</param>
    Task<string> Say(Guid id, string user, string script, IReadOnlyList<string> values, CancellationToken stop, Action<string>? tells = null);

    /// <summary>Run a command of Linux with the login of this Linux, and give it these bytes. It ends well only when the command took all of them.</summary>
    Task Give(Guid id, IReadOnlyList<string> command, Stream bytes, CancellationToken stop);

    /// <summary>Run a command of Linux in a window where the person types. A command line lends its own. Nobody here sees what is typed.</summary>
    /// <returns>Whether the command ended well. Closing the window is no.</returns>
    Task<bool> Type(Guid id, string user, IReadOnlyList<string> command, CancellationToken stop);
}

/// <summary>What Windows did when it should put WSL back.</summary>
public enum Repaired
{
    /// <summary>It has nothing with which it could do that.</summary>
    Nothing,
    Whole,
    /// <summary>Some files were in use. Windows puts those in their places while it restarts, whenever the person does that.</summary>
    AfterRestart
}
