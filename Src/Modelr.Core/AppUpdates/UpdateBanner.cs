namespace Modelr.Core.AppUpdates;

public enum UpdateBannerTone
{
    /// <summary>Blue: found or downloading.</summary>
    Info,

    /// <summary>Green, with "Restart &amp; install".</summary>
    Ready,

    /// <summary>Amber: the check failed.</summary>
    Warn,
}

/// <summary>The thin banner at the top of the window; null hides it.</summary>
public sealed record UpdateBanner(string Text, UpdateBannerTone Tone)
{
    public bool ShowInstall => Tone == UpdateBannerTone.Ready;

    public static UpdateBanner? From(AppUpdateState state)
    {
        string version = state.Version is { } v ? " v" + v : "";
        return state.Status switch
        {
            AppUpdateStatus.Available => new UpdateBanner($"Update{version} found - downloading...", UpdateBannerTone.Info),
            AppUpdateStatus.Downloading => new UpdateBanner($"Downloading update... {state.Percent ?? 0}%", UpdateBannerTone.Info),
            AppUpdateStatus.Downloaded => new UpdateBanner($"Update{version} ready to install.", UpdateBannerTone.Ready),
            AppUpdateStatus.Error => new UpdateBanner("Update check failed - will retry later.", UpdateBannerTone.Warn),
            _ => null,
        };
    }
}
