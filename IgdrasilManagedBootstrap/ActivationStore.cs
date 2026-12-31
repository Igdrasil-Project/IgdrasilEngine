using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace IgdrasilManagedBootstrap;

internal sealed class ActivationStore : IActivationStore
{
    private static string CacheFile(string scope) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Igdrasil", "Licenses", scope);

    public string Device(string scope)
    {
        var machine = OperatingSystem.IsWindows()
            ? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null) as string
            : File.ReadAllText("/etc/machine-id").Trim();
        if (string.IsNullOrWhiteSpace(machine)) throw new InvalidOperationException("Missing device identity.");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope + machine)));
    }

    public byte[]? Read(string scope)
    {
        if (!OperatingSystem.IsWindows())
        {
            var result = SecretTool("lookup", scope);
            return result.Length == 0 ? null : Convert.FromBase64String(result);
        }
        var file = CacheFile(scope);
        return !File.Exists(file) ? null : ProtectedData.Unprotect(File.ReadAllBytes(file),
            Convert.FromHexString(scope), DataProtectionScope.CurrentUser);
    }

    public void Write(string scope, byte[] data)
    {
        if (!OperatingSystem.IsWindows())
        {
            SecretTool("store", scope, Convert.ToBase64String(data));
            return;
        }
        var file = CacheFile(scope);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(data, Convert.FromHexString(scope), DataProtectionScope.CurrentUser));
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
    }

    public void Remove(string scope)
    {
        if (OperatingSystem.IsWindows()) File.Delete(CacheFile(scope));
        else SecretTool("clear", scope);
    }

    private static string SecretTool(string action, string scope, string? value = null)
    {
        var start = new ProcessStartInfo("/usr/bin/secret-tool")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false
        };
        start.ArgumentList.Add(action);
        if (action == "store") start.ArgumentList.Add("--label=Igdrasil offline activation");
        start.ArgumentList.Add("igdrasil-release");
        start.ArgumentList.Add(scope);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Secret Service unavailable.");
        if (value != null) child.StandardInput.Write(value);
        child.StandardInput.Close();
        var output = child.StandardOutput.ReadToEndAsync();
        if (!child.WaitForExit(30000))
        {
            child.Kill();
            throw new TimeoutException("Timed out waiting for Secret Service.");
        }
        if (child.ExitCode != 0 && action != "lookup")
            throw new InvalidOperationException("Secret Service could not update activation.");
        return output.GetAwaiter().GetResult().Trim();
    }
}
