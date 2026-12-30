using System.Reflection;
using System.Threading;
using WslManager.App;

namespace WslManager.App.Tests;

/// <summary>A question that waits for its answer: what was asked, of which Linux, and whether the one who asked still wants to know.</summary>
public sealed record Question(string What, string Linux, CancellationToken Stop)
{
    internal TaskCompletionSource Said { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Answer() => Said.SetResult();
    public void Fail(Exception why) => Said.SetException(why);
}

/// <summary>
/// Stands between the window and the stand-in and writes down what the window asks and orders. A check presses what a person would press,
/// so an order that no check brought has no way in the window, or nobody has tried it.
/// </summary>
public class Reached : DispatchProxy
{
    private static readonly HashSet<string> seen = [];
    private SampleManager manager = null!;

    public static IManager By(SampleManager manager)
    {
        var made = Create<IManager, Reached>();
        ((Reached)(object)made).manager = manager;
        return made;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? arguments)
    {
        seen.Add(method!.Name);
        // Its answer comes when the check says so, as from a Linux that starts first.
        if (manager.AnswersLater.Contains(method.Name))
        {
            var question = new Question(method.Name, arguments!.OfType<Target>().FirstOrDefault()?.Name ?? "", arguments!.OfType<CancellationToken>().FirstOrDefault());
            manager.Asked.Add(question);
            return typeof(Reached).GetMethod(nameof(Later), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(method.ReturnType.GetGenericArguments()[0]).Invoke(null, [question, () => method.Invoke(manager, arguments)]);
        }
        try { return method.Invoke(manager, arguments); }
        catch (TargetInvocationException error) when (error.InnerException is { } inner) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner); throw; }
    }

    private static async Task<T> Later<T>(Question question, Func<object?> answer)
    {
        await question.Said.Task;
        return await (Task<T>)answer()!;
    }

    /// <summary>Everything that the window can ask and order.</summary>
    private static string[] Wanted => [.. typeof(IManager).GetMethods().Select(method => method.Name).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>Checks that run in several parts each know a share, and app/wine.sh puts them together. One run with every check says it itself.</summary>
    public static int Report(string[] arguments)
    {
        if (arguments.Any(one => one.Contains('/'))) { Console.WriteLine($"REACHED {string.Join(" ", seen.Order(StringComparer.Ordinal))}\nWANTED {string.Join(" ", Wanted)}"); return 0; }
        if (arguments.Length > 0) return 0;
        string[] never = [.. Wanted.Except(seen)];
        foreach (string name in never) Console.WriteLine("NO WAY  " + name);
        return never.Length;
    }
}
