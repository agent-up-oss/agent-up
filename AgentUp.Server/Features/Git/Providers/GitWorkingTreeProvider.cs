using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using AgentUp.Server.Features.Git.DTOs;
using AgentUp.Server.Features.Git.Interfaces;

namespace AgentUp.Server.Features.Git.Providers;

public sealed partial class GitWorkingTreeProvider : IGitWorkingTreeProvider
{
    private const string BinaryDiffMarker = "Binary files ";

    public async Task<IReadOnlyList<GitChangeEntry>> GetChangesAsync(
        string worktreePath,
        CancellationToken cancellationToken = default)
    {
        var output = await RunGitAsync(worktreePath, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken, trimOutput: false);
        return ParsePorcelainStatus(output)
            .DistinctBy(entry => entry.Path, StringComparer.Ordinal)
            .OrderBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<GitChangeEntry>> GetWorktreeChangesAsync(
        string worktreePath,
        CancellationToken cancellationToken = default)
    {
        var prefix = NormalizeSeparators(await RunGitAsync(worktreePath, ["rev-parse", "--show-prefix"], cancellationToken));
        var changes = await GetChangesAsync(worktreePath, cancellationToken);
        if (prefix.Length == 0)
            return changes;
        return changes
            .Where(change => change.Path.StartsWith(prefix, StringComparison.Ordinal))
            .Select(change => change with { Path = change.Path[prefix.Length..] })
            .Where(change => change.Path.Length > 0)
            .ToList();
    }

    public async Task<GitHeadState> GetHeadStateAsync(
        string worktreePath,
        CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var branch = await RunGitAsync(repoRoot, ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken);
        var commit = await RunGitAsync(repoRoot, ["rev-parse", "HEAD"], cancellationToken);
        var listed = await RunGitAsync(repoRoot, ["branch", "--format=%(refname:short)"], cancellationToken, trimOutput: false);
        var remoteListed = await RunGitAsync(
            repoRoot,
            ["branch", "-r", "--format=%(refname:short)"],
            cancellationToken,
            trimOutput: false);
        var branches = ParseLines(listed)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (branch.Length > 0 && !branches.Contains(branch, StringComparer.Ordinal))
            branches.Insert(0, branch);

        var remotes = ParseRemoteBranches(remoteListed);
        var (upstream, ahead, behind) = await ReadUpstreamAsync(repoRoot, cancellationToken);
        return new GitHeadState(branch, branches, remotes, upstream, ahead, behind, commit);
    }

    public async Task<GitFileDiff?> GetFileDiffAsync(
        string worktreePath,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var safePath = NormalizeRepoRelativePath(repoRoot, filePath);
        var changes = await GetChangesAsync(repoRoot, cancellationToken);
        var change = changes.FirstOrDefault(entry => string.Equals(entry.Path, safePath, StringComparison.Ordinal));
        if (change is null)
            return null;

        var diff = change.Status == GitChangeStatus.Untracked
            ? await RunGitAsync(repoRoot, ["diff", "--no-index", "--", NullDevicePath(), safePath], cancellationToken, allowedExitCodes: [0, 1], trimOutput: false)
            : await RunGitAsync(repoRoot, ["diff", "HEAD", "--", safePath], cancellationToken, trimOutput: false);

        return new GitFileDiff(safePath, change.Status, diff.Contains(BinaryDiffMarker, StringComparison.Ordinal), diff);
    }

    public async Task<string> CommitAsync(
        string worktreePath,
        IReadOnlyList<string> files,
        string message,
        CancellationToken cancellationToken = default)
    {
        var commitMessage = NormalizeCommitMessage(message);
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var safeFiles = files.Select(file => NormalizeRepoRelativePath(repoRoot, file)).Distinct(StringComparer.Ordinal).ToList();
        if (safeFiles.Count == 0)
            throw new InvalidOperationException("Select at least one file to commit.");

        var changed = (await GetChangesAsync(repoRoot, cancellationToken))
            .ToDictionary(change => change.Path, StringComparer.Ordinal);
        var unknown = safeFiles.FirstOrDefault(file => !changed.ContainsKey(file));
        if (unknown is not null)
            throw new InvalidOperationException($"Git file path '{unknown}' is not a changed file in this workspace.");

        var committable = new List<string>();
        foreach (var file in safeFiles)
        {
            var eligible = await CanMutatePathAsync(
                repoRoot,
                file,
                changed[file].Status,
                requireHeadForMissing: true,
                cancellationToken);
            if (eligible)
                committable.Add(file);
        }

        if (committable.Count == 0)
            throw new InvalidOperationException("The selected files are no longer in this worktree. Refresh the change list and try again.");

        var skipped = safeFiles.Where(file => !committable.Contains(file, StringComparer.Ordinal)).ToList();
        if (skipped.Count > 0)
            await RunGitAsync(repoRoot, Concat("restore", "--staged", "--", skipped), cancellationToken, allowedExitCodes: [0, 1]);

        await RunGitAsync(repoRoot, Concat("add", "--", committable), cancellationToken);
        await RunGitAsync(repoRoot, Concat("commit", "--only", "--message", commitMessage, "--", committable), cancellationToken);
        return await RunGitAsync(repoRoot, ["rev-parse", "HEAD"], cancellationToken);
    }

    public async Task DiscardAsync(
        string worktreePath,
        IReadOnlyList<string> files,
        CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var safeFiles = files.Select(file => NormalizeRepoRelativePath(repoRoot, file)).Distinct(StringComparer.Ordinal).ToList();
        if (safeFiles.Count == 0)
            throw new InvalidOperationException("Select at least one file to discard.");

        var changed = (await GetChangesAsync(repoRoot, cancellationToken))
            .ToDictionary(change => change.Path, StringComparer.Ordinal);
        var unknown = safeFiles.FirstOrDefault(file => !changed.ContainsKey(file));
        if (unknown is not null)
            throw new InvalidOperationException($"Git file path '{unknown}' is not a changed file in this workspace.");

        var tracked = new List<string>();
        var untracked = new List<string>();
        var stagedAdditions = new List<string>();
        foreach (var file in safeFiles)
        {
            var status = changed[file].Status;
            var onDisk = File.Exists(Path.GetFullPath(Path.Join(Path.GetFullPath(repoRoot), file)));
            var inHead = await HeadContainsAsync(repoRoot, file, cancellationToken);
            if (status is GitChangeStatus.Added && !inHead)
            {
                stagedAdditions.Add(file);
                continue;
            }

            if (status is GitChangeStatus.Untracked)
            {
                if (onDisk)
                    untracked.Add(file);
                continue;
            }

            if (onDisk || inHead)
                tracked.Add(file);
        }

        if (tracked.Count == 0 && untracked.Count == 0 && stagedAdditions.Count == 0)
            throw new InvalidOperationException("The selected files are no longer in this worktree. Refresh the change list and try again.");

        if (tracked.Count > 0)
            await RunGitAsync(repoRoot, Concat("restore", "--source=HEAD", "--staged", "--worktree", "--", tracked), cancellationToken);
        if (stagedAdditions.Count > 0)
        {
            await RunGitAsync(repoRoot, Concat("restore", "--staged", "--", stagedAdditions), cancellationToken);
            untracked.AddRange(stagedAdditions.Where(file =>
                File.Exists(Path.GetFullPath(Path.Join(Path.GetFullPath(repoRoot), file)))));
        }
        if (untracked.Count > 0)
            await RunGitAsync(repoRoot, Concat("clean", "-f", "--", untracked), cancellationToken);
    }

    public async Task SwitchBranchAsync(
        string worktreePath,
        string name,
        bool create,
        CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var branch = await NormalizeBranchNameAsync(repoRoot, name, cancellationToken);
        if (create)
            await RunGitAsync(repoRoot, ["switch", "-c", branch], cancellationToken);
        else
            await RunGitAsync(repoRoot, ["switch", "--", branch], cancellationToken);
    }

    public async Task StartBranchAsync(string worktreePath, string branch, CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        await RunGitAsync(repoRoot, ["check-ref-format", "--branch", branch], cancellationToken);
        await RunGitAsync(repoRoot, ["switch", "-C", branch], cancellationToken);
    }

    public async Task CheckoutRemoteAsync(
        string worktreePath,
        string name,
        CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var requested = await NormalizeBranchNameAsync(repoRoot, name, cancellationToken);
        var head = await GetHeadStateAsync(repoRoot, cancellationToken);
        var matches = MatchRemoteBranches(requested, head.RemoteBranches);
        if (matches.Count == 0)
            throw new InvalidOperationException($"No remote-tracking branch named '{requested}'.");
        if (matches.Count > 1)
            throw new InvalidOperationException($"Branch '{requested}' exists on multiple remotes.");

        var target = matches[0];
        var localName = target.Name;
        if (head.LocalBranches.Contains(localName, StringComparer.Ordinal))
        {
            await RunGitAsync(repoRoot, ["switch", "--", localName], cancellationToken);
            return;
        }

        var startPoint = $"{target.Remote}/{target.Name}";
        await RunGitAsync(repoRoot, ["switch", "--track", startPoint], cancellationToken);
    }

    public Task FetchAsync(string worktreePath, string? remote, CancellationToken cancellationToken = default)
        => RunRemoteAsync(
            worktreePath,
            string.IsNullOrWhiteSpace(remote)
                ? ["fetch", "--prune"]
                : ["fetch", "--prune", "--", NormalizeRemoteName(remote)],
            cancellationToken);

    public Task PullAsync(string worktreePath, bool rebase, CancellationToken cancellationToken = default)
        => RunRemoteAsync(worktreePath, rebase ? ["pull", "--rebase"] : ["pull", "--ff-only"], cancellationToken);

    public async Task PushAsync(
        string worktreePath,
        bool forceWithLease,
        bool setUpstream,
        CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var arguments = new List<string> { "push" };
        if (forceWithLease)
            arguments.Add("--force-with-lease");
        if (setUpstream)
        {
            var head = await GetHeadStateAsync(repoRoot, cancellationToken);
            if (head.Branch.Length == 0 || string.Equals(head.Branch, "HEAD", StringComparison.Ordinal))
                throw new InvalidOperationException("Push requires a checked-out branch.");

            var remote = RemoteNameFromUpstream(head.Upstream) ?? "origin";
            arguments.Add("-u");
            arguments.Add(remote);
            arguments.Add(head.Branch);
        }
        else
        {
            var (upstream, _, _) = await ReadUpstreamAsync(repoRoot, cancellationToken);
            if (string.IsNullOrEmpty(upstream))
                throw new InvalidOperationException("This branch has no upstream. Push with setUpstream to create one.");
        }

        await RunRemoteAsync(repoRoot, arguments, cancellationToken);
    }

    public async Task<GitLog> GetLogAsync(
        string worktreePath,
        int? max,
        CancellationToken cancellationToken = default,
        int? skip = null,
        string? until = null)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var limit = Math.Clamp(max ?? 100, 1, 200);
        var arguments = new List<string>
        {
            "log",
            "--decorate=full",
            "--pretty=format:%H%x1f%h%x1f%P%x1f%s%x1f%an%x1f%aI%x1f%D",
            "-n",
            (limit + 1).ToString(),
        };
        AppendLogCursor(arguments, skip, until);
        var output = await RunGitAsync(
            repoRoot,
            arguments,
            cancellationToken,
            allowedExitCodes: [0, 128],
            trimOutput: false);
        var commits = ParseLog(output);
        var hasMore = commits.Count > limit;
        if (hasMore)
            commits = commits.Take(limit).ToList();
        return new GitLog(commits, hasMore);
    }

