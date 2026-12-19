using System.Windows;
using System.Windows.Controls;

namespace GitHubSyncMonitor;

public partial class RepomixDialog : Window
{
    public string SelectedFormat => FormatCombo.SelectedIndex switch
    {
        1 => "markdown",
        2 => "plain",
        _ => "xml"
    };
    public bool UseRemote => SourceCombo.SelectedIndex == 1;
    public string PromptText => CustomPromptBox.Text.Trim();

    public RepomixDialog(string repoName, string? remoteUrl)
    {
        InitializeComponent();
        TitleLabel.Text = $"Repomix AI Prompt: {repoName}";

        SourceCombo.Items.Add($"Local Directory ({repoName})");
        if (!string.IsNullOrWhiteSpace(remoteUrl))
        {
            SourceCombo.Items.Add($"Remote GitHub Repository ({remoteUrl})");
        }
        SourceCombo.SelectedIndex = 0;
    }

    private void PromptCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CustomPromptBox is null) return;

        switch (PromptCombo.SelectedIndex)
        {
            case 1:
                CustomPromptBox.Text = "This file contains my entire codebase. Please review the overall structure and suggest any improvements or refactoring opportunities, focusing on maintainability and scalability.";
                break;
            case 2:
                CustomPromptBox.Text = "Analyze the code in this file and suggest a comprehensive set of unit tests for the main functions and classes. Include edge cases and potential error scenarios.";
                break;
            case 3:
                CustomPromptBox.Text = "Review the codebase for adherence to coding best practices and industry standards. Identify areas where the code could be improved in terms of readability, maintainability, and efficiency. Suggest specific changes to align the code with best practices.";
                break;
            case 4:
                CustomPromptBox.Text = "This file contains the entire codebase. Please provide a comprehensive overview of the project, including its main purpose, key features, and overall architecture.";
                break;
            case 5:
                CustomPromptBox.Focus();
                break;
            default:
                CustomPromptBox.Text = string.Empty;
                break;
        }
    }

    private void Run_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
