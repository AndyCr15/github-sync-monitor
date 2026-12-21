using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace GitHubSyncMonitor;

public partial class ManageFilesDialog : Window
{
    private readonly RepoStatus _repo;
    public bool MadeChanges { get; private set; }

    public ManageFilesDialog(RepoStatus repo)
    {
        InitializeComponent();
        _repo = repo;
        TitleLabel.Text = $"Manage Files: {repo.RelativePath}";
        Loaded += async (_, _) => await LoadFilesAsync();
    }

    private async Task LoadFilesAsync()
    {
        var files = await GitService.GetRepoFilesStatusAsync(_repo);
        FilesGrid.ItemsSource = files;
        UpdateActionButtons();
        if (files.Count == 0 && string.IsNullOrWhiteSpace(SelectedFileBox.Text))
        {
            ResultText.Text = "No modified or untracked files. Click Browse... to pick any file in the repo.";
        }
    }

    private void UpdateActionButtons()
    {
        var hasFile = !string.IsNullOrWhiteSpace(SelectedFileBox.Text);
        IgnoreBtn.IsEnabled = hasFile;
        UntrackBtn.IsEnabled = hasFile;
        StageBtn.IsEnabled = hasFile;
        UnstageBtn.IsEnabled = hasFile;
        DiscardBtn.IsEnabled = hasFile;
    }

    private void SelectedFileBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateActionButtons();
    }

    private void FilesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FilesGrid.SelectedItem is RepoFileEntry entry)
        {
            SelectedFileBox.Text = entry.RelativePath;
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = $"Select a file inside {_repo.Name}",
            InitialDirectory = _repo.FullPath,
            CheckFileExists = true
        };

        if (dlg.ShowDialog(this) != true) return;

        var relative = Path.GetRelativePath(_repo.FullPath, dlg.FileName).Replace('\\', '/');
        if (relative.StartsWith("..", StringComparison.Ordinal))
        {
            MessageBox.Show(this, "Please select a file inside the repository folder.", "Invalid File",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SelectedFileBox.Text = relative;
        ResultText.Text = $"Selected: {relative}";
    }

    private async Task RunActionAsync(string label, Func<string, Task<GitCommandResult>> action)
    {
        var file = SelectedFileBox.Text.Trim().Replace('\\', '/');
        if (string.IsNullOrEmpty(file)) return;

        SetButtonsEnabled(false);
        try
        {
            var res = await action(file);
            MadeChanges = true;
            var output = string.IsNullOrWhiteSpace(res.StdOut) ? res.StdErr : res.StdOut;
            ResultText.Text = res.Success
                ? $"[{label}] {(string.IsNullOrWhiteSpace(output) ? "Done." : output.Trim())}"
                : $"[{label} FAILED] {res.StdErr.Trim()}";
            await LoadFilesAsync();
        }
        finally
        {
            SetButtonsEnabled(true);
            UpdateActionButtons();
        }
    }

    private void SetButtonsEnabled(bool enabled)
    {
        BrowseBtn.IsEnabled = enabled;
        IgnoreBtn.IsEnabled = enabled;
        UntrackBtn.IsEnabled = enabled;
        StageBtn.IsEnabled = enabled;
        UnstageBtn.IsEnabled = enabled;
        DiscardBtn.IsEnabled = enabled;
    }

    private async void Ignore_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync(".gitignore", f => GitService.AddToGitIgnoreAsync(_repo, f));

    private async void Untrack_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync("git rm --cached", f => GitService.UntrackFileAsync(_repo, f));

    private async void Stage_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync("git add", f => GitService.StageFileAsync(_repo, f));

    private async void Unstage_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync("git restore --staged", f => GitService.UnstageFileAsync(_repo, f));

    private async void Discard_Click(object sender, RoutedEventArgs e)
    {
        var file = SelectedFileBox.Text.Trim().Replace('\\', '/');
        if (string.IsNullOrEmpty(file)) return;

        var confirm = MessageBox.Show(
            this,
            $"Discard all uncommitted changes to:\n\n{file}\n\nThis cannot be undone.",
            "Confirm Discard",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        await RunActionAsync("git checkout --", f => GitService.DiscardFileChangesAsync(_repo, f));
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
        => await LoadFilesAsync();

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = MadeChanges;
    }
}
