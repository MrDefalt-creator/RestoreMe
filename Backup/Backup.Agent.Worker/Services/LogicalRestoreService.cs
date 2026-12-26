using System.ComponentModel;
using System.Runtime.InteropServices;
using Backup.Agent.Worker.Interfaces;
using Backup.Agent.Worker.Options;
using Backup.Shared.Contracts.DTOs.Policies;
using Microsoft.Extensions.Options;

namespace Backup.Agent.Worker.Services;

public class LogicalRestoreService : ILogicalRestoreService
{
    private readonly AgentOptions _agentOptions;

    public LogicalRestoreService(IOptions<AgentOptions> agentOptions)
    {
        _agentOptions = agentOptions.Value;
    }

    public async Task RestoreAsync(
        string policyType,
        BackupPolicyDatabaseSettingsDto settings,
        string dumpFilePath,
        CancellationToken cancellationToken)
    {
        if (string.Equals(policyType, "postgres", StringComparison.OrdinalIgnoreCase))
        {
            await RestorePostgreSqlAsync(settings, dumpFilePath, cancellationToken);
        }
        else if (string.Equals(policyType, "mysql", StringComparison.OrdinalIgnoreCase))
        {
            await RestoreMySqlAsync(settings, dumpFilePath, cancellationToken);
        }
        else
        {
            throw new InvalidOperationException($"Unsupported logical policy type '{policyType}'.");
        }
    }

    private async Task RestorePostgreSqlAsync(
        BackupPolicyDatabaseSettingsDto settings,
        string dumpFilePath,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string> { "-X", "--set=ON_ERROR_STOP=1", "--no-password" };

        if (!string.IsNullOrWhiteSpace(settings.Host))
        { arguments.Add("--host"); arguments.Add(settings.Host); }

        if (settings.Port.HasValue)
        { arguments.Add("--port"); arguments.Add(settings.Port.Value.ToString()); }

        if (!string.IsNullOrWhiteSpace(settings.Username))
        { arguments.Add("--username"); arguments.Add(settings.Username); }

        arguments.Add("--dbname");
        arguments.Add(settings.DatabaseName);

        var env = new Dictionary<string, string?>();
        if (string.Equals(settings.AuthMode, "credentials", StringComparison.OrdinalIgnoreCase))
            env["PGPASSWORD"] = settings.Password;

        await RunRestoreProcessAsync(_agentOptions.PostgreSqlRestoreCommand, arguments, env, dumpFilePath, cancellationToken);
    }

    private async Task RestoreMySqlAsync(
        BackupPolicyDatabaseSettingsDto settings,
        string dumpFilePath,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>();

        if (!string.IsNullOrWhiteSpace(settings.Host))
            arguments.Add($"--host={settings.Host}");
        if (settings.Port.HasValue)
            arguments.Add($"--port={settings.Port.Value}");
        if (!string.IsNullOrWhiteSpace(settings.Username))
            arguments.Add($"--user={settings.Username}");

        arguments.Add($"--database={settings.DatabaseName}");

        var env = new Dictionary<string, string?> { ["MYSQL_PWD"] = settings.Password };

        await RunRestoreProcessAsync(_agentOptions.MySqlRestoreCommand, arguments, env, dumpFilePath, cancellationToken);
    }

    private static async Task RunRestoreProcessAsync(
        string command,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?> environment,
        string inputFilePath,
        CancellationToken cancellationToken)
    {
        var executablePath = ResolveExecutablePath(command);

        using var process = new System.Diagnostics.Process();
        process.StartInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = executablePath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in arguments) process.StartInfo.ArgumentList.Add(arg);

        foreach (var pair in environment)
        {
            if (!string.IsNullOrWhiteSpace(pair.Value))
                process.StartInfo.Environment[pair.Key] = pair.Value;
        }

        try { process.Start(); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 2)
        {
            throw new InvalidOperationException($"Restore tool '{command}' was not found.", ex);
        }

        var stderrTask = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
        var stdoutTask = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
        try
        {
            // Always close stdin, including decompression failures. Waiting for exit
            // before observing the input task can otherwise wait forever for EOF.
            await using (var input = process.StandardInput.BaseStream)
            await using (var source = DumpArtifactReader.OpenForRestore(inputFilePath))
                await source.CopyToAsync(input, cancellationToken);
            await Task.WhenAll(process.WaitForExitAsync(cancellationToken), stderrTask, stdoutTask);
        }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Restore process '{executablePath}' failed with exit code {process.ExitCode}.");
        }
    }

    private static string ResolveExecutablePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
            throw new InvalidOperationException("Restore tool command is not configured.");

        if (Path.IsPathRooted(command) || command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar))
        {
            if (File.Exists(command)) return command;
            throw new InvalidOperationException($"Configured restore tool path '{command}' does not exist.");
        }

        var pathValue = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathValue))
        {
            var extensions = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? (Environment.GetEnvironmentVariable("PATHEXT")?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [".EXE", ".CMD", ".BAT"])
                : [string.Empty];

            foreach (var dir in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                foreach (var ext in extensions)
                {
                    var candidate = Path.Combine(dir, command.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? command : command + ext);
                    if (File.Exists(candidate)) return candidate;
                }
        }

        return command;
    }
}
