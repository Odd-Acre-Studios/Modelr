using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Client;
using Modelr.Client.Lab;
using Modelr.Core.Api;

namespace Modelr.App.ViewModels.Lab;

/// <summary>
/// The Fight lab: a hero put together with the game's own rules, a question about it, and the fights that answer it. All of it
/// comes from what the build describes.
/// </summary>
public sealed partial class LabViewModel : ObservableObject
{
    private static readonly (LabAsk Ask, string Name, string About)[] Asks =
    [
        (LabAsk.Quick, "How good is it?", "One hero, as it is"),
        (LabAsk.Best, "Which gear is best?", "Tries every mix of the pieces you tick"),
        (LabAsk.Worth, "What is a bonus worth?", "Adds one good roll of each"),
        (LabAsk.Step, "Step through a number", "A bonus or a rule, from low to high"),
        (LabAsk.Compare, "Compare heroes", "Side by side"),
    ];

    private readonly AppHost _host;
    private readonly LabSession _session;
    private ModuleView? _module;
    private bool _connected;
    private bool _resumed;

    public LabViewModel(AppHost host)
    {
        (_host, _session) = (host, host.Lab);
        Gear = new LabGearViewModel(_session);
        Goals = new LabGoalsViewModel(_session);
        Talents = new LabTalentsViewModel(_session);
        Skills = new LabSkillsViewModel(_session);
        Rules = new LabRulesViewModel(_session);
        Question = new LabQuestionViewModel(_session);
        Fights = new LabFightsViewModel(_session);
        Results = new LabResultsViewModel();
        From = new(choice =>
        {
            if (_session.Heroes.FirstOrDefault(h => h.Name == choice.Id) is { } hero)
                _ = _session.StartFromAsync(hero);
        });
        Questions = [.. Asks.Select(a => new LabChip(a.Ask.ToString(), a.Name, on => _ = _session.ChangeAsync(s => s with { Ask = a.Ask })) { Detail = a.About })];
        _session.Changed += Show;
    }

    /// <summary>Asks for the jobs afresh: some may have finished before they were waited for.</summary>
    public Action? JobsWanted { get; init; }

    public Action? ShowQueue { get; init; }

    public Func<Task<string?>>? AskForBuild { get; set; }

    public Func<Task<string?>>? AskForSave { get; set; }

    public Func<string, Task>? Copy { get; set; }

    public Func<Task<string?>>? Paste { get; set; }

    public LabGearViewModel Gear { get; }

    public LabGoalsViewModel Goals { get; }

    public LabTalentsViewModel Talents { get; }

    public LabSkillsViewModel Skills { get; }

    public LabRulesViewModel Rules { get; }

    public LabQuestionViewModel Question { get; }

    public LabFightsViewModel Fights { get; }

    public LabResultsViewModel Results { get; }

    public IReadOnlyList<LabChip> Questions { get; }

    /// <summary>Which hero to start from.</summary>
    public LabPick<LabChoice> From { get; }

    public ObservableCollection<LabNumberView> Numbers { get; } = [];

    [ObservableProperty]
    public partial bool HasBuild { get; private set; }