    private static void AppendLogCursor(List<string> arguments, int? skip, string? until)
    {
        if (!string.IsNullOrWhiteSpace(until))
        {
            arguments.Add("--skip=1");
            arguments.Add(NormalizeLogCursor(until));
            return;
        }

        var offset = Math.Clamp(skip ?? 0, 0, 100_000);
        if (offset > 0)
            arguments.Add($"--skip={offset}");
    }

    private static string NormalizeLogCursor(string until)
    {
        var trimmed = until.Trim();
        if (!GitCommitCursor().IsMatch(trimmed))
            throw new InvalidOperationException("Log cursor must be a Git commit object name.");

        return trimmed;
    }

    private static string NormalizeSeparators(string path)
        => OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;

    private static string NullDevicePath()
        => OperatingSystem.IsWindows() ? "NUL" : "/dev/null";

    private static string NormalizeCommitMessage(string message)
    {
        var trimmed = message.Trim();
        if (trimmed.Length == 0)
            throw new InvalidOperationException("Commit message is required.");

        if (trimmed.Length > 4096 || trimmed.Contains('\0'))
            throw new InvalidOperationException("Commit message must be plain text of at most 4096 characters.");

        return trimmed;
    }

    private static async Task<string> NormalizeBranchNameAsync(
        string repoRoot,
        string? name,
        CancellationToken cancellationToken)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            throw new InvalidOperationException("Branch is required.");

