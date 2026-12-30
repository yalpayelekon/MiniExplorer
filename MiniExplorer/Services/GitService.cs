using System.Diagnostics;
using System.IO;
using System.Text;

namespace MiniExplorer.Services;

public sealed class GitService
{
    public static string? FindRepositoryRoot(string directory)
    {
        if (!Directory.Exists(directory)) return null;
        for (var current = new DirectoryInfo(Path.GetFullPath(directory)); current is not null; current = current.Parent)
        {
            var marker = Path.Combine(current.FullName, ".git");
            if (Directory.Exists(marker) || File.Exists(marker)) return current.FullName;
        }
        return null;
    }

    public async Task<GitResult> RunAsync(string repository, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repository,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "Never";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git could not be started.");
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        return new GitResult(process.ExitCode, (await stdout).Trim(), (await stderr).Trim());
    }

    public async Task OpenGuiAsync(string repository)
    {
        var result = await RunAsync(repository, ["--exec-path"]);
        if (result.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error);
        var execPath = result.Output.Trim();
        if (!new[] { "git-gui", "git-gui.exe", "git-gui.cmd" }.Any(name => File.Exists(Path.Combine(execPath, name))))
            throw new InvalidOperationException(LocalizationService.Get("Git_GuiMissing"));
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repository, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("gui");
        var process = Process.Start(start) ?? throw new InvalidOperationException(LocalizationService.Get("Git_GuiMissing"));
        var error = process.StandardError.ReadToEndAsync();
        var exit = process.WaitForExitAsync();
        if (await Task.WhenAny(exit, Task.Delay(1500)) == exit)
        {
            using (process)
            {
                await exit;
                var details = (await error).Trim();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(string.IsNullOrEmpty(details) ? LocalizationService.Get("Git_GuiMissing") : details);
            }
        }
        else
        {
            _ = ObserveGuiAsync(process, exit, error);
        }
    }

    private static async Task ObserveGuiAsync(Process process, Task exit, Task<string> error)
    {
        using (process)
        {
            try { await exit; await error; }
            catch (Exception) { }
        }
    }
}

public sealed record GitResult(int ExitCode, string Output, string Error);
