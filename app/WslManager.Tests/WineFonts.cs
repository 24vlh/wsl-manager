using System.IO;
using System.Runtime.InteropServices;

namespace WslManager.App.Tests;

/// <summary>
/// Wine showed a new font to other threads before it was whole, and a run ended at address 0 once in some hundred starts. app/wine/dwrite.py corrects that in the image.
/// One thread makes a font, and others ask for the same one at that moment, as the two threads of WPF do. The gap is a few instructions long, so the first thread rests a moment whenever it leaves a lock.
/// The scheduler may do that at any time. Without the correction the program ends here.
/// </summary>
internal static unsafe class WineFonts
{
    private const int Others = 3, Rounds = 60;

    [DllImport("dwrite")] private static extern int DWriteCreateFactory(int kind, in Guid id, out nint made);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
    [DllImport("kernel32")] private static extern bool VirtualProtect(nint at, nint size, int how, out int before);

    private static delegate* unmanaged<nint, void> leave;
    [ThreadStatic] private static bool rests;

    [UnmanagedCallersOnly]
    private static void Leave(nint gate)
    {
        leave(gate);
        if (rests) Thread.Sleep(1);
    }

    public static void AreWholeWhenSeen()
    {
        Marshal.ThrowExceptionForHR(DWriteCreateFactory(0, new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48"), out nint factory));
        string name = Directory.GetFiles(@"Z:\usr\share\fonts\windows", "*.ttf").Order().First();
        nint made;
        fixed (char* path = name) Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, char*, nint, nint*, int>)Of(factory, 7))(factory, path, 0, &made));
        nint file = made;
        nint* goes = Import("dwrite", "LeaveCriticalSection");
        if (goes == null) throw new InvalidOperationException("The library for text has no lock where Wine 11 has one.");
        nint before = *goes;
        leave = (delegate* unmanaged<nint, void>)before;
        int shared = 0, refused = 0;
        Write(goes, (nint)(delegate* unmanaged<nint, void>)&Leave);
        try
        {
            using var gate = new Barrier(Others + 1);
            nint first = 0;
            var threads = Enumerable.Range(0, Others + 1).Select(who => new Thread(() =>
            {
                rests = who == 0;
                var dice = new Random(who);
                for (int round = 0; round < Rounds; round++)
                {
                    gate.SignalAndWait();
                    // A font takes some ten milliseconds here, so the others come at every moment of that.
                    if (who > 0) Wait(dice.NextDouble() * 20);
                    nint asked = file, face = 0;
                    if (((delegate* unmanaged<nint, int, uint, nint*, uint, int, nint*, int>)Of(factory, 9))(factory, 1, 1, &asked, 0, 0, &face) == 0) ((delegate* unmanaged<nint, ushort>)Of(face, 9))(face);
                    else Interlocked.Increment(ref refused);
                    if (who == 0) first = face;
                    gate.SignalAndWait();
                    if (who > 0 && face != 0 && face == first) Interlocked.Increment(ref shared);
                    gate.SignalAndWait();
                    if (face != 0) Release(face);
                }
            })).ToArray();
            foreach (var thread in threads) thread.Start();
            foreach (var thread in threads) thread.Join();
        }
        finally { Write(goes, before); }
        Release(file);
        Release(factory);
        if (refused > 0 || shared < Rounds / 2) throw new InvalidOperationException($"The threads shared a font {shared} times and got none {refused} times, so this has tried nothing.");
    }

    private static void Wait(double milliseconds)
    {
        long until = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(milliseconds * System.Diagnostics.Stopwatch.Frequency / 1000);
        while (System.Diagnostics.Stopwatch.GetTimestamp() < until) Thread.SpinWait(1);
    }

    private static nint Of(nint made, int place) => (*(nint**)made)[place];
    private static void Release(nint made) => ((delegate* unmanaged<nint, uint>)Of(made, 2))(made);

    private static void Write(nint* at, nint value)
    {
        VirtualProtect((nint)at, sizeof(nint), 4, out int before);
        *at = value;
        VirtualProtect((nint)at, sizeof(nint), before, out _);
    }

    /// <summary>Where a library keeps the address of a function that it takes from another one.</summary>
    private static nint* Import(string library, string function)
    {
        byte* start = (byte*)GetModuleHandleW(library), head = start + *(int*)(start + 60);
        for (int* from = (int*)(start + *(int*)(head + 24 + 112 + 8)); from[3] != 0; from += 5)
        {
            nint* names = (nint*)(start + from[0]), goes = (nint*)(start + from[4]);
            for (int i = 0; names[i] != 0; i++)
                if (names[i] > 0 && Marshal.PtrToStringAnsi((nint)(start + names[i] + 2)) == function) return goes + i;
        }
        return null;
    }
}
