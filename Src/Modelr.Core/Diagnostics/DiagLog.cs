namespace Modelr.Core.Diagnostics;

public enum DiagLevel
{
    Info,
    Warn,
    Error,
}

/// <summary>Where log lines go. They arrive already redacted.</summary>
public interface IDiagSink
{
    void Write(DiagLevel level, string scope, string message);
}

/// <summary>Every line Modelr logs, as a typed method, so the wording is in one place and all of it is redacted.</summary>
public sealed class DiagLog(IDiagSink sink, LogRedactor redactor)
{
    public void AgentStarted(string version, int port) => Info("Agent", $"v{version} started on port {port}");

    public void AgentStopped() => Info("Agent", "stopped");

    public void SettingsUnreadable(string error) => Warn("Agent", "settings couldn't be read, so the defaults are used: " + error);

    public void Crashed(string where, Exception error) => Emit(DiagLevel.Error, "Crash", where + ": " + error);

    /// <summary>A warning or error from ASP.NET Core itself.</summary>
    public void Framework(DiagLevel level, string source, string message) => Emit(level, source, message);

    public void ModuleFound(string id) => Info("Modules", "found " + id);

    public void ModuleUnavailable(string id, string problem) => Warn("Modules", id + " is unavailable: " + problem);

    public void JobQueued(string id, string module, string kind) => Info("Jobs", $"{id} queued ({kind} {module})");

    public void JobStarted(string id, string module) => Info("Jobs", $"{id} started ({module})");

    public void JobFinished(string id, string state, string? message, int? highestHeat = null) => Info("Jobs",
        $"{id} {state}" + (message is null ? "" : ": " + message) + (highestHeat is null ? "" : $" (highest heat level {highestHeat})"));

    public void HeatChanged(int? from, int? to) =>
        Info("Health", $"heat level went from {from?.ToString() ?? "unknown"} to {to?.ToString() ?? "unknown"}");

    public void SecretSaved(string name) => Info("Secrets", $"saved the {name} secret");

    public void FileDeleted(string name) => Info("Files", "deleted " + name);

    public void UpdateStarted(string version) => Info("Update", "downloading v" + version);

    public void UpdateReady(string version) => Info("Update", $"v{version} is ready; restarting into it");

    public void UpdateConfirmed(string version) => Info("Update", $"v{version} is working");

    public void UpdateFailed(string error) => Warn("Update", error);

    public void JobsInterrupted(int count) => Warn("Jobs", $"{count} job(s) were running when the agent last stopped");

    /// <summary>A module's own error, whole: the job shows only a short message.</summary>
    public void ModuleError(string module, Exception error) => Emit(DiagLevel.Error, "Jobs", module + " had an error: " + error);

    public void QueuePaused(string reason) => Info("Queue", "paused: " + reason);

    public void QueueResumed() => Info("Queue", "resumed");

    public void ProgramsLeft(int count) => Warn("Jobs", $"stopped {count} program(s) a job left running");

    public void ProgramsStuck(string ids) => Emit(DiagLevel.Error, "Jobs", "couldn't stop process " + ids);

    // The app.

    public LogRedactor Redactor => redactor;

    public void AppStarted(string version, bool devCopy) => Info("App", $"v{version} started" + (devCopy ? " (run from the code)" : ""));

    public void AppStopped() => Info("App", "stopped");

    /// <summary>The window couldn't answer for a while: something did too much on its thread.</summary>
    public void WindowBusy(TimeSpan time) => Warn("App", $"the window was busy for {time.TotalSeconds:0.0} s");

    public void SettingsNotSaved(string error) => Warn("App", "settings couldn't be saved: " + error);

    public void LinkChanged(string state, string? detail) => Info("Link", state + (detail is null ? "" : ": " + detail));

    public void AliasWritten(string backup) => Info("Link", "wrote the alias to the SSH config; the file as it was is in " + backup);

    public void UserAction(string what) => Info("User", what);

    public void AppUpdatesOff() => Info("Updates", "not an installed copy; updates are off");

    public void AppUpdateFound(string version) => Info("Updates", $"found v{version}; downloading");

    public void AppUpdateDownloaded(string version) => Info("Updates", $"v{version} downloaded; installs on quit");

    public void AppUpdateInstalling(string version) => Info("Updates", "restarting into v" + version);

    public void AppUpdateFailed(string error) => Warn("Updates", "check failed: " + error);

    private void Info(string scope, string message) => Emit(DiagLevel.Info, scope, message);

    private void Warn(string scope, string message) => Emit(DiagLevel.Warn, scope, message);

    private void Emit(DiagLevel level, string scope, string message) => sink.Write(level, scope, redactor.Redact(message));
}