        if (trimmed.Length > 255
            || trimmed.Contains('\0')
            || trimmed.Contains('\r')
            || trimmed.Contains('\n'))
        {
            throw new InvalidOperationException("Branch must be a valid Git branch name.");
        }

        var result = await RunGitCoreAsync(repoRoot, ["check-ref-format", "--branch", trimmed], cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("Branch must be a valid Git branch name.");

        return trimmed;
    }

    private async Task<bool> CanMutatePathAsync(
        string repoRoot,
        string file,
        GitChangeStatus status,
        bool requireHeadForMissing,
        CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(Path.Join(Path.GetFullPath(repoRoot), file));
        if (File.Exists(fullPath))
            return true;

        if (status == GitChangeStatus.Untracked)
            return false;

        var inHead = await HeadContainsAsync(repoRoot, file, cancellationToken);
        return requireHeadForMissing ? inHead : inHead || status is GitChangeStatus.Deleted or GitChangeStatus.Added;
    }

    private async Task<bool> HeadContainsAsync(string repoRoot, string file, CancellationToken cancellationToken)
    {
        var result = await RunGitCoreAsync(repoRoot, ["cat-file", "-e", $"HEAD:{file}"], cancellationToken);
        return result.ExitCode == 0;
    }

    private static IEnumerable<GitChangeEntry> ParsePorcelainStatus(string output)
    {
        var records = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < records.Length; index++)
        {
            var record = records[index];
            if (record.Length < 4)
                continue;

            var code = record[..2];
            var path = record[3..];
            var isRename = code[0] is 'R' or 'C' || code[1] is 'R' or 'C';
            if (isRename && index + 1 < records.Length)
                index++;

            if (path.Length > 0)
                yield return new GitChangeEntry(NormalizeSeparators(path), MapStatus(code));
        }
    }

    private static GitChangeStatus MapStatus(string code) => code switch
    {
        "??" => GitChangeStatus.Untracked,
        "UU" or "AA" or "DD" or "AU" or "UA" or "DU" or "UD" => GitChangeStatus.Conflicted,
        _ when code[0] is 'R' || code[1] is 'R' => GitChangeStatus.Renamed,
        _ when code[0] is 'A' || code[1] is 'A' || code[0] is 'C' || code[1] is 'C' => GitChangeStatus.Added,
        _ when code[0] is 'D' || code[1] is 'D' => GitChangeStatus.Deleted,
        _ => GitChangeStatus.Modified
    };

    private static string NormalizeRepoRelativePath(string repoRoot, string path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || Path.IsPathRooted(path)
            || path.StartsWith(":(", StringComparison.Ordinal)
            || path.StartsWith('-')
            || path.Contains('\0')
            || path.Contains('\r')
            || path.Contains('\n'))
        {
            throw new InvalidOperationException($"Git file path '{path}' must be a literal path under the repository root.");
        }

        var normalizedRoot = Path.GetFullPath(repoRoot);
        var fullPath = Path.GetFullPath(Path.Join(normalizedRoot, path));
        var relative = Path.GetRelativePath(normalizedRoot, fullPath);
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            throw new InvalidOperationException($"Git file path '{path}' must stay under the repository root.");

        var normalized = NormalizeSeparators(relative);
        if (!GitPathArgument().IsMatch(normalized))
            throw new InvalidOperationException($"Git file path '{path}' must be a safe repository-relative path.");

        return normalized;
    }

    private async Task<(string? Upstream, int Ahead, int Behind)> ReadUpstreamAsync(
        string repoRoot,
        CancellationToken cancellationToken)
    {
        var upstreamResult = await RunGitCoreAsync(repoRoot, ["rev-parse", "--abbrev-ref", "@{upstream}"], cancellationToken);
        if (upstreamResult.ExitCode != 0)
            return (null, 0, 0);

        var upstream = upstreamResult.Stdout.TrimEnd();
        var countResult = await RunGitCoreAsync(
            repoRoot,
            ["rev-list", "--left-right", "--count", "HEAD...@{upstream}"],
            cancellationToken);
        if (countResult.ExitCode != 0)
            return (upstream, 0, 0);

        var parts = countResult.Stdout.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2
            || !int.TryParse(parts[0], out var ahead)
            || !int.TryParse(parts[1], out var behind))
        {
            return (upstream, 0, 0);
        }

        return (upstream, ahead, behind);
    }

    private static List<GitRemoteBranch> ParseRemoteBranches(string listed)
        => ParseLines(listed)
            .Where(line => !line.EndsWith("/HEAD", StringComparison.Ordinal)
                           && !string.Equals(line, "HEAD", StringComparison.Ordinal))
            .Select(line => (Line: line, Separator: line.IndexOf('/')))
            .Where(item => item.Separator > 0 && item.Separator < item.Line.Length - 1)
            .Select(item => new GitRemoteBranch(item.Line[..item.Separator], item.Line[(item.Separator + 1)..]))
            .DistinctBy(branch => $"{branch.Remote}/{branch.Name}", StringComparer.Ordinal)
            .OrderBy(branch => branch.Remote, StringComparer.OrdinalIgnoreCase)
            .ThenBy(branch => branch.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static List<GitRemoteBranch> MatchRemoteBranches(string requested, IReadOnlyList<GitRemoteBranch> remotes)
    {
        var exact = remotes.Where(branch => string.Equals(branch.Name, requested, StringComparison.Ordinal)).ToList();
        if (exact.Count > 0)
            return exact;

        var separator = requested.IndexOf('/');
        if (separator <= 0 || separator == requested.Length - 1)
            return [];

        var remote = requested[..separator];
        var name = requested[(separator + 1)..];
        return remotes
            .Where(branch =>
                string.Equals(branch.Remote, remote, StringComparison.Ordinal)
                && string.Equals(branch.Name, name, StringComparison.Ordinal))
            .ToList();
    }

    private static string? RemoteNameFromUpstream(string? upstream)
    {
        if (string.IsNullOrWhiteSpace(upstream))
            return null;

        var separator = upstream.IndexOf('/');
        return separator <= 0 ? null : upstream[..separator];
    }

    private static string NormalizeRemoteName(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.Length > 255 || trimmed.StartsWith('-') || !RemoteNameArgument().IsMatch(trimmed))
            throw new InvalidOperationException("Remote must be a valid Git remote name.");

        return trimmed;
    }

    private static IReadOnlyList<string> ParseLines(string output)
        => output.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IReadOnlyList<GitLogCommit> ParseLog(string output)
    {
        var commits = new List<GitLogCommit>();
        foreach (var line in ParseLines(output))
        {
            var fields = line.Split('\u001f');
            if (fields.Length < 7)
                continue;

            var parents = fields[2]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var refs = fields[6]
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(NormalizeLogRef)
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            commits.Add(new GitLogCommit(
                fields[0],
                fields[1],
                parents,
                fields[3],
                fields[4],
                fields[5],
                refs));
        }

        return commits;
    }

    private static string NormalizeLogRef(string raw)
    {
        var value = raw.Trim();
        if (value.StartsWith("HEAD -> ", StringComparison.Ordinal))
            value = value["HEAD -> ".Length..];
        else if (string.Equals(value, "HEAD", StringComparison.Ordinal))
            return "HEAD";

        if (value.StartsWith("tag: ", StringComparison.Ordinal))
            value = value["tag: ".Length..];
        if (value.StartsWith("refs/heads/", StringComparison.Ordinal))
            return value["refs/heads/".Length..];
        if (value.StartsWith("refs/remotes/", StringComparison.Ordinal))
            return value["refs/remotes/".Length..];
        if (value.StartsWith("refs/tags/", StringComparison.Ordinal))
            return value["refs/tags/".Length..];
        return value;
    }

    public async Task<string?> CommitAllToBranchAsync(
        string worktreePath,
        string branch,
        string message,
        GitIdentity author,
        CancellationToken cancellationToken = default)
    {
        var commitMessage = NormalizeCommitMessage(message);
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        await RunGitAsync(repoRoot, ["check-ref-format", "--branch", branch], cancellationToken);
        // Nothing changed means nothing to commit, and the checkout stays where it was.
        var pending = await RunGitAsync(repoRoot, ["status", "--porcelain", "--untracked-files=all"], cancellationToken);
        if (pending.Length == 0)
            return null;
        var current = await RunGitAsync(repoRoot, ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken);
        if (!string.Equals(current, branch, StringComparison.Ordinal))
        {
            var exists = await RunGitCoreAsync(repoRoot, ["rev-parse", "--verify", "--quiet", $"refs/heads/{branch}"], cancellationToken);
            // Uncommitted work travels with a switch, so the author's changes land on the task branch.
            await RunGitAsync(repoRoot, exists.ExitCode == 0 ? ["switch", "--", branch] : ["switch", "-c", branch], cancellationToken);
        }

        await RunGitAsync(repoRoot, ["add", "--all"], cancellationToken);
        var staged = await RunGitCoreAsync(repoRoot, ["diff", "--cached", "--quiet"], cancellationToken);
        if (staged.ExitCode == 0)
            return null;

        var identity = new Dictionary<string, string>
        {
            ["GIT_AUTHOR_NAME"] = author.Name,
            ["GIT_AUTHOR_EMAIL"] = author.Email,
            ["GIT_COMMITTER_NAME"] = author.Name,
            ["GIT_COMMITTER_EMAIL"] = author.Email
        };
        var committed = await RunGitCoreAsync(repoRoot, ["commit", "--no-verify", "--message", commitMessage], cancellationToken, environment: identity);
        if (committed.ExitCode != 0)
            throw new InvalidOperationException(MapGitError("commit", committed.Stderr));
        return await RunGitAsync(repoRoot, ["rev-parse", "HEAD"], cancellationToken);
    }

    public async Task<string> GetRangeDiffAsync(string worktreePath, string baseRef, string head, CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        await RunGitAsync(repoRoot, ["rev-parse", "--verify", "--quiet", "--end-of-options", baseRef], cancellationToken);
        await RunGitAsync(repoRoot, ["rev-parse", "--verify", "--quiet", "--end-of-options", head], cancellationToken);
        return await RunGitAsync(repoRoot, ["diff", "--no-color", "--no-ext-diff", $"{baseRef}...{head}", "--"], cancellationToken, trimOutput: false);
    }

    public async Task<string?> ResolveCommitAsync(string worktreePath, string reference, CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        var (exitCode, stdout, _) = await RunGitCoreAsync(repoRoot, ["rev-parse", "--verify", "--quiet", "--end-of-options", $"{reference}^{{commit}}"], cancellationToken);
        return exitCode == 0 && stdout.Trim() is { Length: > 0 } commit ? commit : null;
    }

    public async Task<string?> ReadCommittedFileAsync(string worktreePath, string relativePath, CancellationToken cancellationToken = default)
    {
        var normalized = relativePath.Replace('\\', '/');
        if (normalized.Length == 0
            || normalized.StartsWith('/')
            || normalized.Contains(':', StringComparison.Ordinal)
            || normalized.Split('/').Any(part => part is ".." or ""))
            throw new InvalidOperationException($"'{relativePath}' is not a path inside the workspace.");
        var (exitCode, stdout, _) = await RunGitCoreAsync(worktreePath, ["cat-file", "blob", $"HEAD:./{normalized}"], cancellationToken);
        return exitCode == 0 ? stdout : null;
    }

    public async Task ResetToRemoteBranchAsync(string worktreePath, string branch, CancellationToken cancellationToken = default)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        await RunGitAsync(repoRoot, ["check-ref-format", "--branch", branch], cancellationToken);
        await RunGitAsync(repoRoot, ["switch", "--discard-changes", "-C", branch, $"refs/remotes/origin/{branch}"], cancellationToken);
    }

    private async Task RunRemoteAsync(
        string worktreePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var repoRoot = await RunGitAsync(worktreePath, ["rev-parse", "--show-toplevel"], cancellationToken);
        await RunGitAsync(repoRoot, arguments, cancellationToken, disablePrompt: true);
    }

    private static string MapGitError(string operation, string stderr)
    {
        var message = stderr.Trim();
        if (message.Contains("Please tell me who you are", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Author identity unknown", StringComparison.OrdinalIgnoreCase)
            || message.Contains("unable to auto-detect email address", StringComparison.OrdinalIgnoreCase)
            || message.Contains("user.useConfigOnly", StringComparison.OrdinalIgnoreCase))
            return "Git user.name and user.email must be configured for this repository before committing.";

        if (message.Contains("gpg failed to sign", StringComparison.OrdinalIgnoreCase))
            return "Git could not sign the commit. Configure signing for the Agent-Up Server process, or disable commit.gpgsign in this repository.";

        if (message.Contains("cannot do a partial commit during a merge", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Committing is not possible because you have unmerged files", StringComparison.OrdinalIgnoreCase)
            || message.Contains("unmerged files", StringComparison.OrdinalIgnoreCase))
            return "Finish or abort the in-progress merge before committing selected files.";

        if (message.Contains("would be overwritten by checkout", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Please commit your changes or stash them", StringComparison.OrdinalIgnoreCase)
            || message.Contains("local changes to the following files would be overwritten", StringComparison.OrdinalIgnoreCase))
            return "Switch refused because the worktree has conflicting local changes.";

        if (message.Contains("stale info", StringComparison.OrdinalIgnoreCase))
            return "Force-with-lease failed because the remote branch moved.";

        if (message.Contains("Authentication", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
            || message.Contains("could not read Username", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Could not read from remote repository", StringComparison.OrdinalIgnoreCase)
            || message.Contains("could not read from remote repository", StringComparison.OrdinalIgnoreCase))
            return $"Git {operation} could not authenticate to the remote.";

        if (message.Contains("no upstream", StringComparison.OrdinalIgnoreCase)
            || message.Contains("no tracking information", StringComparison.OrdinalIgnoreCase)
            || message.Contains("has no upstream branch", StringComparison.OrdinalIgnoreCase)
            || message.Contains("No configured push destination", StringComparison.OrdinalIgnoreCase)
            || message.Contains("no configured push destination", StringComparison.OrdinalIgnoreCase))
            return "This branch has no upstream. Push with setUpstream to create one.";

        if (string.Equals(operation, "pull", StringComparison.Ordinal)
            && (message.Contains("Not possible to fast-forward", StringComparison.OrdinalIgnoreCase)
                || message.Contains("cannot fast-forward", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Need to specify how to reconcile divergent branches", StringComparison.OrdinalIgnoreCase)))
            return "Pull could not fast-forward because the branches have diverged.";

        if (message.Contains("non-fast-forward", StringComparison.OrdinalIgnoreCase)
            || message.Contains("failed to push some refs", StringComparison.OrdinalIgnoreCase))
            return "The remote rejected a non-fast-forward update.";

        var firstLine = message
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? string.Empty;
        if (firstLine.StartsWith("fatal: ", StringComparison.OrdinalIgnoreCase))
            firstLine = firstLine["fatal: ".Length..];
        if (firstLine.StartsWith("error: ", StringComparison.OrdinalIgnoreCase))
            firstLine = firstLine["error: ".Length..];

        return firstLine.Length is > 0 and < 240
            ? $"Git operation '{operation}' failed: {firstLine}"
            : $"Git operation '{operation}' failed.";
    }

    private static List<string> Concat(string first, params object[] rest)
    {
        var arguments = new List<string> { first };
        foreach (var item in rest)
        {
            if (item is string value)
                arguments.Add(value);
            else if (item is IEnumerable<string> values)
                arguments.AddRange(values);
        }

        return arguments;
    }

    private static async Task<string> RunGitAsync(
        string worktreePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        int[]? allowedExitCodes = null,
        bool trimOutput = true,
        bool disablePrompt = false)
    {
        var allowed = allowedExitCodes ?? [0];
        var result = await RunGitCoreAsync(worktreePath, arguments, cancellationToken, disablePrompt);
        if (!allowed.Contains(result.ExitCode))
            throw new InvalidOperationException(MapGitError(arguments[0], result.Stderr));

        return trimOutput ? result.Stdout.TrimEnd() : result.Stdout;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunGitCoreAsync(
        string worktreePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        bool disablePrompt = false,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var safeWorktreePath = NormalizeWorktreePath(worktreePath);
        ValidateGitArguments(arguments);

        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        SanitizeGitEnvironment(psi.Environment);
        if (disablePrompt)
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var (key, value) in environment ?? new Dictionary<string, string>())
            psi.Environment[key] = value;
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(safeWorktreePath);
        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);

        Process process;
        try
        {
            process = Process.Start(psi)
                ?? throw new InvalidOperationException("Git is not available on this Server host.");
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException("Git is not available on this Server host.", ex);
        }

        using (process)
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            string stdout;
            string stderr;
            try
            {
                await process.WaitForExitAsync(cancellationToken);
                stdout = await stdoutTask;
                stderr = await stderrTask;
            }
            catch (OperationCanceledException)
            {
                await KillProcessAfterCancellationAsync(process);
                throw;
            }

            return new(process.ExitCode, stdout, stderr);
        }
    }

    private static void SanitizeGitEnvironment(IDictionary<string, string?> environment)
    {
        foreach (var key in new[]
        {
            "GIT_DIR",
            "GIT_WORK_TREE",
            "GIT_INDEX_FILE",
            "GIT_OBJECT_DIRECTORY",
            "GIT_ALTERNATE_OBJECT_DIRECTORIES"
        })
            environment.Remove(key);
    }

    private static async Task KillProcessAfterCancellationAsync(Process process)
    {
        if (process.HasExited)
            return;

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            return;
        }
        catch (Win32Exception)
        {
            return;
        }

        await process.WaitForExitAsync(CancellationToken.None);
    }

    private static string NormalizeWorktreePath(string worktreePath)
    {
        if (string.IsNullOrWhiteSpace(worktreePath)
            || worktreePath.Contains('\0')
            || worktreePath.Contains('\r')
            || worktreePath.Contains('\n')
            || worktreePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            throw new InvalidOperationException("Git worktree path must be an existing local directory.");
        }

        var fullPath = Path.GetFullPath(worktreePath);
        if (!Directory.Exists(fullPath))
            throw new InvalidOperationException("Git worktree path must be an existing local directory.");

        return fullPath;
    }

    private static void ValidateGitArguments(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0)
            throw new InvalidOperationException("Git command must include an allowlisted operation.");

        var operation = arguments[0];
        if (!AllowedGitOperation().IsMatch(operation))
            throw new InvalidOperationException($"Git operation '{operation}' is not allowed.");

        if (arguments.Any(argument => argument.Contains('\0')))
            throw new InvalidOperationException("Git arguments must be literal values.");
    }

    [GeneratedRegex("^(rev-parse|status|diff|add|commit|cat-file|restore|clean|branch|switch|check-ref-format|fetch|pull|push|log|rev-list)$")]
    private static partial Regex AllowedGitOperation();

    [GeneratedRegex(@"^[^\u0000-\u001F\u007F]+$")]
    private static partial Regex GitPathArgument();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex RemoteNameArgument();

    [GeneratedRegex("^[0-9a-fA-F]{7,40}$")]
    private static partial Regex GitCommitCursor();
}
