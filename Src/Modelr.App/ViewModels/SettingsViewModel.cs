using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Core.Connection;
using Modelr.Platform;

namespace Modelr.App.ViewModels;

/// <summary>One connection detail: what is typed, and what is wrong with it.</summary>
public sealed partial class FieldViewModel(string value) : ObservableObject
{
    [ObservableProperty]
    public partial string Value { get; set; } = value;

    [ObservableProperty]
    public partial string? Problem { get; set; }
}

/// <summary>The connection to the Mac: its details, and the steps that set it up.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private SshConfigChange? _planned;

    public SettingsViewModel(AppHost host)
    {
        _host = host;
        ConnectionSettings saved = host.Settings.Connection;
        SshChoices = host.Ssh.Find();
        // Something sensible to start from, but only what is really on this PC.
        SshChoice? first = SshChoices.Count > 0 ? SshChoices[0] : null;
        Address = new(saved.Address);
        SshPort = new(saved.SshPort.ToString(CultureInfo.InvariantCulture));
        User = new(saved.User);
        Alias = new(saved.Alias);
        KeyFile = new(saved.KeyFile);
        SshProgram = new(saved.SshProgram.Length > 0 ? saved.SshProgram : first?.Program ?? "");
        SshConfig = new(saved.SshConfig.Length > 0 ? saved.SshConfig : first?.Config ?? "");
        AgentPort = new(saved.AgentPort.ToString(CultureInfo.InvariantCulture));
        SelectedSsh = SshChoices.FirstOrDefault(c => c.Program == SshProgram.Value);
    }

    public FieldViewModel Address { get; }

    public FieldViewModel SshPort { get; }

    public FieldViewModel User { get; }

    public FieldViewModel Alias { get; }

    public FieldViewModel KeyFile { get; }

    public FieldViewModel SshProgram { get; }

    public FieldViewModel SshConfig { get; }

    public FieldViewModel AgentPort { get; }

    public IReadOnlyList<SshChoice> SshChoices { get; }

    [ObservableProperty]
    public partial SshChoice? SelectedSsh { get; set; }

    /// <summary>How the last step went.</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsProblem { get; private set; }

    /// <summary>What Create alias would add, waiting for a yes.</summary>
    [ObservableProperty]
    public partial string? AliasPreview { get; private set; }

    partial void OnSelectedSshChanged(SshChoice? value)
    {
        if (value is null || value.Program == SshProgram.Value)
            return;
        SshProgram.Value = value.Program;
        SshConfig.Value = value.Config;
    }

    [RelayCommand]
    private void Save()
    {
        if (TrySave() is not null)
            Say("Saved.");
    }

    [RelayCommand]
    private void PlanAlias()
    {
        if (TrySave() is { } settings && Plan(settings) is { } change)
            Offer(change, "This goes at the end of your SSH config. Nothing else in it changes, and a backup is made first.");
    }

    [RelayCommand]
    private void AddAlias()
    {
        if (_planned is not { } change)
            return;
        _host.Log.UserAction("create the alias");
        ClosePreview();
        try
        {
            _host.Ssh.WriteAlias(_host.Settings.Connection, change);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Say("The SSH config couldn't be changed: " + exception.Message, problem: true);
            return;
        }
        _host.Link.Use(_host.Settings.Connection);
        Say($"Done. You can now use: ssh {_host.Settings.Connection.Alias}");
    }

    [RelayCommand]
    private void CancelAlias()
    {
        ClosePreview();
        Say("Nothing was changed.");
    }

    [RelayCommand]
    private async Task CreateKey()
    {
        if (KeyFile.Value.Length == 0 && Path.GetDirectoryName(SshConfig.Value) is { Length: > 0 } folder)
            KeyFile.Value = Path.Combine(folder, "modelr_ed25519");
        if (TrySave() is not { } settings)
            return;
        // The alias has to name the key, or it would be made and never used.
        if (ReadPlan(settings) is not { } change)
            return;
        if (change is { Problem: null, AlreadyThere: false })
        {
            Offer(change, "First the alias has to know about the key. Add this, then click Create key again.");
            return;
        }
        _host.Log.UserAction("create a key");
        Say("Working...");
        string? problem = await _host.Ssh.CreateKeyAsync(settings, CancellationToken.None);
        Say(problem ?? "Type the Mac's password in the window that opened. Then click Test connection.", problem is not null);
    }

    [RelayCommand]
    private async Task Test()
    {
        if (TrySave() is not { } settings)
            return;
        _host.Log.UserAction("test the connection");
        Say("Trying...");
        string? problem = await _host.Ssh.TestAsync(settings, CancellationToken.None);
        if (problem is null)
            _host.Link.Use(settings);
        Say(problem ?? "It works: this PC can sign in to the Mac by itself.", problem is not null);
    }

    [RelayCommand]
    private void OpenTerminal()
    {
        if (TrySave() is not { } settings)
            return;
        _host.Log.UserAction("connect via SSH");
        string? problem = _host.Ssh.OpenTerminal(settings);
        Say(problem ?? "Opened a terminal.", problem is not null);
    }

    [RelayCommand]
    private void InstallAgent()
    {
        if (TrySave() is not { } settings)
            return;
        _host.Log.UserAction("install the agent");
        string? problem = _host.Ssh.InstallAgent(settings);
        Say(problem ?? "The window that opened shows what it will do, and asks first.", problem is not null);
    }

    /// <summary>Checks and saves what is typed. Null if something is wrong, which is then shown beside it.</summary>
    private ConnectionSettings? TrySave()
    {
        ClosePreview();
        var settings = new ConnectionSettings
        {
            Address = Address.Value.Trim(),
            SshPort = Number(SshPort),
            User = User.Value.Trim(),
            Alias = Alias.Value.Trim(),
            KeyFile = KeyFile.Value.Trim(),
            SshProgram = SshProgram.Value.Trim(),
            SshConfig = SshConfig.Value.Trim(),
            AgentPort = Number(AgentPort),
        };
        IReadOnlyDictionary<string, string> problems = ConnectionRules.Problems(settings);
        foreach ((string name, FieldViewModel field) in Fields())
            field.Problem = problems.GetValueOrDefault(name);
        if (problems.Count > 0)
        {
            Say("Some details need attention first.", problem: true);
            return null;
        }
        if (_host.Change(s => s with { Connection = settings }) is { } unsaved)
        {
            Say(unsaved, problem: true);
            return null;
        }
        return settings;
    }

    private IEnumerable<(string, FieldViewModel)> Fields() =>
    [
        (nameof(Address), Address), (nameof(SshPort), SshPort), (nameof(User), User), (nameof(Alias), Alias), (nameof(KeyFile), KeyFile),
        (nameof(SshProgram), SshProgram), (nameof(SshConfig), SshConfig), (nameof(AgentPort), AgentPort),
    ];

    private SshConfigChange? Plan(ConnectionSettings settings)
    {
        if (ReadPlan(settings) is not { } change)
            return null;
        if (change.Problem is null && !change.AlreadyThere)
            return change;
        Say(change.Problem ?? "The alias is already there and up to date.", change.Problem is not null);
        return null;
    }

    private SshConfigChange? ReadPlan(ConnectionSettings settings)
    {
        try
        {
            return _host.Ssh.PlanAlias(settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Say("The SSH config couldn't be read: " + exception.Message, problem: true);
        }
        return null;
    }

    private void Offer(SshConfigChange change, string message)
    {
        _planned = change;
        AliasPreview = change.Section;
        Say(message);
    }

    private void ClosePreview()
    {
        _planned = null;
        AliasPreview = null;
    }

    private void Say(string message, bool problem = false) => (Message, IsProblem) = (message, problem);

    private static int Number(FieldViewModel field) =>
        int.TryParse(field.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
}
