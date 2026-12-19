using System.Windows;
using System.Windows.Controls;

namespace GitHubSyncMonitor;

public partial class CommitDialog : Window
{
    public string CommitMessage
    {
        get
        {
            var msg = MessageBox.Text.Trim();
            if (PrefixCombo.SelectedItem is ComboBoxItem item && item.Content is string prefixStr)
            {
                if (prefixStr.EndsWith(":") && !prefixStr.StartsWith("N/A"))
                {
                    return $"{prefixStr} {msg}";
                }
            }
            return msg;
        }
    }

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
