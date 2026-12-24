using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace GitHubSyncMonitor;

public partial class MainWindow : Window
{
    private string _rootPath;
    private List<RepoStatus> _allRepos = [];
    private CancellationTokenSource? _scanCts;
    private bool _lastFetched = true;
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();
        _rootPath = GitService.LoadRootPath();
        EnsureValidRootPath();
        RootPathText.Text = _rootPath;
        Loaded += async (_, _) => await RefreshAsync(doFetch: true);
    }

    private bool EnsureValidRootPath()
    {
        if (string.IsNullOrWhiteSpace(_rootPath) || !Directory.Exists(_rootPath))
        {
            var result = System.Windows.MessageBox.Show(
                this,
                $"The configured Projects folder path does not exist:\n\n{_rootPath}\n\nWould you like to select a new Projects folder now?",
                "Invalid Projects Folder",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                var dialog = new OpenFolderDialog
                {
                    Title = "Select your development projects folder"
                };

                if (dialog.ShowDialog(this) == true)
                {
                    _rootPath = dialog.FolderName;
                    GitService.SaveRootPath(_rootPath);
                    RootPathText.Text = _rootPath;
                    return true;
                }
            }

            // Fallback if user cancels or declines dialog
            var fallback = Directory.Exists(@"C:\Projects")
                ? @"C:\Projects"
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _rootPath = fallback;
            GitService.SaveRootPath(_rootPath);
            RootPathText.Text = _rootPath;
            return false;
        }
        return true;
    }

    private async Task RefreshAsync(bool doFetch)
    {
        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        _lastFetched = doFetch;

        SetBusy(true, doFetch ? "Fetching from GitHub..." : "Scanning local repositories...");

        try
        {
            if (!Directory.Exists(_rootPath))
            {
                if (!EnsureValidRootPath())
                {
                    ScanStatusText.Text = "Invalid folder path";
                    return;
                }
            }

            var progress = new Progress<(int done, int total)>(p =>
            {
                ScanProgress.IsIndeterminate = false;
                ScanProgress.Maximum = p.total;
                ScanProgress.Value = p.done;
                ScanStatusText.Text = $"{(doFetch ? "Fetching" : "Checking")} {p.done}/{p.total}...";
            });

            _allRepos = await GitService.CheckRepositoriesAsync(_rootPath, doFetch, progress, ct);
            ApplyFilter();
            UpdateSummary();
            ScanStatusText.Text = $"Last checked {DateTime.Now:HH:mm:ss} ({(doFetch ? "fetched" : "local")})";
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer refresh
        }
        catch (Exception ex)
        {
            AppendLog($"Error scanning repositories: {ex.Message}");
            ScanStatusText.Text = "Scan failed";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy, string? statusText = null)
    {
        _isBusy = busy;
        CloneBtn.IsEnabled = !busy;
        OpenRepoBtn.IsEnabled = !busy && SelectedRepo?.HasRemote == true;
        FetchRefreshBtn.IsEnabled = !busy;
        LocalRefreshBtn.IsEnabled = !busy;
        ChangeFolderBtn.IsEnabled = true; // Always allow user to change folder even when busy/stuck
        RepoGrid.IsEnabled = !busy;
        ScanProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ScanProgress.IsIndeterminate = busy;
        if (!string.IsNullOrEmpty(statusText))
        {
            ScanStatusText.Text = statusText;
        }
        UpdateActionButtons();
    }

    private void UpdateSummary()
    {
        var active = _allRepos.Where(r => !r.IsIgnored).ToList();
        var ignoredCount = _allRepos.Count - active.Count;
        var synced = active.Count(r => !r.NeedsAttention);
        var attention = active.Count - synced;
        TotalCountText.Text = $"Total: {active.Count}";
        SyncedCountText.Text = $"Synced: {synced}";
        AttentionCountText.Text = $"Needs Attention: {attention}";
        ShowIgnoredCheck.Content = ignoredCount > 0 ? $"Ignored only ({ignoredCount})" : "Ignored only";
    }

    private void ApplyFilter()
    {
        var query = SearchBox.Text.Trim();
        var onlyAttention = OnlyAttentionCheck.IsChecked == true;
        var showIgnored = ShowIgnoredCheck.IsChecked == true;

        var filtered = _allRepos.Where(r =>
        {
            if (showIgnored)
            {
                if (!r.IsIgnored) return false;
            }
            else
            {
                if (r.IsIgnored) return false;
                if (onlyAttention && !r.NeedsAttention) return false;
            }
            if (!string.IsNullOrEmpty(query))
            {
                return r.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || r.Branch.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || r.StatusText.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }).ToList();

        RepoGrid.ItemsSource = filtered;
        UpdateActionButtons();
    }

    private RepoStatus? SelectedRepo => RepoGrid.SelectedItem as RepoStatus;

    private void UpdateActionButtons()
    {
        if (_isBusy)
        {
            RepomixBtn.IsEnabled = false;
            PublishBtn.IsEnabled = false;
            CommitPushBtn.IsEnabled = false;
            PushBtn.IsEnabled = false;
            PullBtn.IsEnabled = false;
            StatusBtn.IsEnabled = false;
            ManageFilesBtn.IsEnabled = false;
            ToggleIgnoreBtn.IsEnabled = false;
            OpenExplorerBtn.IsEnabled = false;
            OpenTerminalBtn.IsEnabled = false;
            return;
        }

        var repo = SelectedRepo;
        var hasSelection = repo is not null;

        RepomixBtn.IsEnabled = hasSelection && repo?.State is not (SyncState.NoGit or SyncState.Ignored);
        PublishBtn.IsEnabled = repo?.CanPublishToGitHub == true;
        CommitPushBtn.IsEnabled = repo?.CanCommitAndPush == true;
        PushBtn.IsEnabled = repo?.CanPush == true;
        PullBtn.IsEnabled = repo?.CanPull == true;
        StatusBtn.IsEnabled = hasSelection && repo?.State is not (SyncState.NoGit or SyncState.Ignored);
        ManageFilesBtn.IsEnabled = hasSelection && repo?.State is not (SyncState.NoGit or SyncState.Ignored);
        ToggleIgnoreBtn.IsEnabled = hasSelection;
        ToggleIgnoreBtn.Content = repo?.IsIgnored == true ? "Restore" : "Mark Unnecessary";
        OpenExplorerBtn.IsEnabled = hasSelection;
        OpenTerminalBtn.IsEnabled = hasSelection;
        OpenRepoBtn.IsEnabled = !_isBusy && repo?.HasRemote == true && !string.IsNullOrWhiteSpace(repo.RemoteUrl);
    }

    private void AppendLog(string text)
    {
        LogBox.Text = string.IsNullOrWhiteSpace(text) ? "(no output)" : text.Trim();
    }

    private async void FetchRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(doFetch: true);
    private async void LocalRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(doFetch: false);

    private void OpenRepo_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is not null && !string.IsNullOrWhiteSpace(repo.RemoteUrl))
        {
            var url = repo.RemoteUrl;
            if (url.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
            {
                // Convert git@github.com:user/repo.git to https://github.com/user/repo
                url = url.Replace(":", "/").Replace("git@", "https://");
            }
            if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            {
                url = url[..^4];
            }
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppendLog($"[Open Repo Error] Could not open browser: {ex.Message}");
            }
        }
    }

    private async void Clone_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new CloneDialog { Owner = this };
        if (dlg.ShowDialog() != true) return;

        SetBusy(true, $"Cloning {dlg.FolderName}...");
        try
        {
            var res = await GitService.CloneRepositoryAsync(_rootPath, dlg.RepositoryUrl, dlg.FolderName);
            AppendLog($"[Clone {dlg.FolderName}] {(res.Success ? "succeeded" : "failed")}:\n{res.StdOut}\n{res.StdErr}");
            if (!res.Success)
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"Failed to clone repository:\n\n{res.StdErr}",
                    "Clone Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            await RefreshAsync(doFetch: true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select your development projects folder",
            InitialDirectory = _rootPath
        };

        if (dialog.ShowDialog(this) == true)
        {
            _rootPath = dialog.FolderName;
            RootPathText.Text = _rootPath;
            GitService.SaveRootPath(_rootPath);
            await RefreshAsync(doFetch: true);
        }
    }

    private void Filter_Changed(object sender, EventArgs e)
    {
        var hasQuery = !string.IsNullOrEmpty(SearchBox.Text);
        SearchPlaceholder.Visibility = hasQuery ? Visibility.Collapsed : Visibility.Visible;
        ClearSearchBtn.Visibility = hasQuery ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 && !_isBusy)
        {
            e.Handled = true;
            await RefreshAsync(doFetch: true);
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
    }
    private void RepoGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActionButtons();

    private void RepoGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null || _isBusy)
        {
            e.Handled = true;
            return;
        }

        CtxPublish.IsEnabled = PublishBtn.IsEnabled;
        CtxCommitPush.IsEnabled = CommitPushBtn.IsEnabled;
        CtxPush.IsEnabled = PushBtn.IsEnabled;
        CtxPull.IsEnabled = PullBtn.IsEnabled;
        CtxStatus.IsEnabled = StatusBtn.IsEnabled;
        CtxManageFiles.IsEnabled = ManageFilesBtn.IsEnabled;
        CtxRepomix.IsEnabled = RepomixBtn.IsEnabled;
        CtxOpenRepo.IsEnabled = OpenRepoBtn.IsEnabled;
        CtxOpenExplorer.IsEnabled = OpenExplorerBtn.IsEnabled;
        CtxOpenTerminal.IsEnabled = OpenTerminalBtn.IsEnabled;
        CtxToggleIgnore.IsEnabled = ToggleIgnoreBtn.IsEnabled;
        CtxToggleIgnore.Header = ToggleIgnoreBtn.Content;
    }

    private async void Repomix_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null) return;

        var dlg = new RepomixDialog(repo.Name, repo.RemoteUrl) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        SetBusy(true, $"Running Repomix for {repo.Name}...");
        try
        {
            var remoteUrl = dlg.UseRemote ? repo.RemoteUrl : null;
            var res = await GitService.RunRepomixAsync(repo, dlg.SelectedFormat, remoteUrl);

            var logMsg = $"[{repo.RelativePath}] Repomix {(res.Success ? "succeeded" : "failed")}:\n{res.StdOut}\n{res.StdErr}";
            AppendLog(logMsg);

            if (res.Success)
            {
                var expectedFile = Path.Combine(repo.FullPath, "repomix-output.txt");
                var altFile = Path.Combine(repo.FullPath, "repomix-output.md");
                var xmlFile = Path.Combine(repo.FullPath, "repomix-output.xml");
                var actualFile = File.Exists(altFile) ? altFile : (File.Exists(expectedFile) ? expectedFile : (File.Exists(xmlFile) ? xmlFile : null));

                if (actualFile is not null)
                {
                    var fullClipboardPayload = !string.IsNullOrEmpty(dlg.PromptText)
                        ? $"{dlg.PromptText}\n\nFile Path: {actualFile}"
                        : actualFile;

                    try
                    {
                        Clipboard.SetText(fullClipboardPayload);
                    }
                    catch (Exception ex)
                    {
                        AppendLog($"[Clipboard Error] Could not set clipboard: {ex.Message}");
                    }

                    var resultMsg = $"Repomix output created successfully:\n\n{actualFile}\n\nThe prompt text and file path have been copied to your clipboard.";

                    System.Windows.MessageBox.Show(
                        this,
                        resultMsg,
                        "Repomix Complete",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else
                {
                    System.Windows.MessageBox.Show(
                        this,
                        $"Repomix completed, but the expected output file was not found in:\n{repo.FullPath}\n\nCheck the log panel for output details.",
                        "Repomix Output Missing",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            else
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"Repomix failed:\n\n{res.StdErr}\n\nMake sure Node.js / npx is installed and accessible in PATH.",
                    "Repomix Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[{repo.RelativePath}] Repomix error: {ex.Message}");
            System.Windows.MessageBox.Show(
                this,
                $"An unexpected error occurred while running Repomix:\n\n{ex.Message}",
                "Repomix Exception",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false, $"Last checked ({(_lastFetched ? "fetched" : "local")})");
        }
    }

    private async void Publish_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null) return;

        var dlg = new PublishDialog(repo.Name) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        SetBusy(true, $"Publishing '{dlg.RepoName}' to GitHub...");
        var res = await GitService.PublishToGitHubAsync(repo, dlg.RepoName, dlg.IsPrivate, dlg.CommitMessage);
        AppendLog($"[{repo.RelativePath}] Publish to GitHub {(res.Success ? "succeeded" : "failed")}:\n{res.StdOut}\n{res.StdErr}");
        if (!res.Success)
        {
            System.Windows.MessageBox.Show(
                this,
                $"Could not publish to GitHub.\n\n{res.StdErr}\n\nIf GitHub CLI (gh) is not signed in, run 'gh auth login' in a terminal once.",
                "Publish Failed",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        await RefreshAsync(doFetch: _lastFetched);
    }

    private async void CommitPush_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null) return;

        var dlg = new CommitDialog(repo.RelativePath) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        SetBusy(true, $"Committing & pushing {repo.Name}...");
        var res = await GitService.CommitAndPushAsync(repo, dlg.CommitMessage);
        AppendLog($"[{repo.RelativePath}] Commit & Push {(res.Success ? "succeeded" : "failed")}:\n{res.StdOut}\n{res.StdErr}");
        await RefreshAsync(doFetch: _lastFetched);
    }

    private async void Push_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null) return;

        SetBusy(true, $"Pushing {repo.Name}...");
        var res = await GitService.PushAsync(repo);
        AppendLog($"[{repo.RelativePath}] Push {(res.Success ? "succeeded" : "failed")}:\n{res.StdOut}\n{res.StdErr}");
        await RefreshAsync(doFetch: _lastFetched);
    }

    private async void Pull_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null) return;

        SetBusy(true, $"Pulling {repo.Name}...");
        var res = await GitService.PullAsync(repo);
        AppendLog($"[{repo.RelativePath}] Pull {(res.Success ? "succeeded" : "failed")}:\n{res.StdOut}\n{res.StdErr}");
        await RefreshAsync(doFetch: _lastFetched);
    }

    private async void Status_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null) return;

        SetBusy(true, $"Checking status for {repo.Name}...");
        try
        {
            var res = await GitService.GetStatusDetailsAsync(repo);
            var suggestions = GetSuggestedActions(repo);
            AppendLog($"[{repo.RelativePath}] git status -s -b:\n{res.StdOut}\n{res.StdErr}\n\nSuggested Next Steps:\n{suggestions}");
        }
        catch (Exception ex)
        {
            AppendLog($"[{repo.RelativePath}] Git status error: {ex.Message}");
            System.Windows.MessageBox.Show(
                this,
                $"An unexpected error occurred while checking git status:\n\n{ex.Message}",
                "Git Status Exception",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false, $"Last checked ({(_lastFetched ? "fetched" : "local")})");
        }
    }

    private static string GetSuggestedActions(RepoStatus repo)
    {
        var tips = new List<string>();

        if (repo.State == SyncState.NoGit)
        {
            tips.Add("- Not a Git repo yet. Use 'Publish to GitHub...' to initialize and push it.");
        }
        else if (repo.State == SyncState.NoRemote)
        {
            tips.Add("- No remote configured. Use 'Publish to GitHub...' to create a remote repository.");
        }
        else if (repo.State == SyncState.NoUpstream)
        {
            tips.Add("- Branch has no upstream tracking branch. Click 'Push' to set upstream and publish it.");
        }
        else if (repo.State == SyncState.Ignored)
        {
            tips.Add("- Marked as unnecessary. Click 'Restore' to resume monitoring.");
        }
        else
        {
            if (repo.DirtyCount > 0)
            {
                tips.Add($"- {repo.DirtyCount} uncommitted change(s): click 'Commit & Push...' to save and upload them.");
                tips.Add("- Or click 'Manage Files...' to add files to .gitignore, untrack, stage, or discard individual changes.");
            }
            if (repo.BehindCount > 0 && repo.AheadCount > 0)
            {
                tips.Add($"- Diverged (+{repo.AheadCount} / -{repo.BehindCount}): open 'Open Terminal' to pull/rebase or merge, then push.");
            }
            else if (repo.BehindCount > 0)
            {
                tips.Add(repo.DirtyCount > 0
                    ? $"- Behind by {repo.BehindCount} commit(s): commit, stash, or discard your local changes first, then click 'Pull'."
                    : $"- Behind by {repo.BehindCount} commit(s): click 'Pull' to bring your local copy up to date.");
            }
            else if (repo.AheadCount > 0)
            {
                tips.Add($"- Ahead by {repo.AheadCount} commit(s): click 'Push' to upload your local commits to GitHub.");
            }
        }

        if (tips.Count == 0)
        {
            tips.Add("- Repository is clean and up to date. No action needed!");
        }

        return string.Join("\n", tips);
    }

    private async void ManageFiles_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null) return;

        var dlg = new ManageFilesDialog(repo) { Owner = this };
        dlg.ShowDialog();
        if (dlg.MadeChanges)
        {
            await RefreshAsync(doFetch: false);
        }
    }

    private async void ToggleIgnore_Click(object sender, RoutedEventArgs e)
    {
        var repo = SelectedRepo;
        if (repo is null) return;

        var markIgnored = !repo.IsIgnored;
        GitService.SetIgnored(repo.RelativePath, markIgnored);
        AppendLog(markIgnored
            ? $"Marked '{repo.RelativePath}' as unnecessary (saved to config.json)."
            : $"Restored '{repo.RelativePath}' to active monitoring.");
        await RefreshAsync(doFetch: false);
    }

    private void OpenExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRepo is { } repo)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{repo.FullPath}\"") { UseShellExecute = true });
        }
    }

    private void OpenTerminal_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRepo is { } repo)
        {
            Process.Start(new ProcessStartInfo("powershell.exe")
            {
                WorkingDirectory = repo.FullPath,
                UseShellExecute = true
            });
        }
    }
}
