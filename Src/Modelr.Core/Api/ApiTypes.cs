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
/// <param name="RunningJob">The one that started first, when several run side by side.</param>
public sealed record QueueView(bool Paused, string? Reason, string? RunningJob)
{
    /// <summary>The jobs running beside it, if any. Empty from an agent before 0.21.</summary>
    public IReadOnlyList<string> AlsoRunning { get; init; } = [];
}

public enum ModuleState
{
    Ready,
    NeedsSetup,

    /// <summary>It is broken. The other modules aren't affected.</summary>
    Unavailable,
}

/// <param name="Missing">What it needs whichever model is used.</param>
public sealed record ModuleView(string Id, ModuleState State, ModuleDescription? Description, string? Problem, IReadOnlyList<RequirementView> Missing)
{
    /// <summary>Whether each of its models is set up, in the order the module lists them. Empty from an older agent.</summary>
    public IReadOnlyList<ModelView> Models { get; init; } = [];
}

/// <param name="Missing">What it needs as well, before it can be used.</param>
public sealed record ModelView(string Id, IReadOnlyList<RequirementView> Missing);

public sealed record RequirementView(string Id, string Plan, long DownloadBytes);

public sealed record NewJob(string Module)
{
    public JobKind Kind { get; init; }

    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();

    /// <summary>How many times to queue it.</summary>
    public int Times { get; init; } = 1;

    /// <summary>The model to use, or to set up: one the module lists. Null means its first.</summary>
    public string? Model { get; init; }
}

/// <summary>A secret to save on the Mac. Sent once; nothing ever sends it back.</summary>
public sealed record SecretValue(string? Value);

/// <param name="To">The new place in the queue, counted from 0.</param>
public sealed record MoveJob(int To);

/// <summary>A file, by id. Where it is on the Mac is never sent.</summary>
public sealed record FileView(string Id, string Name, long Bytes, DateTimeOffset CreatedUtc)
{
    /// <summary>The module that made it; null for a file sent from the PC. Kept with the file, so clearing jobs keeps it.</summary>
    public string? Module { get; init; }

    /// <summary>The job that made it, so the PC can put it where that job's results go. Null from an agent before 0.13.</summary>
    public string? JobId { get; init; }

    /// <summary>What it was made from, such as its prompt, to show beside it.</summary>
    public string? About { get; init; }

    /// <summary>Sent from the PC to be an input, rather than made on the Mac.</summary>
    public bool FromPc { get; init; }
}

public sealed record JobView(Job Job, int? Percent, IReadOnlyList<FileView> Results);

/// <param name="Lines">The end of its output.</param>
public sealed record JobDetailView(Job Job, int? Percent, IReadOnlyList<FileView> Results, IReadOnlyList<string> Lines);

/// <param name="Running">The one that started first, when several run side by side.</param>
public sealed record JobsView(JobView? Running, IReadOnlyList<JobView> Queued, IReadOnlyList<JobView> Finished)
{
    /// <summary>The jobs running beside it, if any. Empty from an agent before 0.21.</summary>
    public IReadOnlyList<JobView> AlsoRunning { get; init; } = [];

    [JsonIgnore]
    public IEnumerable<JobView> AllRunning => Running is null ? AlsoRunning : [Running, .. AlsoRunning];

    /// <summary>Everything that hasn't ended.</summary>
    [JsonIgnore]
    public IEnumerable<JobView> Going => AllRunning.Concat(Queued);
}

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
