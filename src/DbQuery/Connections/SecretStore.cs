using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DbQuery.Connections;

public interface ISecretStore
{
    bool IsAvailable { get; }
    void Set(Guid id, string password);
    string? Get(Guid id);
    void Delete(Guid id);
}

public static class SecretStores
{
    public static ISecretStore ForCurrentOs() =>
        OperatingSystem.IsWindows() ? new WindowsSecretStore() : new SecretToolStore();
}

/// <summary>Windows Credential Manager.</summary>
public sealed class WindowsSecretStore : ISecretStore
{
    private const uint Generic = 1, PersistLocalMachine = 2;
    private const int NotFound = 1168;

    public bool IsAvailable => OperatingSystem.IsWindows();

    private static string Target(Guid id) => $"dbquery:{id}";

    public void Set(Guid id, string password)
    {
        var bytes = Encoding.Unicode.GetBytes(password);
        var blob = Marshal.AllocHGlobal(bytes.Length + 1);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential
            {
                Type = Generic, TargetName = Target(id), UserName = "dbquery",
                Persist = PersistLocalMachine, BlobSize = (uint)bytes.Length, Blob = blob,
            };
            if (!CredWrite(ref credential, 0)) throw new Win32Exception();
        }
        finally
        {
            Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
            Marshal.FreeHGlobal(blob);
        }
    }

    public string? Get(Guid id)
    {
        if (!CredRead(Target(id), Generic, 0, out var pointer))
        {
            var error = Marshal.GetLastWin32Error();
            return error == NotFound ? null : throw new Win32Exception(error);
        }
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            return credential.BlobSize == 0 ? "" : Marshal.PtrToStringUni(credential.Blob, (int)credential.BlobSize / 2);
        }
        finally { CredFree(pointer); }
    }

    public void Delete(Guid id)
    {
        if (!CredDelete(Target(id), Generic, 0) && Marshal.GetLastWin32Error() is var error && error != NotFound)
            throw new Win32Exception(error);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32")]
    private static extern void CredFree(IntPtr buffer);
}

/// <summary>Linux Secret Service (GNOME Keyring, KWallet) through the <c>secret-tool</c> CLI.
/// The password travels over stdin/stdout, never as a process argument.
/// Calls can block on a keyring unlock prompt: keep them off the UI thread.</summary>
public sealed class SecretToolStore : ISecretStore
{
    private bool? _available;

    public bool IsAvailable => _available ??= Probe();

    private bool Probe()
    {
        try
        {
            var (exit, _, error) = Run(null, "lookup", "app", "dbquery", "id", "probe");
            return exit == 0 || error.Length == 0;
        }
        catch (Exception e) when (e is Win32Exception or TimeoutException) { return false; }
    }

    public void Set(Guid id, string password)
    {
        var (exit, _, error) = Run(password, "store", "--label=dbquery", "app", "dbquery", "id", id.ToString());
        if (exit != 0) throw new InvalidOperationException($"secret-tool: {error}");
    }

    public string? Get(Guid id)
    {
        var (exit, output, error) = Run(null, "lookup", "app", "dbquery", "id", id.ToString());
        if (exit == 0) return output;
        return error.Length == 0 ? null : throw new InvalidOperationException($"secret-tool: {error}");
    }

    public void Delete(Guid id)
    {
        var (exit, _, error) = Run(null, "clear", "app", "dbquery", "id", id.ToString());
        if (exit != 0 && error.Length > 0) throw new InvalidOperationException($"secret-tool: {error}");
    }

    private static (int Exit, string Output, string Error) Run(string? input, params string[] arguments)
    {
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo("secret-tool", arguments)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, UseShellExecute = false, CreateNoWindow = true,
        };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (input is not null) process.StandardInput.Write(input);
        process.StandardInput.Close();
        if (!process.WaitForExit(TimeSpan.FromSeconds(5)))
        {
            process.Kill();
            throw new TimeoutException("secret-tool nie odpowiada.");
        }
        return (process.ExitCode, output.Result, error.Result.Trim());
    }
}
