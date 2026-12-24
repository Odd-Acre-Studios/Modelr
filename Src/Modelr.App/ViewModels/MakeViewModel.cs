using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;
using Modelr.Platform;

namespace Modelr.App.ViewModels;

/// <summary>A module in the list, and whether it can be used.</summary>
public sealed class ModuleItemViewModel(ModuleView module)
{
    public ModuleView Module { get; } = module;

    public string Name => Module.Description?.Name ?? Module.Id;

    public string State => Module.State switch
    {
        ModuleState.Ready => "Ready",
        ModuleState.NeedsSetup => "Needs setting up",
        _ => "Unavailable",
    };

    /// <summary>Beside it in the rail: nothing when it is ready, so only what needs you stands out.</summary>
    public string Badge => Module.State switch
    {
        ModuleState.Ready => "",
        ModuleState.NeedsSetup => "Set up",
        _ => "Problem",
    };

    public bool NeedsAttention => Module.State != ModuleState.Ready;
}

/// <summary>One input of a module's form, built from its description. The module decides what it asks for.</summary>
public partial class InputViewModel(InputDescription input) : ObservableObject
{
    public InputDescription Input { get; } = input;

    public string Label => Input.Label + (Input.Required ? "" : " (optional)");

    [ObservableProperty]
    public partial string Value { get; set; } = input.Default ?? "";

    [ObservableProperty]
    public partial string? Problem { get; set; }

    /// <summary>Told when its value changes, so what depends on it can follow.</summary>
    public Action? Changed { get; set; }

    partial void OnValueChanged(string value)
    {
        ValueChanged();
        Changed?.Invoke();
    }

    protected virtual void ValueChanged()
    {
    }
}

/// <summary>
/// The file name of what is made. It suggests one, from the input file or the prompt, used when it is left empty; "Use
/// this name" puts the suggestion in the box to change, such as its ending.
/// </summary>
public sealed partial class NameInputViewModel(InputDescription input) : InputViewModel(input)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseSuggestion))]
    public partial string Suggestion { get; set; } = "";

    public bool CanUseSuggestion => Suggestion.Length > 0 && Value.Length == 0;

    protected override void ValueChanged() => OnPropertyChanged(nameof(CanUseSuggestion));

    [RelayCommand]
    private void UseSuggestion() => Value = Suggestion;
}

/// <summary>Text. The first one is the prompt, which can be several, one per line.</summary>
public sealed class TextInputViewModel(InputDescription input, bool isPrompt) : InputViewModel(input)
{
    public bool IsPrompt { get; } = isPrompt;

    public string Hint => IsPrompt ? "One per line, for several" : "";
}

public sealed class ChoiceInputViewModel(InputDescription input) : InputViewModel(input)
{
    public IReadOnlyList<string> Choices => Input.Choices;
}

/// <summary>
/// A file an input can take: one already on the Mac, or one on this PC, which is sent to the Mac when the job is queued.
/// Once sent it stays sent, so queuing again doesn't send it again.
/// </summary>
public sealed class FileChoice
{
    private FileChoice(FileView? onMac, string? onPc) => (OnMac, OnPc) = (onMac, onPc);

    public FileView? OnMac { get; private set; }

    public string? OnPc { get; }

    public string Name => OnMac?.Name ?? Path.GetFileName(OnPc!);

    /// <summary>Beside its name in the list.</summary>
    public string Where => OnPc is not null ? (OnMac is null ? "on this PC, sent when you make it" : "from this PC")
        : OnMac is { FromPc: true } ? "sent from this PC" : "";

    public bool NeedsSending => OnMac is null;

    public static FileChoice Mac(FileView file) => new(file, null);

    public static FileChoice Pc(string path) => new(null, path);

    public void Sent(FileView file) => OnMac = file;

    /// <summary>Its copy on the Mac was deleted: it is sent again when next used.</summary>
    public void Unsent() => OnMac = null;
}

