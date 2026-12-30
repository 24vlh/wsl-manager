using Jsy.Desktop;

namespace WslManager.App;

/// <summary>
/// The dialogs of Windows in which a person chooses a folder or a file. They stand in one place, because no check can press anything in them:
/// it puts its answer in their place and sees what becomes of it.
/// </summary>
public static class Pick
{
    /// <summary>What a check answers in place of the person. Null opens the dialog.</summary>
    public static Func<string?>? Answer { get; set; }

    public static string? Folder(string purpose, string title = "", string start = "") => Answer is { } answer ? answer() : FileChoice.OpenFolder(purpose, title, start);
    public static string? File(string purpose, FileKind kind) => Answer is { } answer ? answer() : FileChoice.OpenFile(purpose, kind);
}
