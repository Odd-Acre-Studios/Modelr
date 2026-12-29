using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Modelr.Agent.Jobs;
using Modelr.Agent.Modules;
using Modelr.Agent.Storage;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;
using Modelr.Core.Settings;

namespace Modelr.Agent;

/// <summary>What the app can ask the agent. Files and jobs go by id; a path on the Mac is never taken or sent.</summary>
internal static class AgentApi
{
    private const int MostFinished = 200;
    private const long LargestFile = 2L * 1024 * 1024 * 1024;

    public static void Map(WebApplication web, AgentHost agent)
    {
        web.Use(RefuseWebPagesAsync);
        web.Use(AnswerBadRequestsAsync);
        web.UseRouting();

        web.MapGet("/status", async (CancellationToken cancellationToken) => new StatusView(
            agent.Updates.View(), agent.Engine.Queue(), agent.Engine.Heat, agent.Settings.Current.HeatLimit,
            agent.Machine.FreeBytes(agent.Folders.Root), await agent.LanguageModels.LoadedAsync(cancellationToken)));
        web.MapGet("/update", () => agent.Updates.View());
        web.MapPost("/update", () => agent.Updates.Update());
        web.MapPost("/update/check", (CancellationToken cancellationToken) => agent.Updates.CheckAsync(cancellationToken));
        web.MapGet("/health", () => agent.Health.Recent());
        web.MapGet("/modules", async (CancellationToken cancellationToken) =>
            await Task.WhenAll(agent.Modules.Entries.Select(entry => agent.Checks.ViewAsync(entry, cancellationToken))));
        web.MapGet("/modules/{id}/setup", async (string id, CancellationToken cancellationToken) =>
            agent.Modules.Find(id) is { } entry
                ? Results.Ok((await agent.Checks.ViewAsync(entry, cancellationToken)).Missing)
                : NotFound("module"));

        web.MapGet("/jobs", () =>
        {
            JobView[] running = [.. agent.Store.Running().Select(agent.Engine.View)];
            return new JobsView(running.FirstOrDefault(), [.. agent.Store.Queued().Select(agent.Engine.View)],
                [.. agent.Store.Finished(MostFinished).Select(agent.Engine.View)])
            { AlsoRunning = [.. running.Skip(1)] };
        });
        web.MapPost("/jobs", (NewJob job) => Add(agent, job));
        web.MapGet("/jobs/{id}", (string id) =>
            agent.Store.Get(id) is { } job ? Results.Ok(agent.Engine.Detail(job)) : NotFound("job"));
        web.MapPost("/jobs/{id}/cancel", (string id) =>
            Changed(agent, id, agent.Engine.Cancel(id), "That job has already finished or is stopping."));
        web.MapPost("/jobs/{id}/move", (string id, MoveJob move) =>
            Changed(agent, id, agent.Engine.Move(id, move.To), "That job isn't waiting any more."));
        web.MapPost("/queue/pause", () =>
        {
            agent.Engine.Pause("You paused it.");
            return agent.Engine.Queue();
        });
        web.MapPost("/queue/resume", () =>
        {
            agent.Engine.Resume();
            return agent.Engine.Queue();
        });

        web.MapGet("/events", (CancellationToken cancellationToken) => TypedResults.ServerSentEvents(agent.Events.ListenAsync(
            () => new AgentEvent { Queue = agent.Engine.Queue() }, cancellationToken)));

        web.MapPost("/files", (string name, HttpContext http) => ReceiveAsync(agent, name, http));
        web.MapGet("/files/{id}", (string id) => SendFile(agent, id));
        web.MapGet("/files", () => agent.Store.AllFiles().Select(file =>
            // One kept before files said what made them: its job still can, while it is there.
            file is { Module: null, JobId: { } job } && agent.Store.Get(job) is { } made
                ? JobEngine.View(file with { Module = made.Module, About = made.Values.GetValueOrDefault("prompt") })
                : JobEngine.View(file)));
        web.MapDelete("/files/{id}", (string id) => DeleteFile(agent, id));
        web.MapDelete("/jobs/{id}", (string id) =>
        {
            if (agent.Store.Get(id) is null)
                return NotFound("job");
            if (!agent.Store.DeleteFinished(id))
                return Problem(HttpStatusCode.Conflict, "That job hasn't finished. Cancel it first.");
            agent.Engine.ListsChanged();
            return Results.NoContent();
        });
        web.MapPost("/jobs/clear", () =>
        {
            int cleared = agent.Store.ClearFinished();
            agent.Engine.ListsChanged();
            return Results.Ok(cleared);
        });

        // Which secrets are saved, by name. Their values never leave the Mac.
        web.MapGet("/secrets", () => agent.Secrets.Names());
        web.MapPut("/secrets/{name}", (string name, SecretValue secret) =>
        {
            if (!SecretStore.IsName(name))
                return NotFound("secret");
            if (SecretStore.Problem(secret.Value) is { } problem)
                return Problem(HttpStatusCode.BadRequest, problem);
            agent.Secrets.Save(name, secret.Value!);
            agent.Log.SecretSaved(name);
            return Results.Ok(agent.Secrets.Names());
        });
        web.MapDelete("/secrets/{name}", (string name) =>
        {
            if (SecretStore.IsName(name))
                agent.Secrets.Remove(name);
            return Results.Ok(agent.Secrets.Names());
        });
        web.MapGet("/settings", () => agent.Settings.Current);
        web.MapPut("/settings", (AgentSettings settings) =>
        {
            AgentSettings saved = agent.Settings.Save(settings);
            agent.ApplyLimit();
            return saved;
        });
    }

