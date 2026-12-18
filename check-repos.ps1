<#
.SYNOPSIS
    Scans a root folder (and subfolders) for Git repositories and displays their sync state with GitHub.
.DESCRIPTION
    PowerShell 5.1+ compatible script that finds Git repositories, optionally fetches from remotes in parallel,
    shows uncommitted changes and ahead/behind counts, and lets you interactively push, pull, or commit & push.
#>
param(
    [string]$RootPath,
    [switch]$NoFetch
)

$ErrorActionPreference = 'Stop'
$ConfigPath = Join-Path $PSScriptRoot 'config.json'

function Get-Config {
    if (Test-Path $ConfigPath) {
        try {
            $cfg = Get-Content -Path $ConfigPath -Raw | ConvertFrom-Json
            $ignored = @()
            if ($cfg.IgnoredPaths) { $ignored = @($cfg.IgnoredPaths) }
            return [PSCustomObject]@{
                RootPath     = $cfg.RootPath
                IgnoredPaths = $ignored
            }
        } catch {
            # Ignore malformed config
        }
    }
    return [PSCustomObject]@{ RootPath = $null; IgnoredPaths = @() }
}

function Save-Config {
    param([object]$Cfg)
    $Cfg | ConvertTo-Json | Set-Content -Path $ConfigPath -Encoding UTF8
}

function Get-SavedRootPath {
    $cfg = Get-Config
    if ($cfg.RootPath -and (Test-Path $cfg.RootPath)) {
        return $cfg.RootPath
    }
    return $null
}

function Save-RootPath {
    param([string]$PathToSave)
    $cfg = Get-Config
    $cfg.RootPath = $PathToSave
    Save-Config -Cfg $cfg
}

function Add-IgnoredPath {
    param([string]$RelPath)
    $cfg = Get-Config
    $list = [System.Collections.Generic.List[string]]::new()
    foreach ($p in $cfg.IgnoredPaths) {
        if (-not $p.Equals($RelPath, [System.StringComparison]::OrdinalIgnoreCase)) {
            $list.Add($p)
        }
    }
    $list.Add($RelPath)
    $cfg.IgnoredPaths = @($list | Sort-Object)
    Save-Config -Cfg $cfg
}

function Prompt-ForRootPath {
    Write-Host ""
    Write-Host "Enter the full path to your development projects folder" -ForegroundColor Cyan
    Write-Host "(Tip: You can drag and drop the folder into this window and press Enter)" -ForegroundColor DarkGray
    while ($true) {
        $inputPath = Read-Host "Projects folder"
        $inputPath = $inputPath.Trim().Trim('"').Trim("'")
        if ($inputPath -and (Test-Path -Path $inputPath -PathType Container)) {
            $resolved = (Resolve-Path -Path $inputPath).Path
            Save-RootPath -PathToSave $resolved
            return $resolved
        }
        Write-Host "Folder not found. Please enter a valid directory path." -ForegroundColor Red
    }
}

function Find-GitRepositories {
    param([string]$BaseDir)

    $skipDirs = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($name in @('node_modules', '.venv', 'venv', 'env', 'bin', 'obj', 'dist', 'build', 'target', '.vs', '.idea', 'packages', '__pycache__', '.next', '.nuxt')) {
        [void]$skipDirs.Add($name)
    }

    $repos = [System.Collections.Generic.List[string]]::new()
    $stack = [System.Collections.Generic.Stack[string]]::new()
    $stack.Push($BaseDir)

    while ($stack.Count -gt 0) {
        $current = $stack.Pop()
        $gitPath = Join-Path $current '.git'
        if (Test-Path -LiteralPath $gitPath) {
            $repos.Add($current)
            continue
        }

        try {
            $subDirs = [System.IO.Directory]::EnumerateDirectories($current)
            foreach ($dir in $subDirs) {
                $dirName = [System.IO.Path]::GetFileName($dir)
                if (-not $skipDirs.Contains($dirName) -and -not $dirName.StartsWith('.')) {
                    $stack.Push($dir)
                }
            }
        } catch {
            # Skip folders we don't have permission to read
        }
    }

    return $repos | Sort-Object
}

