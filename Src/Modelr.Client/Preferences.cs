using Modelr.Core.Diagnostics;
using Modelr.Core.Settings;

namespace Modelr.Client;

/// <summary>
/// The settings on this computer, changed from one place. The app and the command line can both be open: a change starts from
/// what is saved now, so neither undoes what the other changed.
/// </summary>
public sealed class Preferences
{
    private readonly IAppSettingsStore _store;
    private readonly DiagLog _log;

    public Preferences(IAppSettingsStore store, DiagLog log)
    {
        (_store, _log, Current) = (store, log, store.Load());
        HideDetails();
    }

    public AppSettings Current { get; private set; }

    /// <summary>They have changed, and are about to be saved. Given how they were.</summary>
    public event Action<AppSettings>? Changed;

    /// <summary>Changes the settings and saves them. Returns why they couldn't be saved, or null.</summary>
    public string? Change(Func<AppSettings, AppSettings> change)
    {
        using IDisposable? held = Hold();
        AppSettings before = Current;
        AppSettings next = change(_store.ChangedElsewhere() ?? before);
        if (next == before)
            return null;
        Current = next;
        HideDetails();
        Changed?.Invoke(before);
        try
        {
            _store.Save(next);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.SettingsNotSaved(exception.Message);
            return "The settings couldn't be saved: " + exception.Message;
        }
    }

    /// <summary>Keeps this Mac's details out of the log.</summary>
    private void HideDetails() => _log.Redactor.Hide([Current.Connection.Address, Current.Connection.User, Current.Connection.Alias]);

    private IDisposable? Hold()
    {
        try
        {
            return _store.Hold();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null; // saving says why, if that can't be done either
        }
    }
}