/// <summary>A file: one of the results already on the Mac, or one chosen on this PC, of a type it takes.</summary>
public sealed partial class FileInputViewModel(InputDescription input, IEnumerable<FileChoice> choices, MakeViewModel make) : InputViewModel(input)
{
    public ObservableCollection<FileChoice> Files { get; } = [.. choices.Where(c => Takes(input, c.Name))];

    [ObservableProperty]
    public partial FileChoice? Chosen { get; set; }

    public string Takes() => string.Join(", ", Input.Accepts);

    public static bool Takes(InputDescription input, FileView file) => Takes(input, file.Name);

    public static bool Takes(InputDescription input, string name) =>
        input.Accepts.Contains(Path.GetExtension(name).TrimStart('.'), StringComparer.OrdinalIgnoreCase);

    /// <summary>Lists what can be chosen now: new ones join at the top, deleted ones go, and what is chosen stays if it can.</summary>
    public void Show(IEnumerable<FileChoice> choices)
    {
        List<FileChoice> now = [.. choices.Where(c => Takes(Input, c.Name))];
        foreach (FileChoice gone in Files.Where(f => !now.Contains(f)).ToList())
        {
            if (Chosen == gone)
                Chosen = null;
            Files.Remove(gone);
        }
        int at = 0;
        foreach (FileChoice choice in now.Where(c => !Files.Contains(c)))
            Files.Insert(at++, choice);
        Refresh();
    }

    public void Choose(FileChoice choice)
    {
        if (!Files.Contains(choice))
            Files.Insert(0, choice);
        Chosen = choice;
    }

    /// <summary>Its id on the Mac, or nothing until it is there.</summary>
    partial void OnChosenChanged(FileChoice? value)
    {
        Value = value?.OnMac?.Id ?? "";
        Changed?.Invoke(); // its name can be the start of the result's, even before it is on the Mac
    }

    /// <summary>Once a file from this PC has been sent, it goes in as the file on the Mac.</summary>
    public void Refresh() => Value = Chosen?.OnMac?.Id ?? "";

    [RelayCommand]
    private Task SendFromPc() => make.ChooseFromPcAsync(this);
}

/// <summary>One model a module can use, what it is, and whether it is set up on the Mac.</summary>
public sealed class ModelChoiceViewModel(ModelDescription model, ModelView? view)
{
    public ModelDescription Model { get; } = model;

    public string Id => Model.Id;

    public string Name => Model.Name;

    public string About => Model.About ?? "";

    public IReadOnlyList<ModelFact> Facts => Model.Facts;

    /// <summary>What it needs as well. An older agent doesn't say: then it counts as set up whenever its module is.</summary>
    public IReadOnlyList<RequirementView> Missing { get; } = view?.Missing ?? [];

    public bool IsReady => Missing.Count == 0;

    public string State => IsReady
        ? "Set up"
        : "Needs setting up, about " + Sizes.Bytes(Missing.Sum(r => r.DownloadBytes));
}

/// <summary>Choosing a module, filling in its form, and queuing it, or setting it up first.</summary>
public sealed partial class MakeViewModel(AppHost host) : ObservableObject
{
    private IReadOnlyList<FileView> _files = [];

    // The files chosen on this PC, newest first, and those on the Mac by id: the same choice wherever it is offered, kept
    // while the form is built again, so nothing chosen is lost.
    private readonly List<FileChoice> _fromPc = [];
    private readonly Dictionary<string, FileChoice> _onMac = [];

    private IEnumerable<FileChoice> Choices() =>
        [.. _fromPc, .. _files.Where(f => _fromPc.All(c => c.OnMac?.Id != f.Id)).Select(MacChoice)];

    private FileChoice MacChoice(FileView file)
    {
        if (!_onMac.TryGetValue(file.Id, out FileChoice? choice))
            _onMac[file.Id] = choice = FileChoice.Mac(file);
        return choice;
    }

    public ObservableCollection<ModuleItemViewModel> Modules { get; } = [];

    [ObservableProperty]
    public partial ModuleItemViewModel? Selected { get; set; }

