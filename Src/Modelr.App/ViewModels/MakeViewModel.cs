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

/// <summary>A file: one of the results already on the Mac, or one sent from this PC, of a type it takes.</summary>
public sealed partial class FileInputViewModel(InputDescription input, IReadOnlyList<FileView> files, MakeViewModel make) : InputViewModel(input)
{
    public ObservableCollection<FileView> Files { get; } = [.. files.Where(f => Takes(input, f))];

    [ObservableProperty]
    public partial FileView? Chosen { get; set; }

    public string Takes() => string.Join(", ", Input.Accepts);

    public static bool Takes(InputDescription input, FileView file) =>
        input.Accepts.Contains(Path.GetExtension(file.Name).TrimStart('.'), StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds results that are new, newest first, keeping what is chosen.</summary>
    public void Show(IReadOnlyList<FileView> files)
    {
        HashSet<string> known = [.. Files.Select(f => f.Id)];
        int at = 0;
        foreach (FileView file in files.Where(f => Takes(Input, f) && !known.Contains(f.Id)))
            Files.Insert(at++, file);
    }

    /// <summary>Chooses this file, adding it to the list if it is new.</summary>
    public void Choose(FileView file)
    {
        if (Files.FirstOrDefault(f => f.Id == file.Id) is not { } known)
            Files.Insert(0, known = file);
        Chosen = known;
    }

    partial void OnChosenChanged(FileView? value) => Value = value?.Id ?? "";

    [RelayCommand]
    private Task SendFromPc() => make.SendFromPcAsync(this);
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
            input.Choose(file);
        Say($"Using {file.Name}.");
    }

    public async Task SendFromPcAsync(FileInputViewModel input)
    {
        if (AskForFile is null || await AskForFile(input) is not { } path || host.Link.Client is not { } client)
            return;
        if (!input.Input.Accepts.Contains(Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase))
        {
            input.Problem = $"This takes {input.Takes()} files.";
            return;
        }
        host.Log.UserAction("send a file from this PC");
        Say("Sending it to the Mac...");
        try
        {
            input.Choose(await Task.Run(() => client.UploadAsync(path, CancellationToken.None)));
            input.Problem = null;
            Say($"Sent {Path.GetFileName(path)}.");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Say("It couldn't be sent: " + exception.Message, problem: true);
        }
    }

    [ObservableProperty]
    public partial string HowMany { get; set; } = "1";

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
        foreach (FileInputViewModel input in Inputs.OfType<FileInputViewModel>())
            input.Show(files);
    }

    public void Show(IReadOnlyList<ModuleView> modules, IReadOnlyList<FileView> files)
    {
        _files = files;
        string? selected = Selected?.Module.Id;
        Modules.Clear();
        foreach (ModuleView module in modules.OrderBy(m => m.State == ModuleState.Unavailable).ThenBy(m => m.Description?.Name ?? m.Id))
            Modules.Add(new ModuleItemViewModel(module));
        // Keep what was being filled in, if the module is still there.
        ModuleItemViewModel? again = Modules.FirstOrDefault(m => m.Module.Id == selected);
        if (again is not null && Selected is not null && again.Module.Description == Selected.Module.Description)
        {
            Selected = again;
            Refresh(keepInputs: true);
        }
        else
        {
            Selected = again ?? Modules.FirstOrDefault();
        }
    }

    partial void OnSelectedChanged(ModuleItemViewModel? value)
    {
        ChosenModel = null; // another module: its own models, and its own choice
        Refresh(keepInputs: false);
    }

    private void Refresh(bool keepInputs)
    {
        if (!keepInputs)
        {
            Inputs.Clear();
            Message = "";
            bool first = true;
            foreach (InputDescription input in Selected?.Module.Description?.Inputs ?? [])
            {
                Inputs.Add(input.Type switch
                {
                    InputType.Text => new TextInputViewModel(input, isPrompt: first),
                    InputType.Choice => new ChoiceInputViewModel(input),
                    InputType.File => new FileInputViewModel(input, _files, this),
                    _ => new InputViewModel(input),
                });
                first &= input.Type != InputType.Text;
            }
        }
        ShowModels();
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(NeedsSetup));
        OnPropertyChanged(nameof(SetupPlan));
        OnPropertyChanged(nameof(Title));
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
        InputViewModel? promptInput = Inputs.OfType<TextInputViewModel>().FirstOrDefault(i => i.IsPrompt);
        IReadOnlyList<string> prompts = promptInput is null ? [""] : Prompts.Split(promptInput.Value) is { Count: > 0 } lines ? lines : [""];
        List<Dictionary<string, string>> jobs = [.. prompts.Select(prompt => Inputs.ToDictionary(i => i.Input.Id, i => i == promptInput ? prompt : i.Value.Trim()))];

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

    private void Show(IReadOnlyDictionary<string, string> problems)
    {
        foreach (InputViewModel input in Inputs)
            input.Problem = problems.GetValueOrDefault(input.Input.Id);
        Say("Some of the values need attention.", problem: true);
    }

    private void Say(string message, bool problem = false) => (Message, IsProblem) = (message, problem);
}
