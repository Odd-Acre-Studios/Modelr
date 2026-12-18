using System.Text.Json;
using System.Text.Json.Serialization;
using Modelr.Core.Health;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;

namespace Modelr.Core.Api;

/// <summary>How the app and the agent write JSON to each other.</summary>
public static class ApiJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    public static void Apply(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    }

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Apply(options);
        return options;
    }
}

public sealed record StatusView(
    UpdateView Update, QueueView Queue, int? Heat, int HeatLimit, long FreeDiskBytes, IReadOnlyList<string> LanguageModels);

/// <param name="Paused">Held until you continue it.</param>
/// <param name="Reason">Why it is paused or waiting.</param>
public sealed record QueueView(bool Paused, string? Reason, string? RunningJob);

public enum ModuleState
{
    Ready,
    NeedsSetup,

    /// <summary>It is broken. The other modules aren't affected.</summary>
    Unavailable,
}

public sealed record ModuleView(string Id, ModuleState State, ModuleDescription? Description, string? Problem, IReadOnlyList<RequirementView> Missing);

public sealed record RequirementView(string Id, string Plan, long DownloadBytes);

public sealed record NewJob(string Module)
{
    public JobKind Kind { get; init; }

    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();

    /// <summary>How many times to queue it.</summary>
    public int Times { get; init; } = 1;
}

/// <summary>A secret to save on the Mac. Sent once; nothing ever sends it back.</summary>
public sealed record SecretValue(string? Value);

/// <param name="To">The new place in the queue, counted from 0.</param>
public sealed record MoveJob(int To);

/// <summary>A file, by id. Where it is on the Mac is never sent.</summary>
public sealed record FileView(string Id, string Name, long Bytes, DateTimeOffset CreatedUtc);

public sealed record JobView(Job Job, int? Percent, IReadOnlyList<FileView> Results);

/// <param name="Lines">The end of its output.</param>
public sealed record JobDetailView(Job Job, int? Percent, IReadOnlyList<FileView> Results, IReadOnlyList<string> Lines);

public sealed record JobsView(JobView? Running, IReadOnlyList<JobView> Queued, IReadOnlyList<JobView> Finished);

/// <param name="Fields">What is wrong with each input, by id.</param>
public sealed record ApiProblem(string Message, IReadOnlyDictionary<string, string>? Fields = null);

/// <summary>A live update: exactly one of these is set, apart from a line, which says whose it is.</summary>
public sealed record AgentEvent
{
    public JobView? Job { get; init; }

    public string? LineOf { get; init; }

    public string? Line { get; init; }

    public QueueView? Queue { get; init; }

    public HealthReading? Health { get; init; }
}