    public ObservableCollection<InputViewModel> Inputs { get; } = [];

    /// <summary>The AI models the chosen module can use, as the Mac reports them.</summary>
    public ObservableCollection<ModelChoiceViewModel> Models { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(NeedsSetup), nameof(SetupPlan))]
    public partial ModelChoiceViewModel? ChosenModel { get; set; }

    public bool HasModels => Models.Count > 0;

    /// <summary>Only offered as a choice when there is one to make; a single model is just shown.</summary>
    public bool HasModelChoice => Models.Count > 1;

    private bool _showingModels;

    partial void OnChosenModelChanged(ModelChoiceViewModel? value)
    {
        if (_showingModels || value is null || Selected is not { } module)
            return;
        host.Log.UserAction($"choose the {value.Id} model for {module.Module.Id}");
        host.Change(s => s with { Models = new Dictionary<string, string>(s.Models) { [module.Module.Id] = value.Id } });
    }

    /// <summary>The module's models, keeping the one chosen: the one picked before, else the first set up, else its first.</summary>
    private void ShowModels()
    {
        string? keep = ChosenModel?.Id ?? (Selected is { } module ? host.Settings.Models.GetValueOrDefault(module.Module.Id) : null);
        _showingModels = true;
        try
        {
            Models.Clear();
            ModuleView? view = Selected?.Module;
            foreach (ModelDescription model in view?.Description?.Models ?? [])
                Models.Add(new ModelChoiceViewModel(model, view!.Models.FirstOrDefault(m => m.Id == model.Id)));
            ChosenModel = Models.FirstOrDefault(m => m.Id == keep) ?? Models.FirstOrDefault(m => m.IsReady) ?? Models.FirstOrDefault();
        }
        finally
        {
            _showingModels = false;
        }
        OnPropertyChanged(nameof(HasModels));
        OnPropertyChanged(nameof(HasModelChoice));
    }

    /// <summary>Picks a file on this PC, given what it should be. The view sets it; tests answer in its place.</summary>
    public Func<FileInputViewModel, Task<string?>>? AskForFile { get; set; }

    /// <summary>The modules that take a file of this type, by id and name, for "Use in".</summary>
    public IReadOnlyList<ModuleItemViewModel> ThatTake(FileView file) => [.. Modules.Where(m => m.Module.State != ModuleState.Unavailable
        && (m.Module.Description?.Inputs.Any(i => i.Type == InputType.File && FileInputViewModel.Takes(i, file)) ?? false))];

    /// <summary>Opens a module with this file as its input, ready to fill in the rest.</summary>
    public void Use(ModuleItemViewModel module, FileView file)
    {
        host.Log.UserAction($"use a result in {module.Module.Id}");
        Selected = module;
        if (Inputs.OfType<FileInputViewModel>().FirstOrDefault(i => FileInputViewModel.Takes(i.Input, file)) is { } input)
            input.Choose(MacChoice(file));
        Say($"Using {file.Name}.");
    }

    /// <summary>Chooses a file on this PC. Nothing is sent yet: that is part of making it.</summary>
    public async Task ChooseFromPcAsync(FileInputViewModel input)
    {
        if (AskForFile is null || await AskForFile(input) is not { } path)
            return;
        if (!FileInputViewModel.Takes(input.Input, path))
        {
            input.Problem = $"This takes {input.Takes()} files.";
            return;
        }
        host.Log.UserAction("choose a file on this PC");
        FileChoice choice = _fromPc.FirstOrDefault(c => string.Equals(c.OnPc, path, StringComparison.OrdinalIgnoreCase)) ?? FileChoice.Pc(path);
        _fromPc.Remove(choice);
        _fromPc.Insert(0, choice);
        input.Choose(choice);
        input.Problem = null;
        Say("");
    }

    /// <summary>
    /// Sends the files chosen on this PC that aren't on the Mac yet, as the first part of making. False, having said why,
    /// if one couldn't be sent.
    /// </summary>
    private async Task<bool> SendChosenAsync(AgentClient client)
    {
        foreach (FileInputViewModel input in Inputs.OfType<FileInputViewModel>().Where(i => i.Chosen is { NeedsSending: true }))
        {
            FileChoice choice = input.Chosen!;
            host.Log.UserAction("send a file from this PC");
            Say($"Sending {choice.Name} to the Mac...");
            try
            {
                choice.Sent(await Task.Run(() => client.UploadAsync(choice.OnPc!, CancellationToken.None)));
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                input.Problem = $"{choice.Name} couldn't be sent: {exception.Message}";
                Say("Nothing was queued.", problem: true);
                return false;
            }
        }
        foreach (FileInputViewModel input in Inputs.OfType<FileInputViewModel>())
            input.Refresh();
        return true;
    }

    [ObservableProperty]
    public partial string HowMany { get; set; } = "1";

    /// <summary>The folder on this PC its results go to. Empty is the results folder.</summary>
    [ObservableProperty]
    public partial string SaveTo { get; set; } = "";

    [ObservableProperty]
    public partial string? SaveToProblem { get; private set; }

    public string SaveToHint => host.Settings.ResultsFolder is { Length: > 0 } folder ? folder : "The folder chosen on the Results page";

    /// <summary>Picks a folder on this PC. The view sets it; tests answer in its place.</summary>
    public Func<Task<string?>>? AskForFolder { get; set; }

    [RelayCommand]
    private async Task ChooseSaveTo()
    {
        if (AskForFolder is null || await AskForFolder() is not { } folder)
            return;
        SaveTo = folder;
        SaveToProblem = null;
    }

    /// <summary>
    /// The folder to save to, made if it isn't there and remembered for this module; or null, having said why it can't be used.
    /// Found out now, and not once the result is made.
    /// </summary>
    private string? UseSaveTo(string module)
    {
        // Windows' "Copy as path" puts quotes around it.
        string folder = SaveTo.Trim().Trim('"');
        SaveToProblem = null;
        if (folder.Length > 0)
        {
            if (!Path.IsPathFullyQualified(folder))
            {
                SaveToProblem = @"Give the whole path, such as D:\Games\Reports.";
                return null;
            }
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                SaveToProblem = "That folder can't be used: " + exception.Message;
                return null;
            }
        }
        SaveTo = folder;
        if (host.Settings.SaveTo.GetValueOrDefault(module, "") != folder)
        {
            Dictionary<string, string> all = new(host.Settings.SaveTo) { [module] = folder };
            if (folder.Length == 0)
                all.Remove(module);
            host.Change(s => s with { SaveTo = all });
        }
        return folder;
    }

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsProblem { get; private set; }

    /// <summary>Whether it can be used now, with the model chosen.</summary>
    public bool IsReady => Selected?.Module is { State: not ModuleState.Unavailable } module && module.Missing.Count == 0
        && (ChosenModel?.IsReady ?? module.State == ModuleState.Ready);

    public bool NeedsSetup => Selected?.Module.State != ModuleState.Unavailable && Selected is not null && !IsReady;

    /// <summary>What setting it up does, for the model chosen, and roughly how much it downloads.</summary>
    public string SetupPlan => Selected?.Module switch
    {
        { State: ModuleState.Unavailable } module => "It can't be used: " + module.Problem,
        { } module when NeedsSetup => Plan([.. module.Missing, .. ChosenModel?.Missing ?? []]),
        _ => "",
    };

    private static string Plan(IReadOnlyList<RequirementView> missing) =>
        string.Join("\n", missing.Select(r => "- " + r.Plan))
        + $"\n\nAbout {Sizes.Bytes(missing.Sum(r => r.DownloadBytes))} in all.";

    public string Title => Selected?.Name ?? "";

    /// <summary>The results on the Mac, for the inputs that take a file: new ones join their lists as they are made.</summary>
    public void ShowFiles(IReadOnlyList<FileView> files)
    {
        _files = files;
        HashSet<string> there = [.. files.Select(f => f.Id)];
        foreach (FileChoice choice in _fromPc.Where(c => c.OnMac is { } sent && !there.Contains(sent.Id)))
            choice.Unsent();
        foreach (string gone in _onMac.Keys.Where(id => !there.Contains(id)).ToList())
            _onMac.Remove(gone);
        foreach (FileInputViewModel input in Inputs.OfType<FileInputViewModel>())
            input.Show(Choices());
    }

    public void Show(IReadOnlyList<ModuleView> modules, IReadOnlyList<FileView> files)
    {
        _files = files;
        ModuleItemViewModel? before = Selected;
        ModuleItemViewModel? again;
        // Rebuilding the list makes the rail's list let go of its choice for a moment: that isn't a new module being chosen.
        _keeping = true;
        try
        {
            Modules.Clear();
            foreach (ModuleView module in modules.OrderBy(m => m.State == ModuleState.Unavailable).ThenBy(m => m.Description?.Name ?? m.Id))
                Modules.Add(new ModuleItemViewModel(module));
            again = Modules.FirstOrDefault(m => m.Module.Id == before?.Module.Id);
            if (again is not null && SameForm(again.Module.Description, before!.Module.Description))
            {
                // Keep what was being filled in: the same module, asking for the same things.
                Selected = again;
                _keeping = false;
                Refresh(keepInputs: true);
                return;
            }
        }
        finally
        {
            _keeping = false;
        }
        Selected = null;
        Selected = again ?? Modules.FirstOrDefault();
    }

    /// <summary>
    /// Whether a module asks for the same things as before, so what was filled in can stay. Compared by what they say: a
    /// description read again from the Mac is never the same object, and comparing it so wiped the form at every refresh.
    /// </summary>
    private static bool SameForm(ModuleDescription? now, ModuleDescription? before) =>
        now is not null && before is not null
        && System.Text.Json.JsonSerializer.Serialize(now, ApiJson.Options) == System.Text.Json.JsonSerializer.Serialize(before, ApiJson.Options);

    private bool _keeping;

    partial void OnSelectedChanged(ModuleItemViewModel? value)
    {
        if (_keeping)
            return; // the same module, read again: what was filled in stays
        ChosenModel = null; // another module: its own models, and its own choice
        Refresh(keepInputs: false);
    }

    private void Refresh(bool keepInputs)
    {
        if (!keepInputs)
        {
            Inputs.Clear();
            Message = "";
            SaveToProblem = null;
            SaveTo = host.Settings.SaveTo.GetValueOrDefault(Selected?.Module.Id ?? "", "");
            bool first = true;
            foreach (InputDescription input in Selected?.Module.Description?.Inputs ?? [])
            {
                Inputs.Add(input.Type switch
                {
                    InputType.Text => new TextInputViewModel(input, isPrompt: first),
                    InputType.Choice => new ChoiceInputViewModel(input),
                    InputType.File => new FileInputViewModel(input, Choices(), this),
                    InputType.Name => new NameInputViewModel(input),
                    _ => new InputViewModel(input),
                });
                first &= input.Type != InputType.Text;
            }
        }
        foreach (InputViewModel input in Inputs)
            input.Changed = ShowSuggestion;
        ShowSuggestion();
        ShowModels();
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(NeedsSetup));
        OnPropertyChanged(nameof(SetupPlan));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SaveToHint));
    }

    [RelayCommand]
    private async Task Queue()
    {
        if (Selected?.Module.Description is not { } module || host.Link.Client is not { } client)
            return;
        foreach (InputViewModel input in Inputs)
            input.Problem = null;
        if (!int.TryParse(HowMany.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int times) || times is < 1 or > JobRules.MostAtOnce)
        {
            Say($"How many should be from 1 to {JobRules.MostAtOnce}.", problem: true);
            return;
        }
        if (UseSaveTo(module.Id) is not { } folder)
        {
            Say("Nothing was queued.", problem: true);
            return;
        }
        // Files chosen on this PC go to the Mac first, as part of making: one click, not two.
        if (!await SendChosenAsync(client))
            return;
        InputViewModel? promptInput = Inputs.OfType<TextInputViewModel>().FirstOrDefault(i => i.IsPrompt);
        IReadOnlyList<string> prompts = promptInput is null ? [""] : Prompts.Split(promptInput.Value) is { Count: > 0 } lines ? lines : [""];
        // A name left empty is the suggested one: for several prompts, each its own.
        List<Dictionary<string, string>> jobs = [.. prompts.Select(prompt => Inputs.ToDictionary(i => i.Input.Id, i =>
            i == promptInput ? prompt
            : i is NameInputViewModel name && name.Value.Trim().Length == 0 ? SuggestName(prompt)
            : i.Value.Trim()))];

        // Checked here first, by the same rules as on the Mac, so a mistake shows at once and nothing is half queued.
        CheckedValues check = ValueRules.Check(module, jobs[0]);
        if (check.Problems.Count > 0)
        {
            Show(check.Problems);
            return;
        }
        host.Log.UserAction($"queue {jobs.Count * times} {module.Id} job(s)");
        int queued = 0;
        try
        {
            foreach (Dictionary<string, string> values in jobs)
            {
                (IReadOnlyList<JobView> added, ApiProblem? problem) = await client.QueueAsync(new NewJob(module.Id) { Values = values, Times = times, Model = ChosenModel?.Id }, CancellationToken.None);
                if (problem is not null)
                {
                    Show(problem.Fields ?? new Dictionary<string, string>());
                    Say((queued > 0 ? $"{queued} queued, then: " : "") + problem.Message, problem: true);
                    return;
                }
                host.Results.SendTo(folder, added.Select(a => a.Job.Id));
                queued += added.Count;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
        {
            string why = exception is AgentException ? exception.Message : "The connection was lost.";
            Say((queued > 0 ? $"{queued} queued, then: " : "Nothing was queued. ") + why, problem: true);
            return;
        }
        Say(queued == 1 ? "Queued." : $"Queued {queued}.");
    }

    [RelayCommand]
    private async Task SetUp()
    {
        if (Selected is not { } module || host.Link.Client is not { } client)
            return;
        host.Log.UserAction("set up " + module.Module.Id);
        try
        {
            (_, ApiProblem? problem) = await client.QueueAsync(new NewJob(module.Module.Id) { Kind = JobKind.Setup, Model = ChosenModel?.Id }, CancellationToken.None);
            Say(problem?.Message ?? "Setting it up. The Queue page shows how it goes.", problem is not null);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
        {
            Say(exception is AgentException ? exception.Message : "The connection was lost. Try again once it's back.", problem: true);
        }
    }

    /// <summary>A name for the result, from the file chosen if the module says so, or else from the prompt.</summary>
    private string SuggestName(string? prompt)
    {
        if (Inputs.OfType<NameInputViewModel>().FirstOrDefault() is not { } name)
            return "";
        if (Inputs.OfType<FileInputViewModel>().FirstOrDefault(i => i.Input.Id == name.Input.NameFrom) is { Chosen: { } file })
            return Names.FromFile(file.Name, name.Input.NameSuffix);
        return Names.FromPrompt(prompt ?? "") ?? "";
    }

    private void ShowSuggestion()
    {
        if (Inputs.OfType<NameInputViewModel>().FirstOrDefault() is not { } name)
            return;
        string? prompt = Inputs.OfType<TextInputViewModel>().FirstOrDefault(i => i.IsPrompt) is { } p ? Prompts.Split(p.Value).FirstOrDefault() : null;
        name.Suggestion = SuggestName(prompt);
    }

    private void Show(IReadOnlyDictionary<string, string> problems)
    {
        foreach (InputViewModel input in Inputs)
            input.Problem = problems.GetValueOrDefault(input.Input.Id);
        Say("Some of the values need attention.", problem: true);
    }

    private void Say(string message, bool problem = false) => (Message, IsProblem) = (message, problem);
}