    /// <summary>
    /// There is no login, so only programs on this computer may use it. A web page can make a browser call 127.0.0.1, but
    /// then the browser sends an Origin, or the page's own name as the Host.
    /// </summary>
    private static async Task RefuseWebPagesAsync(HttpContext http, RequestDelegate next)
    {
        if (http.Request.Host.Host is not ("localhost" or "127.0.0.1") || http.Request.Headers.ContainsKey("Origin"))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next(http);
    }

    /// <summary>Gives a request that can't be read the same kind of answer as any other problem.</summary>
    private static async Task AnswerBadRequestsAsync(HttpContext http, RequestDelegate next)
    {
        try
        {
            await next(http);
        }
        catch (BadHttpRequestException exception) when (!http.Response.HasStarted)
        {
            http.Response.StatusCode = exception.StatusCode;
            await http.Response.WriteAsJsonAsync(new ApiProblem("That request couldn't be read."), ApiJson.Options);
        }
    }

    private static IResult Add(AgentHost agent, NewJob job)
    {
        if (job.Module is null || agent.Modules.Find(job.Module) is not { } entry)
            return NotFound("module");
        if (entry.Module is not { } module)
            return Problem(HttpStatusCode.Conflict, $"The {entry.Id} module isn't available: {entry.Problem}.");
        if (job.Model is { } model && module.Description.Models.All(m => m.Id != model))
            return Problem(HttpStatusCode.BadRequest, "Some of the values can't be used.",
                new Dictionary<string, string> { ["model"] = "This module has no such model." });
        string? chosen = job.Model ?? module.Description.Models.FirstOrDefault()?.Id;
        if (job.Kind == JobKind.Setup)
            return Queued(agent, JobKind.Setup, entry, new Dictionary<string, string>(), 1, chosen);
        if (job.Times is < 1 or > JobRules.MostAtOnce)
            return Problem(HttpStatusCode.BadRequest, $"Queue it between 1 and {JobRules.MostAtOnce} times.");

        CheckedValues values = ValueRules.Check(module.Description, job.Values ?? new Dictionary<string, string>());
        Dictionary<string, string> problems = new(values.Problems);
        foreach (InputDescription input in module.Description.Inputs.Where(i => i.Type == InputType.File))
        {
            if (values.Values.TryGetValue(input.Id, out string? id) && FileProblem(agent, input, id) is { } problem)
                problems[input.Id] = problem;
        }
        return problems.Count > 0
            ? Problem(HttpStatusCode.BadRequest, "Some of the values can't be used.", problems)
            : Queued(agent, JobKind.Run, entry, values.Values, job.Times, chosen);
    }