    [ObservableProperty]
    public partial string BuildTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string BuildAbout { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChooseBuildCommand))]
    public partial bool IsOpening { get; private set; }

    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>Why the hero couldn't exist in the game.</summary>
    [ObservableProperty]
    public partial string? HeroProblem { get; private set; }

    /// <summary>What was done, such as that something was copied.</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial string KeepName { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForgetHeroCommand))]
    public partial bool IsKept { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup))]
    public partial bool IsResults { get; private set; }

    public bool IsSetup => !IsResults;

    [ObservableProperty]
    public partial string Setups { get; private set; } = "";

    [ObservableProperty]
    public partial string Levels { get; private set; } = "";

    [ObservableProperty]
    public partial string FightCount { get; private set; } = "";

    [ObservableProperty]
    public partial string Takes { get; private set; } = "";

    [ObservableProperty]
    public partial string OffBy { get; private set; } = "";

    /// <summary>What to know before running, one a line.</summary>
    [ObservableProperty]
    public partial string Notes { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(MoreFightsCommand))]
    public partial bool IsSending { get; private set; }

    /// <summary>How sending goes.</summary>
    [ObservableProperty]
    public partial string Sending { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowResultsCommand))]
    public partial bool HasRun { get; private set; }

    private bool CanChooseBuild => !IsOpening;

    private bool CanRun => !IsSending && _connected && _module is { State: ModuleState.Ready, Description: not null } && _session.CanRun;

    private bool CanAddFights => CanRunMore && _connected && !IsSending && _module?.Description is not null;

    private bool CanRunMore => _session.Run is { IsDone: true, Fights: < 4000 } run && run.Build == _session.Build?.Title;

    private bool CanStop => _connected && _session.Run is { IsDone: false };

    /// <summary>Opens what was open last time, the first time the page is shown.</summary>
    public async Task OpenedAsync()
    {
        if (_resumed)
            return;
        _resumed = true;
        IsOpening = true;
        await _session.ResumeAsync(CancellationToken.None);
        IsOpening = false;
        IsResults = _session.Run is { IsDone: false };
        JobsWanted?.Invoke();
    }

    public void ShowConnected(bool connected)
    {
        _connected = connected;
        ShowRunning();
    }

    public void ShowModules(IReadOnlyList<ModuleView> modules)
    {
        _module = modules.FirstOrDefault(m => m.Id == LabRunner.Module);
        ShowRunning();
    }

    /// <summary>Takes in what the Mac has finished.</summary>
    public async Task CollectAsync(AgentClient client, JobsView jobs)
    {
        Results.ShowProgress(jobs);
        await _host.Agent.AskAsync(_ => _session.CollectAsync(client, jobs, CancellationToken.None));
    }

    [RelayCommand(CanExecute = nameof(CanChooseBuild))]
    private async Task ChooseBuild()
    {
        if (AskForBuild is null || await AskForBuild() is not { } path)
            return;
        _host.Log.UserAction("open a build in the Fight lab");
        IsOpening = true;
        Message = "";
        await _session.OpenAsync(path, CancellationToken.None);
        IsOpening = false;
        JobsWanted?.Invoke();
    }

    [RelayCommand]
    private async Task OpenSave()
    {
        if (AskForSave is not null && await AskForSave() is { } path && await _session.ImportAsync(path))
            Message = "This is the hero from that save. Its spare gear is under Which gear is best?";
    }

    [RelayCommand]
    private async Task KeepHero()
    {
        if (!await _session.KeepAsync(KeepName))
            return;
        Message = $"{KeepName.Trim()} is kept on this PC.";
        KeepName = "";
    }

    [RelayCommand(CanExecute = nameof(IsKept))]
    private Task ForgetHero()
    {
        Message = $"{_session.Setup.Start.Name} is no longer kept. It is still here until you choose another.";
        return _session.ForgetAsync(_session.Setup.Start.Name);
    }

    [RelayCommand]
    private async Task CopySetup()
    {
        if (Copy is null)
            return;
        await Copy(_session.Setup.Write());
        Message = "The setup is copied. Paste it here on another day, or send it to someone.";
    }

    [RelayCommand]
    private async Task PasteSetup()
    {
        if (Paste is not null && await _session.PasteAsync(await Paste()))
            Message = "This is the setup you pasted.";
    }

    [RelayCommand]
    private async Task StartOver()
    {
        Message = "Everything is as the build starts. Copy setup would have kept it.";
        await _session.StartOverAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task Run() => SendAsync(client => _session.StartAsync(client, _module!.Description!, say => Sending = say, CancellationToken.None));

    [RelayCommand(CanExecute = nameof(CanAddFights))]
    private Task MoreFights() => SendAsync(client => _session.MoreAsync(client, _module!.Description!, say => Sending = say, CancellationToken.None));

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task StopRun()
    {
        await _session.StopAsync();
        JobsWanted?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(HasRun))]
    private void ShowResults() => IsResults = true;

    [RelayCommand]
    private void ChangeSetup() => IsResults = false;

    [RelayCommand]
    private void OpenQueue() => ShowQueue?.Invoke();

    [RelayCommand]
    private async Task CopyResults()
    {
        if (Copy is null || _session.Run is not { } run)
            return;
        await Copy(run.Text());
        Message = "The results are copied.";
    }

    private async Task SendAsync(Func<AgentClient, Task<bool>> send)
    {
        IsSending = true;
        Message = "";
        Answer<bool> sent = await _host.Agent.AskAsync(send);
        (IsSending, Sending) = (false, "");
        if (sent.Lost)
            Problem = "The connection was lost before everything was sent.";
        else if (sent.Problem is { } problem)
            Problem = problem;
        else if (sent.Value)
            IsResults = true;
        // Something may have been queued even if it then went wrong.
        IsResults |= _session.Run is { IsDone: false };
        JobsWanted?.Invoke();
    }

    /// <summary>Everything, as the session has it now.</summary>
    private void Show()
    {
        Problem = _session.Problem;
        HasBuild = _session.Build is not null;
        HasRun = _session.Run is not null;
        if (_session.Run is { } run)
            Results.Show(run);
        if (_session.Build is not { } build)
        {
            ShowRunning();
            return;
        }
        LabGuide guide = build.Guide;
        LabSetup setup = _session.Setup;
        BuildTitle = build.Title;
        static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";
        BuildAbout = $"From {Path.GetFileName(build.Path)}: {Count(guide.Items.Count, "kind")} of gear, "
            + $"{Count(guide.Powers.Count, "power")}, {Count(guide.Talents.Count, "talent")}, {Count(guide.Skills.Count, "skill")} and {Count(guide.Rules.Count, "rule")} to try out";
        foreach ((int i, LabChip question) in Questions.Index())
            question.Show(Asks[i].Ask == setup.Ask);
        LabChoice[] heroes = [.. _session.Heroes.Select(h => new LabChoice(h.Name, h.Name))];
        if (heroes.All(h => h.Id != setup.Start.Name))
            heroes = [.. heroes, new LabChoice(setup.Start.Name, setup.Start.Name)];
        From.Show(heroes, heroes.FirstOrDefault(h => h.Id == setup.Start.Name));
        IsKept = _session.Kept.Any(h => h.Name == setup.Start.Name);
        HeroProblem = _session.Answer.Error.Length > 0 ? _session.Answer.Error : null;
        LabNumberView[] numbers = [.. _session.Answer.Numbers.Where(n => n.Main).Select(n => LabNumberView.Of(n, _session.Before))];
        if (HeroProblem is null && !Numbers.SequenceEqual(numbers))
        {
            Numbers.Clear();
            foreach (LabNumberView number in numbers)
                Numbers.Add(number);
        }
        Gear.Show();
        Goals.Show();
        Talents.Show();
        Skills.Show();
        Rules.Show();
        Question.Show();
        Fights.Show();
        ShowRunning();
    }

    /// <summary>The panel beside it: what a run would be, and what stands in the way.</summary>
    private void ShowRunning()
    {
        LabSetup setup = _session.Setup;
        Setups = _session.Plans.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        Levels = setup.Levels.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        FightCount = _session.Fights.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        Takes = _session.Fights == 0 ? "" : _session.Takes + (_session.IsTimed ? "" : ", a guess");
        OffBy = $"{LabScore.OffBy(setup.Fights)} points";
        Notes = string.Join("\n", NotesNow());
        RunCommand.NotifyCanExecuteChanged();
        MoreFightsCommand.NotifyCanExecuteChanged();
        StopRunCommand.NotifyCanExecuteChanged();
    }

    private IEnumerable<string> NotesNow()
    {
        if (!HasBuild)
            yield break;
        if (_session.PlansProblem is { } plans)
            yield return plans;
        if (HeroProblem is not null)
            yield return "The build doesn't allow this hero.";
        if (_session.Setup.Levels.Count == 0)
            yield return "Choose a level to fight at.";
        if (_session.GoalsMissed is > 0 and var missed)
            yield return missed == 1 ? "A goal isn't met." : $"{missed} goals aren't met.";
        if (!_connected)
            yield return "The Mac isn't connected.";
        else if (_module is not { State: ModuleState.Ready })
            yield return "The Mac can't play games yet: open Game playtest under Tools.";
    }
}
