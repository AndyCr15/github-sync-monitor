using System.Diagnostics;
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
        RootPathText.Text = _rootPath;
        Loaded += async (_, _) => await RefreshAsync(doFetch: true);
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
        FetchRefreshBtn.IsEnabled = !busy;
        LocalRefreshBtn.IsEnabled = !busy;
        ChangeFolderBtn.IsEnabled = !busy;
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
        ShowIgnoredCheck.Content = ignoredCount > 0 ? $"Show Ignored ({ignoredCount})" : "Show Ignored";
    }

    private void ApplyFilter()
    {
        var query = SearchBox.Text.Trim();
        var onlyAttention = OnlyAttentionCheck.IsChecked == true;
        var showIgnored = ShowIgnoredCheck.IsChecked == true;

        var filtered = _allRepos.Where(r =>
        {
            if (r.IsIgnored && !showIgnored) return false;
            if (onlyAttention && !r.NeedsAttention) return false;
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
            PublishBtn.IsEnabled = false;
            CommitPushBtn.IsEnabled = false;
            PushBtn.IsEnabled = false;
            PullBtn.IsEnabled = false;
            StatusBtn.IsEnabled = false;
            ToggleIgnoreBtn.IsEnabled = false;
            OpenExplorerBtn.IsEnabled = false;
            OpenTerminalBtn.IsEnabled = false;
            return;
        }

        var repo = SelectedRepo;
        var hasSelection = repo is not null;

        PublishBtn.IsEnabled = repo?.CanPublishToGitHub == true;
        CommitPushBtn.IsEnabled = repo?.CanCommitAndPush == true;
        PushBtn.IsEnabled = repo?.CanPush == true;
        PullBtn.IsEnabled = repo?.CanPull == true;
        StatusBtn.IsEnabled = hasSelection && repo?.State is not (SyncState.NoGit or SyncState.Ignored);
        ToggleIgnoreBtn.IsEnabled = hasSelection;
        ToggleIgnoreBtn.Content = repo?.IsIgnored == true ? "Restore" : "Mark Unnecessary";
        OpenExplorerBtn.IsEnabled = hasSelection;
        OpenTerminalBtn.IsEnabled = hasSelection;
    }

    private void AppendLog(string text)
    {
        LogBox.Text = string.IsNullOrWhiteSpace(text) ? "(no output)" : text.Trim();
    }

    private async void FetchRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(doFetch: true);
    private async void LocalRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(doFetch: false);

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
            AppendLog($"[{repo.RelativePath}] git status -s -b:\n{res.StdOut}\n{res.StdErr}");
        }
        finally
        {
            SetBusy(false, $"Last checked ({(_lastFetched ? "fetched" : "local")})");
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
