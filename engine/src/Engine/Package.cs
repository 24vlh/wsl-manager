using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace WslManager;

/// <summary>What an installer of Windows says about itself, and whether Windows trusts its signature. It installs nothing.</summary>
internal static partial class Package
{
    // The same in every version of WSL: https://github.com/microsoft/WSL/blob/master/msipackage/package.wix.in
    private const string Wsl = "{6D5B792B-1EDC-4DE9-8EAD-201B820F8E82}";

    /// <summary>The version of WSL in this installer, or null when it is not one of Microsoft for WSL.</summary>
    public static Version? VersionOfWsl(string file) =>
        IsTrusted(file) && Signer(file) == "Microsoft Corporation" && Says(file) is { } said && Wsl.Equals(said.GetValueOrDefault("UpgradeCode"), StringComparison.OrdinalIgnoreCase)
        && Version.TryParse(said.GetValueOrDefault("ProductVersion"), out var version) ? version : null;

    private static string Signer(string file)
    {
        try
        {
#pragma warning disable SYSLIB0057 // The newer way reads certificates only and not the one in a signature. WinVerifyTrust has judged it already.
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            return certificate.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (System.Security.Cryptography.CryptographicException) { return ""; }
    }

    private static unsafe bool IsTrusted(string file)
    {
        fixed (char* path = file)
        {
            var what = new TrustFile { Size = (uint)sizeof(TrustFile), Path = path };
            // No window, no question to a server about certificates that were taken back: without internet that would refuse every installer. Windows checks the whole file and the chain.
            var ask = new TrustData { Size = (uint)sizeof(TrustData), Ui = 2, Union = 1, File = &what, State = 1, Flags = 0x1000 };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            int answer = WinVerifyTrust(-1, &action, &ask);
            ask.State = 2;
            _ = WinVerifyTrust(-1, &action, &ask);
            return answer == 0;
        }
    }

    public static Dictionary<string, string>? Says(string file)
    {
        if (MsiOpenDatabaseW(file, 0, out uint all) != 0) return null;
        uint view = 0;
        try
        {
            if (MsiDatabaseOpenViewW(all, "SELECT `Property`, `Value` FROM `Property`", out view) != 0 || MsiViewExecute(view, 0) != 0) return null;
            var said = new Dictionary<string, string>();
            while (MsiViewFetch(view, out uint line) == 0)
            {
                said[Text(line, 1)] = Text(line, 2);
                _ = MsiCloseHandle(line);
            }
            return said;
        }
        finally
        {
            if (view != 0) _ = MsiCloseHandle(view);
            _ = MsiCloseHandle(all);
        }
    }

    private static string Text(uint line, uint field)
    {
        char[] text = new char[1024];
        uint length = (uint)text.Length;
        return MsiRecordGetStringW(line, field, text, ref length) == 0 ? new string(text, 0, (int)length) : "";
    }

    [StructLayout(LayoutKind.Sequential)] private unsafe struct TrustFile { public uint Size; public char* Path; public nint Handle, Subject; }
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustData
    {
        public uint Size; public nint Policy, Sip; public uint Ui, Revocation, Union; public TrustFile* File;
        public uint State; public nint StateHandle, Url; public uint Flags, Context; public nint Signature;
    }

    [LibraryImport("wintrust.dll")] private static unsafe partial int WinVerifyTrust(nint window, Guid* action, TrustData* data);
    [LibraryImport("msi.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint MsiOpenDatabaseW(string file, nint mode, out uint database);
    [LibraryImport("msi.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint MsiDatabaseOpenViewW(uint database, string question, out uint view);
    [LibraryImport("msi.dll")] private static partial uint MsiViewExecute(uint view, uint record);
    [LibraryImport("msi.dll")] private static partial uint MsiViewFetch(uint view, out uint record);
    [LibraryImport("msi.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint MsiRecordGetStringW(uint record, uint field, [Out] char[] text, ref uint length);
    [LibraryImport("msi.dll")] private static partial uint MsiCloseHandle(uint handle);
}
