using System.Windows;
using System.Windows.Media;

namespace GitHubSyncMonitor;

public enum SyncState
{
    Synced,
    Uncommitted,
    Ahead,
    Behind,
    Diverged,
    NoUpstream,
    NoRemote,
    NoGit,
    Ignored,
    Error
}

public sealed class RepoStatus
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public required string RelativePath { get; init; }
    public required string Branch { get; init; }
    public string RemoteUrl { get; init; } = string.Empty;
    public SyncState State { get; init; }
    public required string StatusText { get; init; }
    public int DirtyCount { get; init; }
    public int AheadCount { get; init; }
    public int BehindCount { get; init; }
    public bool HasRemote { get; init; }
    public bool HasUpstream { get; init; }
    public bool FetchFailed { get; init; }

    public bool NeedsAttention => State != SyncState.Synced && State != SyncState.Ignored;
    public bool IsIgnored => State == SyncState.Ignored;
    public string DirtyText => DirtyCount > 0 ? $"{DirtyCount} chg" : "-";
    public string AheadBehindText => State is SyncState.NoGit or SyncState.Ignored ? "-" : (HasUpstream ? $"+{AheadCount} / -{BehindCount}" : "n/a");

    public bool CanPush => State is not (SyncState.NoGit or SyncState.Ignored) && HasRemote && (AheadCount > 0 || !HasUpstream);
    public bool CanPull => State is not (SyncState.NoGit or SyncState.Ignored) && HasRemote && HasUpstream && BehindCount > 0;
    public bool CanCommitAndPush => State is not (SyncState.NoGit or SyncState.Ignored) && HasRemote && DirtyCount > 0;
    public bool CanPublishToGitHub => State is SyncState.NoGit or SyncState.NoRemote;

    public Brush BadgeForeground => State switch
    {
        SyncState.Synced => GetThemeBrush("BadgeSyncedFgBrush", "#3FB950"),
        SyncState.Uncommitted => GetThemeBrush("BadgeUncommittedFgBrush", "#D29922"),
        SyncState.Ahead => GetThemeBrush("BadgeAheadFgBrush", "#58A6FF"),
        SyncState.Behind => GetThemeBrush("BadgeBehindFgBrush", "#BC8CFF"),
        SyncState.Diverged => GetThemeBrush("BadgeDivergedFgBrush", "#F85149"),
        SyncState.NoUpstream or SyncState.NoRemote => GetThemeBrush("BadgeNoUpstreamFgBrush", "#E3B341"),
        SyncState.NoGit => GetThemeBrush("BadgeNoGitFgBrush", "#FF7B72"),
        SyncState.Ignored => GetThemeBrush("BadgeIgnoredFgBrush", "#8B949E"),
        _ => GetThemeBrush("BadgeDivergedFgBrush", "#F85149")
    };

    public Brush BadgeBackground => State switch
    {
        SyncState.Synced => GetThemeBrush("BadgeSyncedBgBrush", "#163322"),
        SyncState.Uncommitted => GetThemeBrush("BadgeUncommittedBgBrush", "#33270D"),
        SyncState.Ahead => GetThemeBrush("BadgeAheadBgBrush", "#132A4A"),
        SyncState.Behind => GetThemeBrush("BadgeBehindBgBrush", "#2B1C42"),
        SyncState.Diverged => GetThemeBrush("BadgeDivergedBgBrush", "#3D1418"),
        SyncState.NoUpstream or SyncState.NoRemote => GetThemeBrush("BadgeNoUpstreamBgBrush", "#33270D"),
        SyncState.NoGit => GetThemeBrush("BadgeNoGitBgBrush", "#3D1418"),
        SyncState.Ignored => GetThemeBrush("BadgeIgnoredBgBrush", "#21262D"),
        _ => GetThemeBrush("BadgeDivergedBgBrush", "#3D1418")
    };

    private static Brush GetThemeBrush(string resourceKey, string fallbackHex)
    {
        if (Application.Current?.TryFindResource(resourceKey) is Brush brush)
        {
            return brush;
        }

        var fallback = (SolidColorBrush)new BrushConverter().ConvertFromString(fallbackHex)!;
        fallback.Freeze();
        return fallback;
    }
}
