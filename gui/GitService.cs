using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace GitHubSyncMonitor;

public sealed class GitCommandResult
{
    public int ExitCode { get; init; }
    public string StdOut { get; init; } = string.Empty;
    public string StdErr { get; init; } = string.Empty;
    public bool Success => ExitCode == 0;
}

public sealed class RepoFileEntry
{
    public required string Status { get; init; }
    public required string RelativePath { get; init; }

    public string StatusDescription => Status switch
    {
        "M" => "Modified — file has changes compared to the last commit.",
        "MM" => "Modified (staged & unstaged) — file has both staged and further unstaged changes.",
        "A" => "Added — new file staged for the next commit.",
        "AM" => "Added & Modified — new file staged, with additional unstaged edits.",
        "D" => "Deleted — file has been removed from disk or staged for deletion.",
        "R" => "Renamed — file has been moved or renamed.",
        "C" => "Copied — file is a copy of another tracked file.",
        "U" => "Unmerged — file has a merge conflict that needs resolving.",
        "??" => "Untracked — new file not yet tracked by Git.",
        "!" => "Ignored — file matches a .gitignore rule.",
        _ => $"Git status code: {Status}"
    };
}

public sealed class AppConfig
{
    public string RootPath { get; set; } = string.Empty;
    public List<string> IgnoredPaths { get; set; } = [];
}

