using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Modelr.Core.Modules;

namespace Modelr.Agent.Mac;

/// <summary>Ollama on this computer, through its own API. Only its loaded models are touched, never its settings.</summary>
public sealed class Ollama(HttpClient http, Func<int> port) : ILanguageModels
{
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan UnloadLimit = TimeSpan.FromMinutes(1);

    public async Task<IReadOnlyList<string>> LoadedAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(AnswerLimit);
        try
        {
            LoadedModels? loaded = await http.GetFromJsonAsync<LoadedModels>(Url("ps"), limit.Token).ConfigureAwait(false);
            return [.. (loaded?.Models ?? []).Select(m => m.Name)];
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException)
        {
            return []; // not installed or not running, so nothing is in memory
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return [];
        }
    }

    public async Task UnloadAsync(Action<string> say, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(UnloadLimit);
        try
        {
            foreach (string model in await LoadedAsync(limit.Token).ConfigureAwait(false))
            {
                say($"Unloading {model} to free memory");
                // No prompt and a keep-alive of 0 is how Ollama is told to unload a model.
                using HttpResponseMessage response = await http
                    .PostAsJsonAsync(Url("generate"), new Unload(model, 0), limit.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
            }
            while ((await LoadedAsync(limit.Token).ConfigureAwait(false)).Count > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(500), limit.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new ModuleFailedException("Ollama didn't unload its models: " + exception.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ModuleFailedException("Ollama is still using the memory. Stop what it is doing and try again.");
        }
    }

    private Uri Url(string call) => new($"http://127.0.0.1:{port()}/api/{call}");

    private sealed record LoadedModels([property: JsonPropertyName("models")] IReadOnlyList<LoadedModel>? Models);

    private sealed record LoadedModel([property: JsonPropertyName("name")] string Name);

    private sealed record Unload(
        [property: JsonPropertyName("model")] string Model, [property: JsonPropertyName("keep_alive")] int KeepAlive);
}
