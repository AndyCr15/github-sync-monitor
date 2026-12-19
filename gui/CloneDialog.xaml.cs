using System.IO;
using System.Windows;

namespace GitHubSyncMonitor;

public partial class CloneDialog : Window
{
    public string RepositoryUrl => UrlBox.Text.Trim();
    public string FolderName => FolderBox.Text.Trim();

    public CloneDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => UrlBox.Focus();
    }

    private void UrlBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(FolderBox.Text) || FolderBox.Tag as string == "auto")
        {
            var url = UrlBox.Text.Trim().TrimEnd('/');
            if (!string.IsNullOrEmpty(url))
            {
                var lastSeg = Path.GetFileName(url);
                if (lastSeg.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                {
                    lastSeg = lastSeg[..^4];
                }
                FolderBox.Text = lastSeg;
                FolderBox.Tag = "auto";
            }
        }
    }

    private void Clone_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(RepositoryUrl))
        {
            MessageBox.Show(this, "Please enter a repository URL.", "URL Required",
                MessageBoxButton.OK, MessageBoxImage.Information);
            UrlBox.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(FolderName))
        {
            MessageBox.Show(this, "Please enter a target folder name.", "Folder Name Required",
                MessageBoxButton.OK, MessageBoxImage.Information);
            FolderBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
