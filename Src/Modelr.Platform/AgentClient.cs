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
