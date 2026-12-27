using Modelr.Core.Diagnostics;
using Modelr.Core.Settings;

namespace Modelr.Client;

/// <summary>
/// The settings on this computer, changed from one place. The app and the command line can both be open: a change starts from
/// what is saved now, so neither undoes what the other changed.
/// </summary>
public sealed class Preferences(IAppSettingsStore store, DiagLog log)
{
    public AppSettings Current { get; private set; } = store.Load();

    /// <summary>They have changed, and are about to be saved. Given how they were.</summary>
    public event Action<AppSettings>? Changed;

    /// <summary>Changes the settings and saves them. Returns why they couldn't be saved, or null.</summary>
    public string? Change(Func<AppSettings, AppSettings> change)
    {
        using IDisposable? held = Hold();
        AppSettings before = Current;
        AppSettings next = change(store.ChangedElsewhere() ?? before);
        if (next == before)
            return null;
        Current = next;
        Changed?.Invoke(before);
        try
        {
            store.Save(next);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.SettingsNotSaved(exception.Message);
            return "The settings couldn't be saved: " + exception.Message;
        }
    }

    private IDisposable? Hold()
    {
        try
        {
            return store.Hold();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null; // saving says why, if that can't be done either
        }
    }
}
