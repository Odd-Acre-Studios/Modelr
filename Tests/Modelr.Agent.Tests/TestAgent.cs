using System.Net.Http.Json;
using System.Text.Json;
using Modelr.Agent.Mac;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Agent.Tests;

/// <summary>The real agent on a free port, with its own folder, a fake computer, and the fake modules.</summary>
internal sealed class TestAgent : IAsyncDisposable
{
    private readonly bool _ownsFolder;

    private TestAgent(AgentHost host, string folder, bool ownsFolder, FakeMachine machine, FakeLanguageModels models, MemorySink sink)
    {
        Host = host;
        Folder = folder;
        _ownsFolder = ownsFolder;
        Machine = machine;
        Models = models;
        Sink = sink;
        Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Port}") };
    }

    public AgentHost Host { get; }

    public string Folder { get; }

    public FakeMachine Machine { get; }

    public FakeLanguageModels Models { get; }

    public MemorySink Sink { get; }

    public HttpClient Http { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static string NewFolder() => Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"));

    public static async Task<TestAgent> StartAsync(
        string? folder = null, FakeMachine? machine = null, Func<AgentOptions, AgentOptions>? change = null)
    {
        string data = folder ?? NewFolder();
        machine ??= new FakeMachine();
        var models = new FakeLanguageModels();
        var sink = new MemorySink();
        var options = new AgentOptions(data)
        {
            Port = 0,
            RecheckEvery = TimeSpan.FromMilliseconds(50),
            HealthEvery = TimeSpan.FromMilliseconds(50),
            WatchedHealthEvery = TimeSpan.FromMilliseconds(50),
            ConfirmAfter = TimeSpan.FromMilliseconds(200),
            StopLimit = TimeSpan.FromSeconds(2),
        };
        options = change?.Invoke(options) ?? options;
        var host = new AgentHost(options, sink, machine, _ => models);
        await host.StartAsync();
        return new TestAgent(host, data, folder is null, machine, models, sink);
    }

    public static Dictionary<string, string> Fake(string what = "write", string prompt = "a fox") =>
        new() { ["prompt"] = prompt, ["name"] = "fox", ["do"] = what };

    public async Task<T> GetAsync<T>(string path) => (await Http.GetFromJsonAsync<T>(path, ApiJson.Options, Token))!;

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null) =>
        Http.PostAsync(path, body is null ? null : JsonContent.Create(body, options: ApiJson.Options), Token);

    public async Task<IReadOnlyList<JobView>> QueueAsync(NewJob job)
    {
        using HttpResponseMessage response = await PostAsync("/jobs", job);
        string text = await response.Content.ReadAsStringAsync(Token);
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return JsonSerializer.Deserialize<List<JobView>>(text, ApiJson.Options)!;
    }

    public async Task<string> QueueFakeAsync(string what = "write", string prompt = "a fox") =>
        (await QueueAsync(new NewJob("fake") { Values = Fake(what, prompt) })).Single().Job.Id;

    /// <summary>Queues one job and waits for it.</summary>
    public async Task<JobDetailView> RunAsync(NewJob job) => await FinishedAsync((await QueueAsync(job)).Single().Job.Id);

    public async Task<JobDetailView> RunFakeAsync(string what = "write", string prompt = "a fox") =>
        await FinishedAsync(await QueueFakeAsync(what, prompt));

    public Task<JobDetailView> JobAsync(string id) => GetAsync<JobDetailView>("/jobs/" + id);

    /// <summary>The text of a job's one result, fetched as the app would.</summary>
    public Task<string> ReadResultAsync(JobDetailView job) => Http.GetStringAsync("/files/" + job.Results.Single().Id, Token);

    public async Task<JobDetailView> FinishedAsync(string id)
    {
        JobDetailView? job = null;
        await UntilAsync(async () => (job = await JobAsync(id)).Job.State is not (JobState.Queued or JobState.Running), "the job finishes");
        return job!;
    }

    /// <summary>Waits for a line of a job's output, such as "child 1234", and returns what follows the word.</summary>
    public async Task<string> LineAsync(string id, string start)
    {
        string? line = null;
        await UntilAsync(async () =>
        {
            line = (await JobAsync(id)).Lines.FirstOrDefault(l => l.StartsWith(start, StringComparison.Ordinal));
            return line is not null;
        }, $"the job says '{start}'");
        return line![start.Length..].Trim();
    }

    public static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while (!await condition())
        {
            if (limit.IsCancellationRequested)
                throw new TimeoutException("Waited too long until " + what + ".");
            await Task.Delay(20, CancellationToken.None);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await Host.DisposeAsync();
        if (_ownsFolder)
            await TestFolder.DeleteAsync(Folder);
    }
}

internal sealed class FakeMachine : IMachine
{
    public int? Heat { get; set; } = 0;

    /// <summary>The program that is "running", if any.</summary>
    public string? Running { get; set; }

    public long Free { get; set; } = 1_000_000_000_000;

    /// <summary>What reading the gauges throws, if anything.</summary>
    public Exception? HealthProblem { get; set; }

    public Task<int?> ReadHeatAsync(CancellationToken cancellationToken) => Task.FromResult(Heat);

    public Task<HealthReading> ReadHealthAsync(string folder, CancellationToken cancellationToken) => HealthProblem is null
        ? Task.FromResult(new HealthReading(DateTimeOffset.UtcNow) { CpuPercent = 42, MemoryUsedBytes = 10L << 30, MemoryTotalBytes = MemoryTotal })
        : throw HealthProblem;

    public long MemoryTotal { get; set; } = 64L << 30;

    public Task<IReadOnlyList<ProgramTime>?> ReadProgramsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ProgramTime>?>(null);

    public string? FindRunning(IReadOnlyList<string> programs) => programs.FirstOrDefault(p => p == Running);

    public long FreeBytes(string folder) => Free;
}

internal sealed class FakeLanguageModels : ILanguageModels
{
    public IReadOnlyList<string> Loaded { get; set; } = [];

    public Task<IReadOnlyList<string>> LoadedAsync(CancellationToken cancellationToken) => Task.FromResult(Loaded);

    public Task UnloadAsync(Action<string> say, CancellationToken cancellationToken)
    {
        foreach (string model in Loaded)
            say("Unloading " + model);
        Loaded = [];
        return Task.CompletedTask;
    }
}

internal sealed class MemorySink : IDiagSink
{
    private readonly List<string> _lines = [];

    public string Text
    {
        get
        {
            lock (_lines)
                return string.Join('\n', _lines);
        }
    }

    public void Write(DiagLevel level, string scope, string message)
    {
        lock (_lines)
            _lines.Add($"[{level}] {scope}: {message}");
    }
}
