# GitHub Project Sync Monitor

A lightweight PowerShell + Batch utility to check the GitHub sync status of all Git repositories inside a development folder (including subfolders) and optionally push, pull, or commit & push changes.

## Files
- [Check-GitHubSync.bat](Check-GitHubSync.bat) — Double-click to launch the monitor.
- [check-repos.ps1](check-repos.ps1) — PowerShell 5.1+ script that scans repositories in parallel and displays the interactive dashboard.

## Usage
1. Double-click `Check-GitHubSync.bat`.
2. On first run, enter (or drag-and-drop) the path to your development projects folder. This is saved to `config.json` in the same folder.
3. Review the status table:
   - **Synced** (Green): Clean working tree, up to date with GitHub.
   - **Uncommitted** (Yellow): Local modified or untracked files not yet committed.
   - **Ahead (Push)** (Cyan): Committed locally, not yet pushed to GitHub.
   - **Behind (Pull)** (Magenta): New commits on GitHub not yet pulled locally.
   - **Diverged** (Red): Both local unpushed commits and remote unpulled commits.
   - **No Remote / No Upstream** (Dark Yellow): Local-only repo or branch without an upstream tracking branch.
4. Enter a project's number to **Commit & Push**, **Push**, **Pull**, inspect `git status`, or open the folder in Explorer.

## Optional CLI Flags
You can also run from a terminal:
```bat
Check-GitHubSync.bat -RootPath "C:\Dev" -NoFetch
```
