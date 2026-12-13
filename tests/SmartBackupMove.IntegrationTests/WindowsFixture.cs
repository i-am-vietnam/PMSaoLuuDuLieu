using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SmartBackupMove.IntegrationTests;

internal static class WindowsFixture
{
    internal static string CreateRoot(TemporaryWorkspace workspace, string name)
    {
        var path = Path.Combine(workspace.RootPath, name);
        Directory.CreateDirectory(path);
        return path;
    }

    internal static void CreateJunction(string link, string target)
    {
        var output = Run("cmd.exe", "/d", "/c", "mklink", "/J", link, target);
        if (output.ExitCode != 0)
            throw new IOException($"Không tạo được junction: {output.Text}");
    }

    internal static void RemoveJunction(TemporaryWorkspace workspace, string link)
    {
        var boundary = Path.GetFullPath(workspace.RootPath).TrimEnd('\\') + "\\";
        if (!Path.GetFullPath(link).StartsWith(boundary, StringComparison.OrdinalIgnoreCase) ||
            new DirectoryInfo(link).LinkTarget is null || !File.Exists(workspace.MarkerPath))
            throw new InvalidOperationException("Không đúng junction của fixture.");
        Directory.Delete(link); // Chỉ tháo junction tự tạo, không xóa cây nhận.
    }

    internal static (int ExitCode, string Text) Run(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Không chạy được công cụ test.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(10_000))
            throw new IOException("Công cụ test không kết thúc trong 10 giây.");
        return (process.ExitCode, stdout + stderr);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CreateHardLink(string link, string existing, IntPtr securityAttributes);
}

public sealed class JunctionFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> Failure = new(() =>
    {
        using var workspace = new TemporaryWorkspace();
        var target = WindowsFixture.CreateRoot(workspace, "target");
        var link = Path.Combine(workspace.RootPath, "link");
        try { WindowsFixture.CreateJunction(link, target); }
        catch (IOException ex) { return ex.Message; }
        finally
        {
            if (new DirectoryInfo(link).LinkTarget is not null)
                WindowsFixture.RemoveJunction(workspace, link);
        }
        return null;
    });

    public JunctionFactAttribute() => Skip = Failure.Value;
}
