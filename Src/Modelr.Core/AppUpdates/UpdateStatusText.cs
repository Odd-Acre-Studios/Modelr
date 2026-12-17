namespace Modelr.Core.AppUpdates;

/// <summary>What the Settings tab says about updates, and whether its buttons apply.</summary>
public sealed record UpdateStatusText(string Text, bool CanCheck, bool CanInstall)
{
    public static UpdateStatusText From(AppUpdateState state)
    {
        string version = state.Version is { } v ? " v" + v : "";
        return state.Status switch
        {
            AppUpdateStatus.Disabled => new("Updates are off in copies run from the code (only the installed app updates).", false, false),
            AppUpdateStatus.Idle => new("Checks shortly after launch and every hour.", true, false),
            AppUpdateStatus.Checking => new("Checking for updates...", false, false),
            AppUpdateStatus.NotAvailable => new("You're up to date.", true, false),
            AppUpdateStatus.Available => new($"Update{version} found - downloading...", false, false),
            AppUpdateStatus.Downloading => new($"Downloading update{version}... {state.Percent ?? 0}%", false, false),
            AppUpdateStatus.Downloaded => new($"Update{version} is ready. It installs when you quit, or restart now.", false, true),
            AppUpdateStatus.Error => new("The update check failed. Try again, or it retries within the hour.", true, false),
            _ => new("", true, false),
        };
    }
}
