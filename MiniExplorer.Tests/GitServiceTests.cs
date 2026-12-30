using System.IO;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class GitServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"MiniExplorer.GitTests.{Guid.NewGuid():N}");
    private readonly GitService _git = new();

    public GitServiceTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public async Task RepositoryActions_StageAllAndCommitMessageAsOneArgument()
    {
        await Run("init");
        await Run("config", "user.name", "Test User");
        await Run("config", "user.email", "test@example.invalid");
        var nested = Directory.CreateDirectory(Path.Combine(_directory, "nested")).FullName;
        File.WriteAllText(Path.Combine(_directory, "root.txt"), "root");
        File.WriteAllText(Path.Combine(nested, "child.txt"), "child");

        Assert.Equal(_directory, GitService.FindRepositoryRoot(nested), ignoreCase: true);
        await Run("add", "--all", "--", ".");
        await Run("commit", "-m", "Türkçe mesaj; $(nothing)");

        var message = await Run("log", "-1", "--format=%s");
        var files = await Run("ls-files");
        Assert.Equal("Türkçe mesaj; $(nothing)", message.Output);
        Assert.Contains("root.txt", files.Output);
        Assert.Contains("nested/child.txt", files.Output);
    }

    [Fact]
    public void FindRepositoryRoot_HandlesWorktreeMarkerFileAndMissingRepository()
    {
        Assert.Null(GitService.FindRepositoryRoot(_directory));
        File.WriteAllText(Path.Combine(_directory, ".git"), "gitdir: elsewhere");
        var nested = Directory.CreateDirectory(Path.Combine(_directory, "child")).FullName;
        Assert.Equal(_directory, GitService.FindRepositoryRoot(nested), ignoreCase: true);
    }

    [Fact]
    public async Task PullAndPush_TransferChangesBetweenLocalRepositories()
    {
        var remote = Path.Combine(_directory, "remote.git");
        var source = Directory.CreateDirectory(Path.Combine(_directory, "source")).FullName;
        var clone = Path.Combine(_directory, "clone");
        async Task<GitResult> Git(string directory, params string[] args)
        {
            var result = await _git.RunAsync(directory, ["-c", "maintenance.auto=false", "-c", "gc.auto=0", .. args]);
            Assert.True(result.ExitCode == 0, result.Error);
            return result;
        }

        await Git(_directory, "init", "--bare", remote);
        await Git(source, "init");
        await Git(source, "config", "user.name", "Test User");
        await Git(source, "config", "user.email", "test@example.invalid");
        File.WriteAllText(Path.Combine(source, "first.txt"), "first");
        await Git(source, "add", "--all");
        await Git(source, "commit", "-m", "first");
        await Git(source, "remote", "add", "origin", remote);
        await Git(source, "push", "-u", "origin", "HEAD");
        await Git(_directory, "clone", remote, clone);
        File.WriteAllText(Path.Combine(source, "second.txt"), "second");
        await Git(source, "add", "--all");
        await Git(source, "commit", "-m", "second");
        await Git(source, "push");
        await Git(clone, "pull");
        Assert.Equal("second", File.ReadAllText(Path.Combine(clone, "second.txt")));
    }

    private async Task<GitResult> Run(params string[] args)
    {
        var result = await _git.RunAsync(_directory, ["-c", "maintenance.auto=false", "-c", "gc.auto=0", .. args]);
        Assert.True(result.ExitCode == 0, result.Error);
        return result;
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_directory, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(file, FileAttributes.Normal); }
            catch (FileNotFoundException) { }
        }
        Directory.Delete(_directory, recursive: true);
    }
}
