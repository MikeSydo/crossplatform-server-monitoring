using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Monitoring.Agent.Credentials;

/// <summary>
/// What enrollment leaves on the host. The token is a secret: ToString leaves it out, and it is stored
/// only in the agent state directory (ARCHITECTURE.md section 6).
/// </summary>
public sealed record AgentCredential(Guid HostId, string Token, string ServerUrl)
{
    public override string ToString() => $"AgentCredential {{ ServerUrl = {ServerUrl} }}";
}

public interface ICredentialStore
{
    AgentCredential? Load();

    void Save(AgentCredential credential);
}

public static class CredentialStoreFactory
{
    /// <summary>DPAPI on Windows, a 0600 file elsewhere.</summary>
    public static ICredentialStore Create(string stateDirectory) =>
        OperatingSystem.IsWindows()
            ? new DpapiCredentialStore(stateDirectory)
            : new FileCredentialStore(stateDirectory);
}

/// <summary>Plain JSON file readable only by the agent user (mode 0600 on Unix).</summary>
public sealed class FileCredentialStore(string stateDirectory) : ICredentialStore
{
    private readonly string _path = Path.Combine(stateDirectory, "credential.json");

    public AgentCredential? Load() =>
        File.Exists(_path) ? CredentialFile.Deserialize(File.ReadAllBytes(_path)) : null;

    public void Save(AgentCredential credential) => CredentialFile.WriteAtomically(_path, CredentialFile.Serialize(credential));
}

/// <summary>JSON protected with DPAPI in machine scope, so the Windows Service account can read it.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiCredentialStore(string stateDirectory) : ICredentialStore
{
    private static readonly byte[] Entropy = "Monitoring.Agent.Credential"u8.ToArray();

    private readonly string _path = Path.Combine(stateDirectory, "credential.dat");

    public AgentCredential? Load() =>
        File.Exists(_path)
            ? CredentialFile.Deserialize(ProtectedData.Unprotect(File.ReadAllBytes(_path), Entropy, DataProtectionScope.LocalMachine))
            : null;

    public void Save(AgentCredential credential) =>
        CredentialFile.WriteAtomically(
            _path, ProtectedData.Protect(CredentialFile.Serialize(credential), Entropy, DataProtectionScope.LocalMachine));
}

internal static class CredentialFile
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static byte[] Serialize(AgentCredential credential) => JsonSerializer.SerializeToUtf8Bytes(credential, Options);

    public static AgentCredential? Deserialize(byte[] json) => JsonSerializer.Deserialize<AgentCredential>(json, Options);

    /// <summary>Writes a temporary file created with mode 0600 and moves it over the old one.</summary>
    public static void WriteAtomically(string path, byte[] content)
    {
        AgentDirectories.EnsurePrivate(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var stream = new FileStream(temporary, options))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}

public static class AgentDirectories
{
    /// <summary>Creates a directory that only the agent user can enter (mode 0700 on Unix).</summary>
    public static void EnsurePrivate(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public static string DefaultStateDirectory() =>
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MonitoringAgent")
            : "/var/lib/monitoring-agent";
}
