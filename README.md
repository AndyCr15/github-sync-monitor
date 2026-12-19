# GitHub Sync Monitor

A modern WPF desktop application and utility to monitor and manage the GitHub sync status of all Git repositories inside a development folder (and its subfolders), with built-in action tools, repository cloning, AI prompt generation (Repomix), and GitHub CLI integration.

![GitHub Sync Monitor](gui/MainWindow.xaml)

---

## Features

- **Real-Time Multi-Repository Monitoring:** Automatically scans your development folder for Git repositories, showing local changes, ahead/behind commit counts, branch names, and status badges.
- **Repository Actions:**
  - **Commit & Push:** Commit local changes with customizable, pre-formatted commit message prefixes (`add:`, `feat:`, `fix:`, `refactor:`, `update:`, `test:`, `implement:`, `merge:`, `change:`, `remove:`, or `N/A`).
  - **Push & Pull:** Quick one-click remote push and pull operations.
  - **Git Status:** Inspect compact working tree status details.
  - **Publish to GitHub:** Create and push new remote repositories using `gh` (GitHub CLI).
  - **Clone Repository:** Directly clone remote GitHub repositories into your projects folder with auto-populated folder names.
  - **Repomix (AI Prompt Builder):** Pack entire repositories into AI-friendly single-file context formats (`xml`, `markdown`, or `plain`) using `npx repomix@latest`. Supports preset AI prompt instructions (*Code Review*, *Test Case Generation*, *Code Quality*, *Library Overview*) and automatically combines prompt text and output file path onto your clipboard.
  - **Mark Unnecessary / Ignore:** Mark repositories as ignored to filter out unnecessary or third-party projects.
  - **Folder & Terminal Shortcuts:** Quick buttons to open any selected project directly in File Explorer or PowerShell.
- **Accessible & Responsive Design System:**
  - WCAG AA high-contrast dark theme with centralized color tokens (`Theme.xaml`).
  - Customizable high-contrast `ComboBox` and custom control templates.
  - Keyboard shortcuts (`F5` to Refresh, `Ctrl+F` to search/filter).
  - Flexible, resizable layout with splitter control for command log outputs.

---

## Quick Start

### Running the Desktop App
Double-click `GitHubSyncMonitor.exe` in the root folder, or run:

```cmd
GitHubSyncMonitor.exe
```

### Running via Batch Script
You can also launch the PowerShell interactive dashboard:
```cmd
Check-GitHubSync.bat
```

---

## Files & Structure

- **[GitHubSyncMonitor.exe](GitHubSyncMonitor.exe)** — Compiled standalone Windows desktop application.
- **[gui/](gui/)** — WPF C# source code (.NET 8.0 Windows):
  - `MainWindow.xaml` / `MainWindow.xaml.cs` — Main dashboard, repository data grid, and action toolbar.
  - `RepomixDialog.xaml` / `RepomixDialog.xaml.cs` — AI codebase prompt generator dialog with preset instructions.
  - `CommitDialog.xaml` / `CommitDialog.xaml.cs` — Commit & Push dialog with prefix selector.
  - `CloneDialog.xaml` / `CloneDialog.xaml.cs` — Initial repository cloning dialog.
  - `PublishDialog.xaml` / `PublishDialog.xaml.cs` — GitHub publishing dialog.
  - `Theme.xaml` — Centralized color token resource dictionary (WCAG AA dark theme).
  - `GitService.cs` — Git and Process execution helper services.
- **[Check-GitHubSync.bat](Check-GitHubSync.bat)** / **[check-repos.ps1](check-repos.ps1)** — Command-line batch and PowerShell scripts.

---

## Building from Source

To build the project locally using .NET 8 SDK:

```powershell
# Build debug
dotnet build gui/GitHubSyncMonitor.csproj

# Publish standalone single-file executable to project root
dotnet publish gui/GitHubSyncMonitor.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .
```
