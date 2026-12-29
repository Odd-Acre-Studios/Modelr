using System.Globalization;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;

namespace Modelr.Client;

/// <summary>What to make, as a person gave it: nothing checked or worked out yet.</summary>
public sealed record MakeRequest(ModuleDescription Module)
{
    /// <summary>What was typed or chosen, by input. One left out has its default. The prompt can be several, one per line.</summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();

    /// <summary>The files chosen, by input. One on this PC is sent first.</summary>
    public IReadOnlyDictionary<string, FileChoice> Files { get; init; } = new Dictionary<string, FileChoice>();

    public string HowMany { get; init; } = "1";

    /// <summary>The folder on this PC its results go to. Empty is the results folder.</summary>
    public string SaveTo { get; init; } = "";

    public string? Model { get; init; }

    /// <summary>Whether to offer the same folder next time, as a form does. A command says it each time, and leaves the form alone.</summary>
    public bool Remember { get; init; } = true;
}

/// <summary>How it went, in words, and what to show beside each input.</summary>
public sealed record MakeOutcome(string Message)
{
    public bool IsProblem { get; init; }

    /// <summary>What is wrong with each input, by id.</summary>
    public IReadOnlyDictionary<string, string> Fields { get; init; } = new Dictionary<string, string>();

    /// <summary>The folder as it was understood, or null if it can't be used or wasn't looked at.</summary>
    public string? SaveTo { get; init; }

    public string? SaveToProblem { get; init; }

    /// <summary>What was queued, even if something then went wrong.</summary>
    public IReadOnlyList<JobView> Queued { get; init; } = [];
}

/// <summary>
/// Making things: everything between what a person fills in and the jobs on the Mac. It stays on the caller's thread between
/// steps, so what it says on the way can go straight to a screen.
/// </summary>
public sealed class Making(Preferences preferences, ResultFiles results, DiagLog log)
{
    /// <summary>The input that can be several, one per line: a module's first text.</summary>
    public static InputDescription? PromptOf(ModuleDescription module) => module.Inputs.FirstOrDefault(i => i.Type == InputType.Text);

    /// <summary>The model chosen for a module last time, here or in another program.</summary>
    public string? RememberedModel(string module) => preferences.Current.Models.GetValueOrDefault(module);

    public void RememberModel(string module, string model)
    {
        log.UserAction($"choose the {model} model for {module}");
        preferences.Change(s => s with { Models = new Dictionary<string, string>(s.Models) { [module] = model } });
    }

    /// <summary>The folder a module's results went to last time. Empty is the results folder.</summary>
    public string RememberedFolder(string module) => preferences.Current.SaveTo.GetValueOrDefault(module, "");

    /// <summary>A name for the result, from the file chosen if the module says so, or else from the prompt. Empty if there is none.</summary>
    public static string SuggestName(ModuleDescription module, string? prompt, IReadOnlyDictionary<string, FileChoice> files)
    {
        if (module.Inputs.FirstOrDefault(i => i.Type == InputType.Name) is not { } name)
            return "";
        return name.NameFrom is { } from && files.TryGetValue(from, out FileChoice? file)
            ? Names.FromFile(file.Name, name.NameSuffix)
            : Names.FromPrompt(prompt ?? "") ?? "";
    }

