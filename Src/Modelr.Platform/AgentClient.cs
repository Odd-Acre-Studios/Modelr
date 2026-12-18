using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Core.Health;

namespace Modelr.Platform;

/// <summary>The agent's API, through the open connection.</summary>
public sealed class AgentClient(int port) : IDisposable
{
    private readonly HttpClient _http = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(45) };

    public Task<StatusView> StatusAsync(CancellationToken cancellationToken) => GetAsync<StatusView>("/status", cancellationToken);

    public Task<List<HealthReading>> HealthAsync(CancellationToken cancellationToken) => GetAsync<List<HealthReading>>("/health", cancellationToken);

    public Task<UpdateView> UpdateAsync(CancellationToken cancellationToken) => GetAsync<UpdateView>("/update", cancellationToken);

    public Task<UpdateView> CheckForUpdateAsync(CancellationToken cancellationToken) => PostAsync<UpdateView>("/update/check", cancellationToken);

    public Task<UpdateView> InstallUpdateAsync(CancellationToken cancellationToken) => PostAsync<UpdateView>("/update", cancellationToken);

    public Task<List<ModuleView>> ModulesAsync(CancellationToken cancellationToken) => GetAsync<List<ModuleView>>("/modules", cancellationToken);

    public Task<JobsView> JobsAsync(CancellationToken cancellationToken) => GetAsync<JobsView>("/jobs", cancellationToken);

    public Task<JobDetailView> JobAsync(string id, CancellationToken cancellationToken) => GetAsync<JobDetailView>("/jobs/" + id, cancellationToken);

    /// <summary>Queues a job. Problems with its values come back by input, to show beside each.</summary>
    public async Task<(IReadOnlyList<JobView> Queued, ApiProblem? Problem)> QueueAsync(NewJob job, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync("/jobs", job, ApiJson.Options, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return ((await response.Content.ReadFromJsonAsync<List<JobView>>(ApiJson.Options, cancellationToken).ConfigureAwait(false))!, null);
        return ([], await response.Content.ReadFromJsonAsync<ApiProblem>(ApiJson.Options, cancellationToken).ConfigureAwait(false));
    }

    public Task CancelAsync(string id, CancellationToken cancellationToken) => _http.PostAsync($"/jobs/{id}/cancel", null, cancellationToken);

    public Task MoveAsync(string id, int to, CancellationToken cancellationToken) =>
        _http.PostAsJsonAsync($"/jobs/{id}/move", new MoveJob(to), ApiJson.Options, cancellationToken);

    public Task PauseAsync(bool paused, CancellationToken cancellationToken) =>
        _http.PostAsync(paused ? "/queue/pause" : "/queue/resume", null, cancellationToken);

    /// <summary>Sends a file from this PC to the Mac, where it can be a module's input. Only its name's type is used there.</summary>
    public async Task<FileView> UploadAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream file = File.OpenRead(path);
        using var content = new StreamContent(file);
        using HttpResponseMessage response = await _http.PostAsync("/files?name=" + Uri.EscapeDataString(Path.GetFileName(path)), content, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new IOException((await response.Content.ReadFromJsonAsync<ApiProblem>(ApiJson.Options, cancellationToken).ConfigureAwait(false))?.Message
                ?? "The Mac didn't take the file.");
        return (await response.Content.ReadFromJsonAsync<FileView>(ApiJson.Options, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Saves a file from the Mac, to a temporary name first, so a half-downloaded one never looks finished.</summary>
    public async Task DownloadAsync(string id, string to, CancellationToken cancellationToken)
    {
        string partial = to + ".download";
        try
        {
            await using (Stream from = await _http.GetStreamAsync("/files/" + id, cancellationToken).ConfigureAwait(false))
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

    /// <summary>The names of the secrets saved on the Mac. Never their values.</summary>
    public Task<List<string>> SecretsAsync(CancellationToken cancellationToken) => GetAsync<List<string>>("/secrets", cancellationToken);

    /// <summary>Saves a secret on the Mac. Returns why not, or null.</summary>
    public async Task<string?> SaveSecretAsync(string name, string value, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http.PutAsJsonAsync("/secrets/" + name, new SecretValue(value), ApiJson.Options, cancellationToken)
            .ConfigureAwait(false);
        return response.IsSuccessStatusCode
            ? null
            : (await response.Content.ReadFromJsonAsync<ApiProblem>(ApiJson.Options, cancellationToken).ConfigureAwait(false))?.Message ?? "It wasn't saved.";
    }

    public Task RemoveSecretAsync(string name, CancellationToken cancellationToken) => _http.DeleteAsync("/secrets/" + name, cancellationToken);

    /// <summary>Live updates, until the connection ends.</summary>
    public async IAsyncEnumerable<AgentEvent> EventsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using Stream stream = await _http.GetStreamAsync("/events", cancellationToken).ConfigureAwait(false);
        await foreach (SseItem<string> item in SseParser.Create(stream).EnumerateAsync(cancellationToken).ConfigureAwait(false))
        {
            if (JsonSerializer.Deserialize<AgentEvent>(item.Data, ApiJson.Options) is { } update)
                yield return update;
        }
    }

    public void Dispose() => _http.Dispose();

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken) =>
        (await _http.GetFromJsonAsync<T>(path, ApiJson.Options, cancellationToken).ConfigureAwait(false))!;

    private async Task<T> PostAsync<T>(string path, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http.PostAsync(path, null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(ApiJson.Options, cancellationToken).ConfigureAwait(false))!;
    }
}
