using System.Windows;

namespace GitHubSyncMonitor;

public partial class PublishDialog : Window
{
    public string RepoName => RepoNameBox.Text.Trim();
    public string CommitMessage => CommitMsgBox.Text.Trim();
    public bool IsPrivate => PrivateRadio.IsChecked == true;

    public PublishDialog(string folderName)
    {
        InitializeComponent();
        FolderLabel.Text = $"Publish '{folderName}' to GitHub";
        RepoNameBox.Text = folderName.Replace(' ', '-');
        Loaded += (_, _) =>
        {
            RepoNameBox.Focus();
            RepoNameBox.SelectAll();
        };
    }

    private void Publish_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(RepoName))
        {
            System.Windows.MessageBox.Show(this, "Please enter a repository name.", "Repository Name Required",
                MessageBoxButton.OK, MessageBoxImage.Information);
            RepoNameBox.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(CommitMessage))
        {
            System.Windows.MessageBox.Show(this, "Please enter an initial commit message.", "Commit Message Required",
                MessageBoxButton.OK, MessageBoxImage.Information);
            CommitMsgBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
