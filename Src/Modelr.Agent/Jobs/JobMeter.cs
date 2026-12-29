using Modelr.Agent.Mac;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Agent.Jobs;

/// <summary>Measures one job while it runs: what its own programs use, and how fast it gets on alone and beside another.</summary>
internal sealed class JobMeter(TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly HashSet<int> _programs = [];
    private Dictionary<int, TimeSpan> _spent = [];
    private long _looked = time.GetTimestamp();
    private double _processorSeconds, _measuredSeconds, _graphics, _graphicsSeconds;
    private double? _most;
    private long? _memory;
    private JobPace? _alone, _shared;
    private (long At, int Changes)? _did;

    /// <summary>How many processors it kept busy at the last look; null before the first.</summary>
    public double? Processors { get; private set; }

    /// <summary>
    /// How many processors to leave it, once it has got to its real work: at least one for each program it runs itself. Those that
    /// have to wait for a processor look less busy than they are. Going by that alone, a job behind this one would start more, and
    /// make them wait longer still.
    /// </summary>
    public double? Needs
    {
        get
        {
            lock (_gate)
                return _did is not null && Processors is { } busy ? Math.Max(busy, _programs.Count) : null;
        }
    }

    public void Started(int program)
    {
        lock (_gate)
            _programs.Add(program);
    }

    public void Ended(int program)
    {
        lock (_gate)
            _programs.Remove(program);
    }

    /// <param name="programs">Every program running now, or null if that can't be read.</param>
    public void Look(IReadOnlyList<ProgramTime>? programs, HealthReading reading)
    {
        lock (_gate)
        {
            double seconds = time.GetElapsedTime(_looked).TotalSeconds;
            if (seconds <= 0)
                return;
            _looked = time.GetTimestamp();
            if (programs is not null)
            {
                Dictionary<int, TimeSpan> now = Own(programs);
                // One that wasn't there at the last look started since, so all of its time counts.
                double busy = now.Sum(p => Math.Max(0, (p.Value - _spent.GetValueOrDefault(p.Key)).TotalSeconds));
                _spent = now;
                Processors = busy / seconds;
                _processorSeconds += busy;
                _measuredSeconds += seconds;
                _most = Math.Max(_most ?? 0, Processors.Value);
            }
            if (reading.GpuPercent is { } graphics)
            {
                _graphics += graphics * seconds;
                _graphicsSeconds += seconds;
            }
            if (reading.MemoryUsedBytes is { } memory)
                _memory = Math.Max(_memory ?? 0, memory);
        }
    }

    /// <summary>It got on by this much. Only the time from one of these to the next counts, so the start and the end don't.</summary>
    /// <param name="changes">How often the job beside it has changed: a stretch with a change in it is neither alone nor shared.</param>
    /// <param name="shared">Null for a time that says nothing about either.</param>
    public void Did(double amount, bool? shared, int changes)
    {
        lock (_gate)
        {
            if (_did is { } last && last.Changes == changes && shared is { } beside)
            {
                JobPace pace = (beside ? _shared : _alone) ?? new(0, 0);
                pace = new(pace.Done + amount, pace.Seconds + time.GetElapsedTime(last.At).TotalSeconds);
                (_alone, _shared) = beside ? (_alone, pace) : (pace, _shared);
            }
            _did = (time.GetTimestamp(), changes);
        }
    }

    public JobUse Use()
    {
        lock (_gate)
        {
            return new JobUse
            {
                Processors = _measuredSeconds > 0 ? _processorSeconds / _measuredSeconds : null,
                MostProcessors = _most,
                GraphicsPercent = _graphicsSeconds > 0 ? _graphics / _graphicsSeconds : null,
                MostMemoryBytes = _memory,
                Alone = _alone,
                Shared = _shared,
            };
        }
    }

    /// <summary>The time of its programs, and of all that those started.</summary>
    private Dictionary<int, TimeSpan> Own(IReadOnlyList<ProgramTime> programs)
    {
        ILookup<int, ProgramTime> children = programs.ToLookup(p => p.Parent);
        Dictionary<int, TimeSpan> own = [];
        var waiting = new Queue<ProgramTime>(programs.Where(p => _programs.Contains(p.Id)));
        while (waiting.TryDequeue(out ProgramTime? program))
        {
            if (!own.TryAdd(program.Id, program.Processor))
                continue;
            foreach (ProgramTime child in children[program.Id])
                waiting.Enqueue(child);
        }
        return own;
    }
}