    /// <summary>Checks what was asked for, sends the files it needs, and queues it.</summary>
    /// <param name="say">Told what it is doing, when that can take a while.</param>
    public async Task<MakeOutcome> MakeAsync(AgentClient client, MakeRequest request, Action<string> say, CancellationToken cancellationToken)
    {
        ModuleDescription module = request.Module;
        if (!int.TryParse(request.HowMany.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int times) || times is < 1 or > JobRules.MostAtOnce)
            return new($"How many should be from 1 to {JobRules.MostAtOnce}.") { IsProblem = true };
        (string? folder, string? folderProblem) = UseFolder(module.Id, request.SaveTo, request.Remember);
        if (folder is null)
            return new("Nothing was queued.") { IsProblem = true, SaveToProblem = folderProblem };
        // Files chosen on this PC go to the Mac first, as part of making: one click, not two.
        if (await SendAsync(client, request, say, cancellationToken) is { } unsent)
            return new("Nothing was queued.") { IsProblem = true, Fields = unsent, SaveTo = folder };

        List<Dictionary<string, string>> jobs = Jobs(request);
        // Checked here first, by the same rules as on the Mac, so a mistake shows at once and nothing is half queued.
        CheckedValues check = ValueRules.Check(module, jobs[0]);
        if (check.Problems.Count > 0)
            return new("Some of the values need attention.") { IsProblem = true, Fields = check.Problems, SaveTo = folder };
        log.UserAction($"queue {jobs.Count * times} {module.Id} job(s)");
        List<JobView> queued = [];
        MakeOutcome Stopped(string why, string before, IReadOnlyDictionary<string, string>? fields = null) =>
            new((queued.Count > 0 ? $"{queued.Count} queued, then: " : before) + why)
            {
                IsProblem = true, Fields = fields ?? new Dictionary<string, string>(), SaveTo = folder, Queued = queued,
            };
        try
        {
            foreach (Dictionary<string, string> values in jobs)
            {
                using IDisposable queuing = await results.QueuingAsync(cancellationToken);
                (IReadOnlyList<JobView> added, ApiProblem? problem) = await client.QueueAsync(
                    new NewJob(module.Id) { Values = values, Times = times, Model = request.Model }, cancellationToken);
                if (problem is not null)
                    return Stopped(problem.Message, "", problem.Fields);
                results.SendTo(folder, added.Select(a => a.Job.Id));
                queued.AddRange(added);
            }
        }
        catch (Exception exception) when (AgentControl.IsLost(exception) || exception is AgentException)
        {
            if (exception is AgentException)
                return Stopped(exception.Message, "Nothing was queued. ");
            // Never sent again by itself: the Mac may have queued it, and only its answer was lost.
            return exception is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError }
                ? Stopped("The connection was lost.", "Nothing was queued. ")
                : Stopped("The connection was lost before the Mac answered, so the last one may be queued or not. Look at the queue before trying again.", "");
        }
        return new(queued.Count == 1 ? "Queued." : $"Queued {queued.Count}.") { SaveTo = folder, Queued = queued };
    }

    /// <summary>Queues setting a module up, with one of its models.</summary>
    public async Task<MakeOutcome> SetUpAsync(AgentClient client, string module, string? model, CancellationToken cancellationToken)
    {
        log.UserAction("set up " + module);
        try
        {
            (IReadOnlyList<JobView> queued, ApiProblem? problem) = await client.QueueAsync(
                new NewJob(module) { Kind = JobKind.Setup, Model = model }, cancellationToken);
            return new(problem?.Message ?? "Setting it up. The Queue page shows how it goes.") { IsProblem = problem is not null, Queued = queued };
        }
        catch (Exception exception) when (AgentControl.IsLost(exception) || exception is AgentException)
        {
            return new(exception is AgentException ? exception.Message : "The connection was lost. Try again once it's back.") { IsProblem = true };
        }
    }

    /// <summary>One job for each prompt. A name left empty is the suggested one: for several prompts, each its own.</summary>
    private static List<Dictionary<string, string>> Jobs(MakeRequest request)
    {
        InputDescription? promptInput = PromptOf(request.Module);
        string Given(InputDescription input) => request.Values.GetValueOrDefault(input.Id) ?? input.Default ?? "";
        IReadOnlyList<string> prompts = promptInput is not null && Prompts.Split(Given(promptInput)) is { Count: > 0 } lines ? lines : [""];
        string Value(InputDescription input, string prompt)
        {
            if (input == promptInput)
                return prompt;
            if (input.Type == InputType.File)
                return request.Files.GetValueOrDefault(input.Id)?.OnMac?.Id ?? "";
            string given = Given(input).Trim();
            return input.Type == InputType.Name && given.Length == 0 ? SuggestName(request.Module, prompt, request.Files) : given;
        }
        return [.. prompts.Select(prompt => request.Module.Inputs.ToDictionary(i => i.Id, i => Value(i, prompt)))];
    }

    /// <summary>Sends the files on this PC that aren't on the Mac yet. Returns what went wrong, by input, or null.</summary>
    private async Task<IReadOnlyDictionary<string, string>?> SendAsync(
        AgentClient client, MakeRequest request, Action<string> say, CancellationToken cancellationToken)
    {
        foreach (InputDescription input in request.Module.Inputs)
        {
            if (request.Files.GetValueOrDefault(input.Id) is not { NeedsSending: true } file)
                continue;
            log.UserAction("send a file from this PC");
            say($"Sending {file.Name} to the Mac...");
            try
            {
                await Task.Run(() => file.SendAsync(client, cancellationToken), cancellationToken);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                return new Dictionary<string, string> { [input.Id] = $"{file.Name} couldn't be sent: {exception.Message}" };
            }
        }
        return null;
    }

    /// <summary>
    /// The folder to save to, made if it isn't there and remembered for this module; or null, and why it can't be used. Found
    /// out now, and not once the result is made.
    /// </summary>
    private (string? Folder, string? Problem) UseFolder(string module, string typed, bool remember)
    {
        // Windows' "Copy as path" puts quotes around it.
        string folder = typed.Trim().Trim('"');
        if (folder.Length > 0)
        {
            if (!Path.IsPathFullyQualified(folder))
                return (null, @"Give the whole path, such as D:\Games\Reports.");
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return (null, "That folder can't be used: " + exception.Message);
            }
        }
        if (remember && RememberedFolder(module) != folder)
        {
            preferences.Change(s =>
            {
                Dictionary<string, string> all = new(s.SaveTo) { [module] = folder };
                if (folder.Length == 0)
                    all.Remove(module);
                return s with { SaveTo = all };
            });
        }
        return (folder, null);
    }
}
