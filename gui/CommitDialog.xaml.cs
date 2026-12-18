using System.Windows;

namespace GitHubSyncMonitor;

public partial class CommitDialog : Window
{
    public string CommitMessage => MessageBox.Text.Trim();

    public CommitDialog(string repoName)
    {
        InitializeComponent();
        RepoLabel.Text = $"Commit & Push: {repoName}";
        Loaded += (_, _) => MessageBox.Focus();
    }

    private void Commit_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(MessageBox.Text))
        {
            System.Windows.MessageBox.Show(this, "Please enter a commit message.", "Commit Message Required",
                MessageBoxButton.OK, MessageBoxImage.Information);
            MessageBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
