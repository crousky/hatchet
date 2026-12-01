using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Factory.Engine.Workspace;

public sealed class PullRequestException(string message) : Exception(message);

/// <summary>Opens a pull request for a branch that is already pushed.</summary>
public interface IPullRequestHost
{
    /// <summary>Opens the pull request and returns its URL. If one is already open for the branch, returns that one's URL.</summary>
    Task<string> CreateAsync(string repositoryPath, string baseBranch, string headBranch, string title, string body, CancellationToken ct);
}

/// <summary>Opens pull requests with the GitHub CLI, signed in as whoever ran <c>gh auth login</c>.</summary>
public sealed partial class GitHubCli(string executable = "gh") : IPullRequestHost
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public async Task<string> CreateAsync(string repositoryPath, string baseBranch, string headBranch, string title, string body, CancellationToken ct)
    {
        // The body goes in a file: it can be long, and nothing in it is then read as an argument.
        var bodyFile = Path.Combine(Path.GetTempPath(), $"hatchet-pr-{Guid.NewGuid():N}.md");
        await File.WriteAllTextAsync(bodyFile, body, new UTF8Encoding(false), ct);
        try
        {
            var (exitCode, output, error) = await RunAsync(repositoryPath,
                ["pr", "create", "--base", baseBranch, "--head", headBranch, "--title", title, "--body-file", bodyFile], ct);
            var text = $"{output}\n{error}";
            if (exitCode == 0 && LastUrl(output) is { } url) return url;

            // gh refuses a second pull request for the same branch, and names the open one.
            if (text.Contains("already exists", StringComparison.OrdinalIgnoreCase) && LastUrl(text) is { } existing) return existing;

            var reason = string.Join('\n', new[] { error, output }.Select(s => s.Trim()).Where(s => s.Length > 0));
            throw new PullRequestException(reason.Length > 0 ? $"gh pr create failed: {reason}" : $"gh pr create failed with exit code {exitCode}.");
        }
        finally
        {
            try { File.Delete(bodyFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string? LastUrl(string text) => PullRequestUrl().Matches(text).LastOrDefault()?.Value;

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(string workingDirectory, string[] args, CancellationToken ct)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        // Nobody is at a terminal to answer gh or git, so they fail with a message instead of waiting.
        info.Environment["GH_PROMPT_DISABLED"] = "1";
        info.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["NO_COLOR"] = "1";

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new PullRequestException($"Could not start the GitHub CLI ({executable}).");
        }
        catch (Win32Exception)
        {
            throw new PullRequestException("The GitHub CLI (gh) isn't installed or isn't on PATH. Install it from https://cli.github.com and run \"gh auth login\".");
        }

        using (process)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (Win32Exception) { }
                if (ct.IsCancellationRequested) throw;
                throw new PullRequestException($"gh pr create didn't finish within {Timeout.TotalMinutes:0} minutes and was stopped.");
            }
            return (process.ExitCode, await stdout, await stderr);
        }
    }

    [GeneratedRegex(@"https://[^\s""'<>]+/pull/\d+")]
    private static partial Regex PullRequestUrl();
}
