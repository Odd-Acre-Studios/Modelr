using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Settings;

namespace Modelr.Platform;

/// <summary>
/// The agent said no, or something this app doesn't understand, such as an older agent that doesn't know a request. The
/// message says what to do. An <see cref="IOException"/>, so the places that expect a lost connection deal with it too.
/// </summary>
public sealed class AgentException(string message) : IOException(message)
{
    public const string TooOld = "The agent on the Mac doesn't know how to do this yet. Update it in Settings, under Agent on the Mac.";
}

/// <summary>
/// The agent's API, through the open connection. Every answer is checked, so an agent of another version can only cause a
/// message, never a crash.
/// </summary>
public sealed class AgentClient(int port) : IDisposable
{
    private readonly HttpClient _http = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(45) };

    public Task<StatusView> StatusAsync(CancellationToken cancellationToken) => GetAsync<StatusView>("/status", cancellationToken);

    public Task<List<HealthReading>> HealthAsync(CancellationToken cancellationToken) => GetAsync<List<HealthReading>>("/health", cancellationToken);

    public Task<UpdateView> UpdateAsync(CancellationToken cancellationToken) => GetAsync<UpdateView>("/update", cancellationToken);

    public Task<UpdateView> CheckForUpdateAsync(CancellationToken cancellationToken) => SendAsync<UpdateView>(HttpMethod.Post, "/update/check", null, cancellationToken);

    public Task<UpdateView> InstallUpdateAsync(CancellationToken cancellationToken) => SendAsync<UpdateView>(HttpMethod.Post, "/update", null, cancellationToken);

    public Task<List<ModuleView>> ModulesAsync(CancellationToken cancellationToken) => GetAsync<List<ModuleView>>("/modules", cancellationToken);

    public Task<JobsView> JobsAsync(CancellationToken cancellationToken) => GetAsync<JobsView>("/jobs", cancellationToken);

    public Task<JobDetailView> JobAsync(string id, CancellationToken cancellationToken) => GetAsync<JobDetailView>("/jobs/" + id, cancellationToken);

    /// <summary>Queues a job. Problems with its values come back by input, to show beside each.</summary>
    public async Task<(IReadOnlyList<JobView> Queued, ApiProblem? Problem)> QueueAsync(NewJob job, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync("/jobs", job, ApiJson.Options, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return (await ReadAsync<List<JobView>>(response, cancellationToken).ConfigureAwait(false), null);
        return ([], await ProblemAsync(response, cancellationToken).ConfigureAwait(false));
    }

    public Task CancelAsync(string id, CancellationToken cancellationToken) => SendAsync<JobView>(HttpMethod.Post, $"/jobs/{id}/cancel", null, cancellationToken, conflictIsFine: true);

    public Task MoveAsync(string id, int to, CancellationToken cancellationToken) =>
        SendAsync<JobView>(HttpMethod.Post, $"/jobs/{id}/move", JsonContent.Create(new MoveJob(to), options: ApiJson.Options), cancellationToken, conflictIsFine: true);

    public Task PauseAsync(bool paused, CancellationToken cancellationToken) =>
        SendAsync<QueueView>(HttpMethod.Post, paused ? "/queue/pause" : "/queue/resume", null, cancellationToken);

    public Task<AgentSettings> SettingsAsync(CancellationToken cancellationToken) => GetAsync<AgentSettings>("/settings", cancellationToken);

    public Task<AgentSettings> SaveSettingsAsync(AgentSettings settings, CancellationToken cancellationToken) =>
        SendAsync<AgentSettings>(HttpMethod.Put, "/settings", JsonContent.Create(settings, options: ApiJson.Options), cancellationToken);

    /// <summary>The names of the secrets saved on the Mac. Never their values.</summary>
    public Task<List<string>> SecretsAsync(CancellationToken cancellationToken) => GetAsync<List<string>>("/secrets", cancellationToken);

    /// <summary>Saves a secret on the Mac. Returns why not, or null.</summary>
    public async Task<string?> SaveSecretAsync(string name, string value, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http.PutAsJsonAsync("/secrets/" + name, new SecretValue(value), ApiJson.Options, cancellationToken)
            .ConfigureAwait(false);
        return response.IsSuccessStatusCode ? null : (await ProblemAsync(response, cancellationToken).ConfigureAwait(false)).Message;
    }

    public Task RemoveSecretAsync(string name, CancellationToken cancellationToken) =>
        SendAsync<List<string>>(HttpMethod.Delete, "/secrets/" + name, null, cancellationToken);

    /// <summary>Sends a file from this PC to the Mac, where it can be a module's input. Only its name's type is used there.</summary>
    public async Task<FileView> UploadAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream file = File.OpenRead(path);
        return await SendAsync<FileView>(HttpMethod.Post, "/files?name=" + Uri.EscapeDataString(Path.GetFileName(path)), new StreamContent(file), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Every file on the Mac: results, and files sent from this PC. Newest first.</summary>
    public Task<List<FileView>> FilesAsync(CancellationToken cancellationToken) => GetAsync<List<FileView>>("/files", cancellationToken);

    /// <summary>Deletes a file on the Mac. The agent refuses one that a job still waiting needs.</summary>
    public Task DeleteFileAsync(string id, CancellationToken cancellationToken) => SendEmptyAsync(HttpMethod.Delete, "/files/" + id, cancellationToken);

    /// <summary>Removes a finished job from the history. Its results stay.</summary>
    public Task RemoveJobAsync(string id, CancellationToken cancellationToken) => SendEmptyAsync(HttpMethod.Delete, "/jobs/" + id, cancellationToken);

    public Task ClearFinishedAsync(CancellationToken cancellationToken) => SendEmptyAsync(HttpMethod.Post, "/jobs/clear", cancellationToken);

    private async Task SendEmptyAsync(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await EnsureAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves a file from the Mac, to a temporary name first, so a half-downloaded one never looks finished.</summary>
    public async Task DownloadAsync(string id, string to, CancellationToken cancellationToken)
    {
        string partial = to + ".download";
        try
        {
            using HttpResponseMessage response = await _http.GetAsync("/files/" + id, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            await EnsureAsync(response, cancellationToken).ConfigureAwait(false);
            await using (Stream from = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (FileStream file = File.Create(partial))
                await from.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            // Not overwrite: something else may have taken the name meanwhile, and nothing is ever overwritten.
            File.Move(partial, to, overwrite: false);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    /// <summary>Live updates, until the connection ends. Any it can't read are skipped.</summary>
    public async IAsyncEnumerable<AgentEvent> EventsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using Stream stream = await _http.GetStreamAsync("/events", cancellationToken).ConfigureAwait(false);
        await foreach (SseItem<string> item in SseParser.Create(stream).EnumerateAsync(cancellationToken).ConfigureAwait(false))
        {
            AgentEvent? update;
            try
            {
                update = JsonSerializer.Deserialize<AgentEvent>(item.Data, ApiJson.Options);
            }
            catch (JsonException)
            {
                continue; // from another version: what this app knows of the rest still counts
            }
            if (update is not null)
                yield return update;
        }
    }

    public void Dispose() => _http.Dispose();

    private Task<T> GetAsync<T>(string path, CancellationToken cancellationToken) => SendAsync<T>(HttpMethod.Get, path, null, cancellationToken);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken, bool conflictIsFine = false)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (conflictIsFine && response.StatusCode == HttpStatusCode.Conflict)
            return default!; // it had already moved on, which is what was wanted
        await EnsureAsync(response, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
            throw new AgentException((await ProblemAsync(response, cancellationToken).ConfigureAwait(false)).Message);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(ApiJson.Options, cancellationToken).ConfigureAwait(false)
                ?? throw new AgentException("The agent on the Mac answered with nothing.");
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new AgentException("The agent on the Mac answered in a way this app doesn't understand. Update the agent, or this app.");
        }
    }

    /// <summary>What went wrong, as the agent put it; or, from one that doesn't know the request at all, that it is too old.</summary>
    private static async Task<ApiProblem> ProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            if (await response.Content.ReadFromJsonAsync<ApiProblem>(ApiJson.Options, cancellationToken).ConfigureAwait(false) is { Message: { Length: > 0 } } problem)
                return problem;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            // Not one of its own answers.
        }
        return new ApiProblem(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed
            ? AgentException.TooOld
            : $"The agent on the Mac said no ({(int)response.StatusCode}).");
    }
}