public static class GitService
{
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".venv", "venv", "env", "bin", "obj",
        "dist", "build", "target", ".vs", ".idea", "packages",
        "__pycache__", ".next", ".nuxt"
    };

    public static string GetConfigPath()
    {
        // Prefer config.json next to the exe, or in parent folder if running from gui/bin
        var localConfig = Path.Combine(AppContext.BaseDirectory, "config.json");
        if (File.Exists(localConfig))
        {
            return localConfig;
        }

        var parentDir = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))?.FullName;
        if (!string.IsNullOrEmpty(parentDir))
        {
            var parentConfig = Path.Combine(parentDir, "config.json");
            if (File.Exists(parentConfig))
            {
                return parentConfig;
            }
        }

        return localConfig;
    }

    public static AppConfig LoadConfig()
    {
        var defaultRoot = Directory.Exists(@"S:\Projects")
            ? @"S:\Projects"
            : (Directory.Exists(@"C:\Projects")
                ? @"C:\Projects"
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        try
        {
            var configPath = GetConfigPath();
            if (File.Exists(configPath))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(configPath));
                if (cfg is not null)
                {
                    if (string.IsNullOrWhiteSpace(cfg.RootPath) || !Directory.Exists(cfg.RootPath))
                    {
                        cfg.RootPath = defaultRoot;
                    }
                    cfg.IgnoredPaths ??= [];
                    return cfg;
                }
            }
        }
        catch
        {
            // Fall back to default
        }

        return new AppConfig { RootPath = defaultRoot };
    }

    public static void SaveConfig(AppConfig config)
    {
        var configPath = GetConfigPath();
        var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(configPath, json);
    }

    public static string LoadRootPath() => LoadConfig().RootPath;

    public static void SaveRootPath(string rootPath)
    {
        var cfg = LoadConfig();
        cfg.RootPath = rootPath;
        SaveConfig(cfg);
    }

    public static void SetIgnored(string relativePath, bool ignored)
    {
        var cfg = LoadConfig();
        cfg.IgnoredPaths.RemoveAll(p => p.Equals(relativePath, StringComparison.OrdinalIgnoreCase));
        if (ignored)
        {
            cfg.IgnoredPaths.Add(relativePath);
            cfg.IgnoredPaths.Sort(StringComparer.OrdinalIgnoreCase);
        }
        SaveConfig(cfg);
    }

    public static List<string> FindGitRepositories(string rootPath)
    {
        var repos = new List<string>();
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return repos;
        }

        var stack = new Stack<string>();
        stack.Push(rootPath);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            var gitPath = Path.Combine(current, ".git");
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
            {
                repos.Add(current);
                continue;
            }

            try
            {
                foreach (var dir in Directory.EnumerateDirectories(current))
                {
                    var name = Path.GetFileName(dir);
                    if (!SkipDirs.Contains(name) && !name.StartsWith('.'))
                    {
                        stack.Push(dir);
                    }
                }
            }
            catch
            {
                // Skip unreadable directories
            }
        }

        repos.Sort(StringComparer.OrdinalIgnoreCase);
        return repos;
    }

    public static async Task<List<RepoStatus>> CheckRepositoriesAsync(
        string rootPath,
        bool doFetch,
        IProgress<(int done, int total)>? progress = null,
        CancellationToken ct = default)
    {
        var ignoredSet = new HashSet<string>(LoadConfig().IgnoredPaths, StringComparer.OrdinalIgnoreCase);
        var repoPaths = await Task.Run(() => FindGitRepositories(rootPath), ct);
        var nonGitBaseDirs = await Task.Run(() => FindNonGitBaseFolders(rootPath, repoPaths), ct);

        if (repoPaths.Count == 0 && nonGitBaseDirs.Count == 0)
        {
            return [];
        }

        var activeRepoPaths = repoPaths
            .Where(rp => !ignoredSet.Contains(Path.GetRelativePath(rootPath, rp)))
            .ToList();

        var results = new RepoStatus[activeRepoPaths.Count];
        using var gate = new SemaphoreSlim(8);
        int done = 0;

        var tasks = activeRepoPaths.Select(async (repoPath, idx) =>
        {
            await gate.WaitAsync(ct);
            try
            {
                results[idx] = await InspectRepoAsync(repoPath, rootPath, doFetch, ct);
            }
            finally
            {
                var completed = Interlocked.Increment(ref done);
                progress?.Report((completed, activeRepoPaths.Count));
                gate.Release();
            }
        }).ToArray();

        await Task.WhenAll(tasks);

        var combined = new List<RepoStatus>(results.Length + nonGitBaseDirs.Count + ignoredSet.Count);
        combined.AddRange(results);

        foreach (var rp in repoPaths)
        {
            var rel = Path.GetRelativePath(rootPath, rp);
            if (ignoredSet.Contains(rel))
            {
                combined.Add(CreateIgnoredStatus(rp, rel));
            }
        }

        foreach (var dir in nonGitBaseDirs)
        {
            var rel = Path.GetRelativePath(rootPath, dir);
            combined.Add(ignoredSet.Contains(rel)
                ? CreateIgnoredStatus(dir, rel)
                : new RepoStatus
                {
                    Name = Path.GetFileName(dir),
                    FullPath = dir,
                    RelativePath = rel,
                    Branch = "-",
                    State = SyncState.NoGit,
                    StatusText = "No Git Repo",
                    HasRemote = false,
                    HasUpstream = false
                });
        }

        return combined
            .OrderByDescending(r => r.NeedsAttention)
            .ThenBy(r => r.IsIgnored)
            .ThenBy(r => r.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static RepoStatus CreateIgnoredStatus(string fullPath, string relativePath) => new()
    {
        Name = Path.GetFileName(fullPath),
        FullPath = fullPath,
        RelativePath = relativePath,
        Branch = "-",
        State = SyncState.Ignored,
        StatusText = "Ignored",
        HasRemote = false,
        HasUpstream = false
    };

    public static List<string> FindNonGitBaseFolders(string rootPath, List<string> repoPaths)
    {
        var nonGit = new List<string>();
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return nonGit;
        }

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(rootPath))
            {
                var name = Path.GetFileName(dir);
                if (SkipDirs.Contains(name) || name.StartsWith('.'))
                {
                    continue;
                }

                var prefix = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var hasRepoInside = repoPaths.Any(rp =>
                    rp.Equals(dir, StringComparison.OrdinalIgnoreCase) ||
                    rp.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

                if (!hasRepoInside)
                {
                    nonGit.Add(dir);
                }
            }
        }
        catch
        {
            // Skip unreadable directories
        }

        nonGit.Sort(StringComparer.OrdinalIgnoreCase);
        return nonGit;
    }

    private static async Task<RepoStatus> InspectRepoAsync(string repoPath, string rootPath, bool doFetch, CancellationToken ct)
    {
        var relPath = Path.GetRelativePath(rootPath, repoPath);
        var name = Path.GetFileName(repoPath);

        var branchRes = await RunGitAsync(repoPath, "rev-parse --abbrev-ref HEAD", ct);
        var branch = branchRes.Success && !string.IsNullOrWhiteSpace(branchRes.StdOut)
            ? branchRes.StdOut.Trim()
            : "(unknown)";

        var remoteRes = await RunGitAsync(repoPath, "remote get-url origin", ct);
        var remoteUrl = remoteRes.Success ? remoteRes.StdOut.Trim() : string.Empty;
        var hasRemote = !string.IsNullOrWhiteSpace(remoteUrl);

        var fetchFailed = false;
        if (doFetch && hasRemote)
        {
            var fetchRes = await RunGitAsync(repoPath, "fetch --quiet", ct);
            fetchFailed = !fetchRes.Success;
        }

        var statusRes = await RunGitAsync(repoPath, "status --porcelain", ct);
        var dirtyCount = statusRes.StdOut
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Count(line => !string.IsNullOrWhiteSpace(line));

        int ahead = 0, behind = 0;
        bool hasUpstream = false;
        var revRes = await RunGitAsync(repoPath, "rev-list --left-right --count HEAD...@{u}", ct);
        if (revRes.Success && !string.IsNullOrWhiteSpace(revRes.StdOut))
        {
            hasUpstream = true;
            var parts = revRes.StdOut.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b))
            {
                ahead = a;
                behind = b;
            }
        }

        SyncState state;
        string statusText;

        if (!hasRemote)
        {
            state = SyncState.NoRemote;
            statusText = dirtyCount > 0 ? "No Remote (Dirty)" : "No Remote";
        }
        else if (!hasUpstream)
        {
            state = SyncState.NoUpstream;
            statusText = dirtyCount > 0 ? "No Upstream (Dirty)" : "No Upstream";
        }
        else if (ahead > 0 && behind > 0)
        {
            state = SyncState.Diverged;
            statusText = dirtyCount > 0 ? "Diverged + Dirty" : "Diverged";
        }
        else if (dirtyCount > 0 && ahead > 0)
        {
            state = SyncState.Uncommitted;
            statusText = "Dirty + Ahead";
        }
        else if (dirtyCount > 0 && behind > 0)
        {
            state = SyncState.Uncommitted;
            statusText = "Dirty + Behind";
        }
        else if (dirtyCount > 0)
        {
            state = SyncState.Uncommitted;
            statusText = "Uncommitted";
        }
        else if (ahead > 0)
        {
            state = SyncState.Ahead;
            statusText = "Ahead (Push)";
        }
        else if (behind > 0)
        {
            state = SyncState.Behind;
            statusText = "Behind (Pull)";
        }
        else
        {
            state = SyncState.Synced;
            statusText = "Synced";
        }

        if (fetchFailed)
        {
            statusText += " [Fetch Err]";
            if (state == SyncState.Synced)
            {
                state = SyncState.Error;
            }
        }

        return new RepoStatus
        {
            Name = name,
            FullPath = repoPath,
            RelativePath = relPath,
            Branch = branch,
            RemoteUrl = remoteUrl,
            State = state,
            StatusText = statusText,
            DirtyCount = dirtyCount,
            AheadCount = ahead,
            BehindCount = behind,
            HasRemote = hasRemote,
            HasUpstream = hasUpstream,
            FetchFailed = fetchFailed
        };
    }

    public static async Task<GitCommandResult> CommitAndPushAsync(RepoStatus repo, string message)
    {
        var addRes = await RunGitAsync(repo.FullPath, "add -A");
        if (!addRes.Success) return addRes;

        var escaped = message.Replace("\"", "\\\"");
        var commitRes = await RunGitAsync(repo.FullPath, $"commit -m \"{escaped}\"");
        if (!commitRes.Success) return commitRes;

        return await PushAsync(repo);
    }

    public static Task<GitCommandResult> PushAsync(RepoStatus repo)
    {
        var args = repo.HasUpstream ? "push" : $"push -u origin {repo.Branch}";
        return RunGitAsync(repo.FullPath, args);
    }

    public static Task<GitCommandResult> PullAsync(RepoStatus repo)
    {
        return RunGitAsync(repo.FullPath, "pull");
    }

    public static Task<GitCommandResult> GetStatusDetailsAsync(RepoStatus repo)
    {
        return RunGitAsync(repo.FullPath, "status -s -b");
    }

    public static async Task<GitCommandResult> PublishToGitHubAsync(
        RepoStatus repo,
        string repoName,
        bool isPrivate,
        string commitMessage)
    {
        if (repo.State == SyncState.NoGit)
        {
            var initRes = await RunGitAsync(repo.FullPath, "init");
            if (!initRes.Success) return initRes;

            var branchRes = await RunGitAsync(repo.FullPath, "branch -M main");
            if (!branchRes.Success) return branchRes;
        }

        // Ensure at least one commit exists (and commit any pending changes)
        var headRes = await RunGitAsync(repo.FullPath, "rev-parse --verify HEAD");
        var statusRes = await RunGitAsync(repo.FullPath, "status --porcelain");
        var hasChanges = !string.IsNullOrWhiteSpace(statusRes.StdOut);

        if (!headRes.Success || hasChanges)
        {
            var addRes = await RunGitAsync(repo.FullPath, "add -A");
            if (!addRes.Success) return addRes;

            var escaped = commitMessage.Replace("\"", "\\\"");
            var commitArgs = !headRes.Success && !hasChanges
                ? $"commit --allow-empty -m \"{escaped}\""
                : $"commit -m \"{escaped}\"";

            var commitRes = await RunGitAsync(repo.FullPath, commitArgs);
            if (!commitRes.Success) return commitRes;
        }

        var visibilityFlag = isPrivate ? "--private" : "--public";
        var safeName = repoName.Replace("\"", "\\\"");
        return await RunProcessAsync(
            "gh",
            repo.FullPath,
            $"repo create \"{safeName}\" {visibilityFlag} --source=. --remote=origin --push");
    }

    public static async Task<GitCommandResult> RunRepomixAsync(RepoStatus repo, string style, string? remoteUrl = null, CancellationToken ct = default)
    {
        var styleArg = $"--style {style}";
        string fileName = "cmd.exe";
        string arguments;

        if (!string.IsNullOrWhiteSpace(remoteUrl))
        {
            arguments = $"/c npx --yes repomix@latest --remote \"{remoteUrl}\" {styleArg} --remote-trust-config";
        }
        else
        {
            arguments = $"/c npx --yes repomix@latest {styleArg}";
        }

        return await RunProcessAsync(fileName, repo.FullPath, arguments, ct);
    }

    public static Task<GitCommandResult> CloneRepositoryAsync(string rootPath, string repoUrl, string folderName, CancellationToken ct = default)
    {
        var targetPath = Path.Combine(rootPath, folderName);
        return RunGitAsync(rootPath, $"clone \"{repoUrl}\" \"{targetPath}\"", ct);
    }

    public static async Task<List<RepoFileEntry>> GetRepoFilesStatusAsync(RepoStatus repo, CancellationToken ct = default)
    {
        var res = await RunGitAsync(repo.FullPath, "status --porcelain -u", ct);
        var entries = new List<RepoFileEntry>();
        if (!res.Success) return entries;

        foreach (var rawLine in res.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawLine.Length < 4) continue;
            var status = rawLine[..2].Trim();
            var pathPart = rawLine[3..].Trim();
            // Handle renames like "old -> new"
            var arrowIdx = pathPart.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrowIdx >= 0)
            {
                pathPart = pathPart[(arrowIdx + 4)..];
            }
            pathPart = pathPart.Trim('"');
            entries.Add(new RepoFileEntry { Status = string.IsNullOrEmpty(status) ? "??" : status, RelativePath = pathPart });
        }

        return entries;
    }

    public static async Task<GitCommandResult> AddToGitIgnoreAsync(RepoStatus repo, string relativePath)
    {
        try
        {
            var normalized = relativePath.Replace('\\', '/').Trim().TrimStart('/');
            if (string.IsNullOrEmpty(normalized))
            {
                return new GitCommandResult { ExitCode = -1, StdErr = "Invalid relative path." };
            }

            var gitIgnorePath = Path.Combine(repo.FullPath, ".gitignore");
            var lines = File.Exists(gitIgnorePath)
                ? (await File.ReadAllLinesAsync(gitIgnorePath)).ToList()
                : new List<string>();

            if (lines.Any(l => string.Equals(l.Trim(), normalized, StringComparison.OrdinalIgnoreCase)))
            {
                return new GitCommandResult { ExitCode = 0, StdOut = $"'{normalized}' is already in .gitignore." };
            }

            lines.Add(normalized);
            await File.WriteAllLinesAsync(gitIgnorePath, lines);
            return new GitCommandResult { ExitCode = 0, StdOut = $"Added '{normalized}' to .gitignore." };
        }
        catch (Exception ex)
        {
            return new GitCommandResult { ExitCode = -1, StdErr = ex.Message };
        }
    }

    public static Task<GitCommandResult> UntrackFileAsync(RepoStatus repo, string relativePath, CancellationToken ct = default)
        => RunGitAsync(repo.FullPath, $"rm --cached -- \"{relativePath.Replace('\\', '/')}\"", ct);

    public static Task<GitCommandResult> StageFileAsync(RepoStatus repo, string relativePath, CancellationToken ct = default)
        => RunGitAsync(repo.FullPath, $"add -- \"{relativePath.Replace('\\', '/')}\"", ct);

    public static Task<GitCommandResult> UnstageFileAsync(RepoStatus repo, string relativePath, CancellationToken ct = default)
        => RunGitAsync(repo.FullPath, $"restore --staged -- \"{relativePath.Replace('\\', '/')}\"", ct);

    public static Task<GitCommandResult> DiscardFileChangesAsync(RepoStatus repo, string relativePath, CancellationToken ct = default)
        => RunGitAsync(repo.FullPath, $"checkout -- \"{relativePath.Replace('\\', '/')}\"", ct);

    public static Task<GitCommandResult> RunGitAsync(string workingDirectory, string arguments, CancellationToken ct = default)
        => RunProcessAsync("git", workingDirectory, arguments, ct);

    public static async Task<GitCommandResult> RunProcessAsync(string fileName, string workingDirectory, string arguments, CancellationToken ct = default)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    WorkingDirectory = workingDirectory,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var stdOutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stdErrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);

            return new GitCommandResult
            {
                ExitCode = process.ExitCode,
                StdOut = await stdOutTask,
                StdErr = await stdErrTask
            };
        }
        catch (Exception ex)
        {
            return new GitCommandResult
            {
                ExitCode = -1,
                StdErr = ex.Message
            };
        }
    }
}