function Find-NonGitBaseFolders {
    param(
        [string]$BaseDir,
        [string[]]$RepoPaths
    )

    $skipDirs = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($name in @('node_modules', '.venv', 'venv', 'env', 'bin', 'obj', 'dist', 'build', 'target', '.vs', '.idea', 'packages', '__pycache__', '.next', '.nuxt')) {
        [void]$skipDirs.Add($name)
    }

    $nonGit = [System.Collections.Generic.List[string]]::new()
    try {
        foreach ($dir in [System.IO.Directory]::EnumerateDirectories($BaseDir)) {
            $name = [System.IO.Path]::GetFileName($dir)
            if ($skipDirs.Contains($name) -or $name.StartsWith('.')) {
                continue
            }

            $prefix = $dir.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
            $hasRepoInside = $false
            foreach ($rp in $RepoPaths) {
                if ($rp.Equals($dir, [System.StringComparison]::OrdinalIgnoreCase) -or $rp.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $hasRepoInside = $true
                    break
                }
            }

            if (-not $hasRepoInside) {
                $nonGit.Add($dir)
            }
        }
    } catch {
        # Skip unreadable directories
    }

    return $nonGit | Sort-Object
}

function Get-RepoStatuses {
    param(
        [string[]]$RepoPaths,
        [string]$BaseDir,
        [bool]$DoFetch
    )

    $cfg = Get-Config
    $ignoredSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($p in $cfg.IgnoredPaths) { [void]$ignoredSet.Add($p) }

    $activeRepoPaths = @($RepoPaths | Where-Object {
        $rel = $_.Substring($BaseDir.Length).TrimStart('\', '/')
        if (-not $rel) { $rel = '.' }
        -not $ignoredSet.Contains($rel)
    })

    $nonGitDirs = @(Find-NonGitBaseFolders -BaseDir $BaseDir -RepoPaths $RepoPaths | Where-Object {
        $rel = $_.Substring($BaseDir.Length).TrimStart('\', '/')
        if (-not $rel) { $rel = '.' }
        -not $ignoredSet.Contains($rel)
    })

    if ($activeRepoPaths.Count -eq 0 -and $nonGitDirs.Count -eq 0) {
        return @()
    }
    $RepoPaths = $activeRepoPaths

    $scriptBlock = {
        param($RepoPath, $BaseDir, $DoFetch)

        $relPath = $RepoPath
        if ($RepoPath.StartsWith($BaseDir, [System.StringComparison]::OrdinalIgnoreCase)) {
            $relPath = $RepoPath.Substring($BaseDir.Length).TrimStart('\', '/')
            if (-not $relPath) { $relPath = '.' }
        }
        $name = [System.IO.Path]::GetFileName($RepoPath)

        # Current branch
        $branch = (& git -C $RepoPath rev-parse --abbrev-ref HEAD 2>$null)
        if ($LASTEXITCODE -ne 0 -or -not $branch) {
            $branch = '(unknown)'
        } else {
            $branch = $branch.Trim()
        }

        # Check remote
        $remoteUrl = (& git -C $RepoPath remote get-url origin 2>$null)
        $hasRemote = ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($remoteUrl))

        $fetchError = $false
        if ($DoFetch -and $hasRemote) {
            & git -C $RepoPath fetch --quiet 2>$null
            if ($LASTEXITCODE -ne 0) {
                $fetchError = $true
            }
        }

        # Working tree changes
        $porcelain = @(& git -C $RepoPath status --porcelain 2>$null)
        $dirtyCount = ($porcelain | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count

        # Ahead / behind upstream
        $ahead = 0
        $behind = 0
        $hasUpstream = $false
        $revCounts = (& git -C $RepoPath rev-list --left-right --count "HEAD...@{u}" 2>$null)
        if ($LASTEXITCODE -eq 0 -and $revCounts) {
            $hasUpstream = $true
            $parts = $revCounts.Trim() -split '\s+'
            if ($parts.Count -eq 2) {
                $ahead = [int]$parts[0]
                $behind = [int]$parts[1]
            }
        }

        # Determine overall status
        $status = 'Synced'
        $color = 'Green'

        if (-not $hasRemote) {
            $status = if ($dirtyCount -gt 0) { 'No Remote (Dirty)' } else { 'No Remote' }
            $color = 'DarkYellow'
        } elseif (-not $hasUpstream) {
            $status = if ($dirtyCount -gt 0) { 'No Upstream (Dirty)' } else { 'No Upstream' }
            $color = 'DarkYellow'
        } elseif ($ahead -gt 0 -and $behind -gt 0) {
            $status = 'Diverged'
            $color = 'Red'
        } elseif ($dirtyCount -gt 0 -and $ahead -gt 0) {
            $status = 'Dirty + Ahead'
            $color = 'Yellow'
        } elseif ($dirtyCount -gt 0 -and $behind -gt 0) {
            $status = 'Dirty + Behind'
            $color = 'Yellow'
        } elseif ($dirtyCount -gt 0) {
            $status = 'Uncommitted'
            $color = 'Yellow'
        } elseif ($ahead -gt 0) {
            $status = 'Ahead (Push)'
            $color = 'Cyan'
        } elseif ($behind -gt 0) {
            $status = 'Behind (Pull)'
            $color = 'Magenta'
        }

        if ($fetchError) {
            $status = "$status [Fetch Err]"
            if ($color -eq 'Green') { $color = 'DarkYellow' }
        }

        [PSCustomObject]@{
            Name        = $name
            Path        = $RepoPath
            RelPath     = $relPath
            Branch      = $branch
            Status      = $status
            Color       = $color
            DirtyCount  = $dirtyCount
            Ahead       = $ahead
            Behind      = $behind
            HasRemote   = $hasRemote
            HasUpstream = $hasUpstream
            NeedsAction = ($status -ne 'Synced')
        }
    }

    $maxThreads = [Math]::Min(8, [Math]::Max(1, $RepoPaths.Count))
    $pool = [runspacefactory]::CreateRunspacePool(1, $maxThreads)
    $pool.Open()

    $jobs = [System.Collections.Generic.List[object]]::new()
    foreach ($rp in $RepoPaths) {
        $ps = [powershell]::Create()
        $ps.RunspacePool = $pool
        [void]$ps.AddScript($scriptBlock)
        [void]$ps.AddArgument($rp)
        [void]$ps.AddArgument($BaseDir)
        [void]$ps.AddArgument($DoFetch)
        $handle = $ps.BeginInvoke()
        $jobs.Add([PSCustomObject]@{ PowerShell = $ps; Handle = $handle })
    }

    $results = [System.Collections.Generic.List[object]]::new()
    foreach ($job in $jobs) {
        try {
            $res = $job.PowerShell.EndInvoke($job.Handle)
            if ($res) { $results.Add($res[0]) }
        } finally {
            $job.PowerShell.Dispose()
        }
    }
    $pool.Close()
    $pool.Dispose()

    foreach ($dir in $nonGitDirs) {
        $rel = $dir.Substring($BaseDir.Length).TrimStart('\', '/')
        if (-not $rel) { $rel = '.' }
        $results.Add([PSCustomObject]@{
            Name        = [System.IO.Path]::GetFileName($dir)
            Path        = $dir
            RelPath     = $rel
            Branch      = '-'
            Status      = 'No Git Repo'
            Color       = 'Red'
            DirtyCount  = 0
            Ahead       = 0
            Behind      = 0
            HasRemote   = $false
            HasUpstream = $false
            NeedsAction = $true
        })
    }

    return $results | Sort-Object -Property @{Expression = 'NeedsAction'; Descending = $true}, @{Expression = 'RelPath'; Descending = $false}
}

function Show-RepoTable {
    param(
        [object[]]$Statuses,
        [string]$BaseDir,
        [bool]$Fetched
    )

    Clear-Host
    Write-Host "================================================================================" -ForegroundColor DarkCyan
    Write-Host "  GitHub Project Sync Monitor" -ForegroundColor White
    Write-Host "  Folder: $BaseDir" -ForegroundColor DarkGray
    Write-Host "  Mode:   $(if ($Fetched) { 'Fetched from GitHub' } else { 'Local check only (no fetch)' })" -ForegroundColor DarkGray
    Write-Host "================================================================================" -ForegroundColor DarkCyan

    if (-not $Statuses -or $Statuses.Count -eq 0) {
        Write-Host "`n  No Git repositories found in this folder." -ForegroundColor Yellow
        return
    }

    $syncedCount = ($Statuses | Where-Object { $_.Status -eq 'Synced' }).Count
    $attentionCount = $Statuses.Count - $syncedCount

    Write-Host ""
    Write-Host "  Total: $($Statuses.Count)   |   " -NoNewline -ForegroundColor White
    Write-Host "Synced: $syncedCount" -NoNewline -ForegroundColor Green
    Write-Host "   |   " -NoNewline -ForegroundColor White
    Write-Host "Needs Attention: $attentionCount" -ForegroundColor $(if ($attentionCount -gt 0) { 'Yellow' } else { 'Green' })
    Write-Host ""

    # Header
    $header = "  {0,-4} {1,-26} {2,-16} {3,-20} {4,-7} {5,-11}" -f '#', 'Project', 'Branch', 'Status', 'Dirty', 'Ahead/Beh'
    Write-Host $header -ForegroundColor Gray
    Write-Host ("  " + ("-" * 86)) -ForegroundColor DarkGray

    for ($i = 0; $i -lt $Statuses.Count; $i++) {
        $r = $Statuses[$i]
        $num = $i + 1
        $projName = if ($r.RelPath.Length -gt 25) { "..." + $r.RelPath.Substring($r.RelPath.Length - 22) } else { $r.RelPath }
        $branchName = if ($r.Branch.Length -gt 15) { $r.Branch.Substring(0, 12) + "..." } else { $r.Branch }
        $dirtyStr = if ($r.DirtyCount -gt 0) { "$($r.DirtyCount) chg" } else { "-" }
        $abStr = if ($r.HasUpstream) { "+$($r.Ahead) / -$($r.Behind)" } else { "n/a" }

        $prefix = "  {0,-4} {1,-26} {2,-16} " -f $num, $projName, $branchName
        Write-Host $prefix -NoNewline -ForegroundColor White
        Write-Host ("{0,-20} " -f $r.Status) -NoNewline -ForegroundColor $r.Color
        Write-Host ("{0,-7} {1,-11}" -f $dirtyStr, $abStr) -ForegroundColor Gray
    }
    Write-Host ""
}

function Invoke-ProjectMenu {
    param([object]$Repo)

    while ($true) {
        Write-Host "`n--- $($Repo.RelPath) [$($Repo.Branch)] ---" -ForegroundColor Cyan
        Write-Host "Path:   $($Repo.Path)" -ForegroundColor DarkGray
        Write-Host "Status: $($Repo.Status) (Dirty: $($Repo.DirtyCount), Ahead: $($Repo.Ahead), Behind: $($Repo.Behind))" -ForegroundColor $Repo.Color
        Write-Host ""
        Write-Host "  [1] Stage all, Commit & Push to GitHub"
        Write-Host "  [2] Push existing commits to GitHub"
        Write-Host "  [3] Pull latest from GitHub"
        Write-Host "  [4] Show git status details"
        Write-Host "  [5] Open folder in Explorer"
        Write-Host "  [6] Mark as unnecessary (ignore permanently)"
        Write-Host "  [7] Initialize & Publish to GitHub (via gh)"
        Write-Host "  [B] Back to project list"
        Write-Host ""

        $choice = (Read-Host "Choose an action").Trim().ToUpper()
        switch ($choice) {
            '1' {
                $msg = Read-Host "Commit message (leave blank to cancel)"
                if ([string]::IsNullOrWhiteSpace($msg)) {
                    Write-Host "Cancelled." -ForegroundColor DarkGray
                    continue
                }
                Write-Host "Staging and committing..." -ForegroundColor Cyan
                & git -C $Repo.Path add -A
                & git -C $Repo.Path commit -m $msg
                if ($LASTEXITCODE -eq 0) {
                    Write-Host "Pushing to GitHub..." -ForegroundColor Cyan
                    if ($Repo.HasUpstream) {
                        & git -C $Repo.Path push
                    } else {
                        & git -C $Repo.Path push -u origin $Repo.Branch
                    }
                }
                Read-Host "`nPress Enter to continue"
                return $true
            }
            '2' {
                Write-Host "Pushing to GitHub..." -ForegroundColor Cyan
                if ($Repo.HasUpstream) {
                    & git -C $Repo.Path push
                } else {
                    & git -C $Repo.Path push -u origin $Repo.Branch
                }
                Read-Host "`nPress Enter to continue"
                return $true
            }
            '3' {
                Write-Host "Pulling from GitHub..." -ForegroundColor Cyan
                & git -C $Repo.Path pull
                Read-Host "`nPress Enter to continue"
                return $true
            }
            '4' {
                Write-Host ""
                & git -C $Repo.Path status -s -b
            }
            '5' {
                Start-Process explorer.exe -ArgumentList $Repo.Path
            }
            '6' {
                Add-IgnoredPath -RelPath $Repo.RelPath
                Write-Host "Marked '$($Repo.RelPath)' as unnecessary in config.json." -ForegroundColor DarkGray
                Start-Sleep -Seconds 1
                return $true
            }
            '7' {
                if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
                    Write-Host "GitHub CLI ('gh') not found. Install it from https://cli.github.com/" -ForegroundColor Red
                    Read-Host "`nPress Enter to continue"
                    continue
                }
                $defaultName = $Repo.Name -replace '\s+', '-'
                $repoName = Read-Host "GitHub repo name [$defaultName]"
                if ([string]::IsNullOrWhiteSpace($repoName)) { $repoName = $defaultName }
                $vis = (Read-Host "Visibility: [P]rivate (default) or p[U]blic").Trim().ToUpper()
                $visFlag = if ($vis -eq 'U') { '--public' } else { '--private' }
                $msg = Read-Host "Initial commit message [Initial commit]"
                if ([string]::IsNullOrWhiteSpace($msg)) { $msg = 'Initial commit' }

                if ($Repo.Status -eq 'No Git Repo') {
                    & git -C $Repo.Path init
                    & git -C $Repo.Path branch -M main
                }
                $hasHead = $false
                & git -C $Repo.Path rev-parse --verify HEAD 2>$null | Out-Null
                if ($LASTEXITCODE -eq 0) { $hasHead = $true }
                $dirty = @(& git -C $Repo.Path status --porcelain 2>$null)
                if (-not $hasHead -or $dirty.Count -gt 0) {
                    & git -C $Repo.Path add -A
                    if (-not $hasHead -and $dirty.Count -eq 0) {
                        & git -C $Repo.Path commit --allow-empty -m $msg
                    } else {
                        & git -C $Repo.Path commit -m $msg
                    }
                }
                Push-Location $Repo.Path
                try {
                    & gh repo create $repoName $visFlag --source=. --remote=origin --push
                } finally {
                    Pop-Location
                }
                Read-Host "`nPress Enter to continue"
                return $true
            }
            'B' {
                return $false
            }
            default {
                Write-Host "Invalid option." -ForegroundColor Red
            }
        }
    }
}

# --- Main ---
if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Write-Host "Error: 'git' was not found in your PATH. Please install Git for Windows." -ForegroundColor Red
    Read-Host "Press Enter to exit"
    exit 1
}

if (-not $RootPath) {
    $RootPath = Get-SavedRootPath
    if (-not $RootPath) {
        $RootPath = Prompt-ForRootPath
    }
} else {
    $RootPath = (Resolve-Path -Path $RootPath).Path
}

$doFetch = -not $NoFetch

while ($true) {
    Write-Host "`nScanning '$RootPath' for Git repositories..." -ForegroundColor Cyan
    if ($doFetch) {
        Write-Host "Fetching remote status from GitHub in parallel..." -ForegroundColor DarkGray
    }

    $repoPaths = @(Find-GitRepositories -BaseDir $RootPath)
    $statuses = @(Get-RepoStatuses -RepoPaths $repoPaths -BaseDir $RootPath -DoFetch $doFetch)

    Show-RepoTable -Statuses $statuses -BaseDir $RootPath -Fetched $doFetch

    Write-Host "Actions: [1-$($statuses.Count)] Manage project  |  [R] Refresh (fetch)  |  [L] Local refresh  |  [C] Change folder  |  [X] Exit" -ForegroundColor DarkCyan
    $action = (Read-Host "Select").Trim().ToUpper()

    if ($action -eq 'X' -or $action -eq 'Q') {
        break
    } elseif ($action -eq 'R') {
        $doFetch = $true
        continue
    } elseif ($action -eq 'L') {
        $doFetch = $false
        continue
    } elseif ($action -eq 'C') {
        $RootPath = Prompt-ForRootPath
        continue
    } elseif ($action -match '^\d+$') {
        $idx = [int]$action - 1
        if ($idx -ge 0 -and $idx -lt $statuses.Count) {
            [void](Invoke-ProjectMenu -Repo $statuses[$idx])
        } else {
            Write-Host "Number out of range." -ForegroundColor Red
            Start-Sleep -Seconds 1
        }
    }
}