    private static IResult Queued(
        AgentHost agent, JobKind kind, ModuleEntry entry, IReadOnlyDictionary<string, string> values, int times, string? model) =>
        Results.Ok(agent.Engine.Add(kind, entry.Id, values, times, model).Select(agent.Engine.View));

    private static string? FileProblem(AgentHost agent, InputDescription input, string id)
    {
        if (agent.Store.File(id) is not { } file || !File.Exists(file.Path))
            return "That file isn't on the Mac.";
        return input.Accepts.Contains(Path.GetExtension(file.Name).TrimStart('.'), StringComparer.OrdinalIgnoreCase)
            ? null
            : "This takes " + string.Join(" or ", input.Accepts) + " files.";
    }

    private static IResult Changed(AgentHost agent, string id, bool changed, string whyNot)
    {
        if (agent.Store.Get(id) is not { } job)
            return NotFound("job");
        return changed ? Results.Ok(agent.Engine.View(job)) : Problem(HttpStatusCode.Conflict, whyNot);
    }

    /// <summary>Takes a file from the PC. Only its type is used from the name, so the name can't choose where it goes.</summary>
    private static async Task<IResult> ReceiveAsync(AgentHost agent, string name, HttpContext http)
    {
        string type = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        if (type.Length is 0 or > 10 || !type.All(char.IsAsciiLetterOrDigit))
            return Problem(HttpStatusCode.BadRequest, "The file needs a name with a type, like picture.png.");
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = LargestFile;

        string path = Path.Combine(agent.Folders.Inputs, $"{Guid.NewGuid():N}.{type}");
        try
        {
            await using FileStream file = File.Create(path);
            await http.Request.Body.CopyToAsync(file, http.RequestAborted);
        }
        catch
        {
            File.Delete(path); // half a file is no use
            throw;
        }
        string shown = Path.GetFileName(name.Replace('\\', '/'));
        return Results.Ok(JobEngine.View(agent.Store.AddFile(null, shown, path, new FileInfo(path).Length)));
    }

    /// <summary>Deletes a file on the Mac, unless a job that hasn't finished needs it.</summary>
    private static IResult DeleteFile(AgentHost agent, string id)
    {
        if (agent.Store.File(id) is not { } file)
            return NotFound("file");
        if (agent.Engine.InUse(id))
            return Problem(HttpStatusCode.Conflict, $"A job that hasn't finished uses {file.Name}. It can be deleted once that job is done.");
        // Only from Modelr's own folders: a result swapped for a link elsewhere is forgotten, not followed.
        string? path = file.JobId is null && file.Module is null ? agent.Folders.InsideInputs(file.Path) : agent.Folders.InsideOutput(file.Path);
        if (path is not null && File.Exists(path))
            File.Delete(path);
        agent.Store.DeleteFile(id);
        agent.Log.FileDeleted(file.Name);
        agent.Engine.ListsChanged();
        return Results.NoContent();
    }

    private static IResult SendFile(AgentHost agent, string id)
    {
        if (agent.Store.File(id) is not { } file)
            return NotFound("file");
        // Looked at again: a result could have been swapped for a link since it was made.
        string? path = file.JobId is null ? file.Path : agent.Folders.InsideOutput(file.Path);
        return path is not null && File.Exists(path)
            ? Results.File(path, "application/octet-stream", file.Name, enableRangeProcessing: true)
            : NotFound("file");
    }

    private static JsonHttpResult<ApiProblem> Problem(
        HttpStatusCode status, string message, IReadOnlyDictionary<string, string>? fields = null) =>
        TypedResults.Json(new ApiProblem(message, fields), statusCode: (int)status);

    private static JsonHttpResult<ApiProblem> NotFound(string what) =>
        Problem(HttpStatusCode.NotFound, $"There is no such {what}.");
}
