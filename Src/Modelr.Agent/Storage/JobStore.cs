using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Modelr.Core.Jobs;

namespace Modelr.Agent.Storage;

/// <summary>A file the agent knows: a job's result, or one sent from the PC.</summary>
/// <param name="Module">The module that made it, kept with it so it outlives the job; null for a file sent from the PC.</param>
/// <param name="About">What it was made from, such as the prompt.</param>
public sealed record StoredFile(
    string Id, string? JobId, string Name, string Path, long Bytes, DateTimeOffset CreatedUtc, string? Module = null, string? About = null);

/// <summary>
/// The jobs, in SQLite, so they survive a restart. One connection behind one lock: every call is short. A job's state
/// changes only as <see cref="JobRules.CanChange"/> allows, and only from the state it is really in.
/// </summary>
public sealed class JobStore : IDisposable
{
    /// <summary>How much of each job's output is kept: the end, where the reason for a failure is.</summary>
    public const int LinesKept = 500;

    // Append a migration for every change; never edit one that has shipped. Only ever add: after a failed update, the
    // version before has to work with what the newer one left.
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE jobs (
            id TEXT PRIMARY KEY, kind TEXT NOT NULL, module TEXT NOT NULL, input TEXT NOT NULL, state TEXT NOT NULL,
            place INTEGER NOT NULL, created TEXT NOT NULL, started TEXT, finished TEXT, message TEXT);
        CREATE INDEX jobs_by_state ON jobs (state, place);
        CREATE TABLE lines (
            job TEXT NOT NULL REFERENCES jobs (id), n INTEGER NOT NULL, text TEXT NOT NULL,
            PRIMARY KEY (job, n)) WITHOUT ROWID;
        CREATE TABLE files (
            id TEXT PRIMARY KEY, job TEXT REFERENCES jobs (id), name TEXT NOT NULL, path TEXT NOT NULL,
            bytes INTEGER NOT NULL, created TEXT NOT NULL);
        CREATE INDEX files_by_job ON files (job);
        CREATE TABLE facts (name TEXT PRIMARY KEY, value TEXT NOT NULL);
        """,
        "ALTER TABLE jobs ADD COLUMN heat INTEGER;",
        "ALTER TABLE jobs ADD COLUMN model TEXT;",
        """
        ALTER TABLE files ADD COLUMN module TEXT; ALTER TABLE files ADD COLUMN about TEXT;
        UPDATE files SET
            module = (SELECT module FROM jobs WHERE jobs.id = files.job),
            about = (SELECT json_extract(input, '$.prompt') FROM jobs WHERE jobs.id = files.job)
        WHERE job IS NOT NULL;
        """,
        "ALTER TABLE jobs ADD COLUMN used TEXT;",
    ];

    private readonly Lock _gate = new();
    private readonly SqliteConnection _connection;
    private readonly TimeProvider _time;

    public JobStore(string path, TimeProvider time)
    {
        _time = time;
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _connection.Open();
        Run("PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA foreign_keys = ON;");
        for (long next = (long)Scalar("PRAGMA user_version")!; next < Migrations.Length; next++)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            Run(Migrations[next]);
            Run($"PRAGMA user_version = {next + 1}");
            transaction.Commit();
        }
    }

    public Job Add(JobKind kind, string module, IReadOnlyDictionary<string, string> values, string? model = null)
    {
        var job = new Job(Guid.CreateVersion7().ToString("N"), kind, module, values, _time.GetUtcNow()) { Model = model };
        lock (_gate)
        {
            Run("""
                INSERT INTO jobs (id, kind, module, input, state, place, created, model)
                VALUES ($id, $kind, $module, $input, 'Queued', (SELECT coalesce(max(place), 0) + 1 FROM jobs), $created, $model)
                """,
                ("$id", job.Id), ("$kind", kind.ToString()), ("$module", module), ("$model", model),
                ("$input", JsonSerializer.Serialize(values)), ("$created", Text(job.CreatedUtc)));
        }
        return job;
    }

    /// <summary>Changes a job's state if it is still in <paramref name="from"/>; false if it has moved on.</summary>
    public bool TryChange(string id, JobState from, JobState to, string? message = null, int? highestHeat = null, JobUse? use = null)
    {
        if (!JobRules.CanChange(from, to))
            throw new InvalidOperationException($"A job can't go from {from} to {to}.");
        string time = to == JobState.Running ? "started" : "finished";
        lock (_gate)
        {
            return Run($"UPDATE jobs SET state = $to, message = $message, heat = $heat, used = $used, {time} = $now WHERE id = $id AND state = $from",
                ("$to", to.ToString()), ("$message", message), ("$heat", highestHeat), ("$used", use is null ? null : JsonSerializer.Serialize(use)), ("$now", Text(_time.GetUtcNow())), ("$id", id),
                ("$from", from.ToString())) == 1;
        }
    }

    /// <summary>Marks jobs left running by an agent that stopped without warning. Returns how many.</summary>
    public int InterruptRunning()
    {
        lock (_gate)
        {
            return Run("""
                UPDATE jobs SET state = 'Interrupted', finished = $now, message = 'The agent stopped while this was running.'
                WHERE state = 'Running'
                """, ("$now", Text(_time.GetUtcNow())));
        }
    }

    public Job? Get(string id) => Jobs("WHERE id = $id", ("$id", id)).FirstOrDefault();

    /// <summary>What runs now, the one that started first at the front.</summary>
    public IReadOnlyList<Job> Running() => Jobs("WHERE state = 'Running' ORDER BY started, id");

    public IReadOnlyList<Job> Queued() => Jobs("WHERE state = 'Queued' ORDER BY place");

    /// <summary>Finished jobs, newest first.</summary>
    public IReadOnlyList<Job> Finished(int most) =>
        Jobs("WHERE state NOT IN ('Queued', 'Running') ORDER BY finished DESC, id DESC LIMIT $most", ("$most", most));

    /// <summary>Moves a job within the queue; false if it isn't waiting any more.</summary>
    public bool Move(string id, int to)
    {
        lock (_gate)
        {
            List<string> queue = [.. Queued().Select(j => j.Id)];
            if (!queue.Contains(id))
                return false;
            List<long> places = Read("SELECT place FROM jobs WHERE state = 'Queued' ORDER BY place", r => r.GetInt64(0));
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach ((string moved, long place) in JobRules.Move(queue, id, to).Zip(places))
                Run("UPDATE jobs SET place = $place WHERE id = $id", ("$place", place), ("$id", moved));
            transaction.Commit();
            return true;
        }
    }

    public void AddLine(string job, int number, string text)
    {
        lock (_gate)
        {
            Run("INSERT INTO lines (job, n, text) VALUES ($job, $n, $text)", ("$job", job), ("$n", number), ("$text", text));
            Run("DELETE FROM lines WHERE job = $job AND n <= $old", ("$job", job), ("$old", number - LinesKept));
        }
    }

    public IReadOnlyList<string> Lines(string job) =>
        Read("SELECT text FROM lines WHERE job = $job ORDER BY n", r => r.GetString(0), ("$job", job));

    public StoredFile AddFile(string? job, string name, string path, long bytes, string? module = null, string? about = null)
    {
        var file = new StoredFile(Guid.CreateVersion7().ToString("N"), job, name, path, bytes, _time.GetUtcNow(), module, about);
        lock (_gate)
        {
            Run("""
                INSERT INTO files (id, job, name, path, bytes, created, module, about)
                VALUES ($id, $job, $name, $path, $bytes, $created, $module, $about)
                """,
                ("$id", file.Id), ("$job", job), ("$name", name), ("$path", path), ("$bytes", bytes),
                ("$created", Text(file.CreatedUtc)), ("$module", module), ("$about", about));
        }
        return file;
    }

    /// <summary>Every file on the Mac, results and files sent from the PC, newest first.</summary>
    public IReadOnlyList<StoredFile> AllFiles() => Files("ORDER BY rowid DESC", "");

    /// <summary>Forgets a file. Removing it from the disk is the caller's part.</summary>
    public bool DeleteFile(string id)
    {
        lock (_gate)
            return Run("DELETE FROM files WHERE id = $id", ("$id", id)) > 0;
    }

    /// <summary>
    /// Removes a job that has finished from the history, with its output. Its results stay: they keep what made them.
    /// False if it hasn't finished, or isn't there.
    /// </summary>
    public bool DeleteFinished(string id)
    {
        lock (_gate)
        {
            if (Scalar("SELECT state FROM jobs WHERE id = $id", ("$id", id)) is not string state
                || Enum.Parse<JobState>(state) is JobState.Queued or JobState.Running)
                return false;
            using SqliteTransaction transaction = _connection.BeginTransaction();
            Run("UPDATE files SET job = NULL WHERE job = $id", ("$id", id));
            Run("DELETE FROM lines WHERE job = $id", ("$id", id));
            Run("DELETE FROM jobs WHERE id = $id", ("$id", id));
            transaction.Commit();
            return true;
        }
    }

    /// <summary>Removes every finished job from the history. Returns how many.</summary>
    public int ClearFinished()
    {
        List<string> finished = [.. Finished(int.MaxValue).Select(j => j.Id)];
        return finished.Count(DeleteFinished);
    }

    public StoredFile? File(string id) => Files("WHERE id = $id", id).FirstOrDefault();

    /// <summary>A job's results, in the order it made them.</summary>
    public IReadOnlyList<StoredFile> Results(string job) => Files("WHERE job = $id ORDER BY rowid", job);

    /// <summary>A small thing to remember between runs, such as why the queue is paused.</summary>
    public string? Fact(string name)
    {
        lock (_gate)
            return (string?)Scalar("SELECT value FROM facts WHERE name = $name", ("$name", name));
    }

    public void SetFact(string name, string? value)
    {
        lock (_gate)
        {
            Run("DELETE FROM facts WHERE name = $name", ("$name", name));
            if (value is not null)
                Run("INSERT INTO facts (name, value) VALUES ($name, $value)", ("$name", name), ("$value", value));
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _connection.Dispose();
    }

    private List<Job> Jobs(string where, params (string, object?)[] values) =>
        Read("SELECT id, kind, module, input, created, state, started, finished, message, heat, model, used FROM jobs " + where, r =>
            new Job(r.GetString(0), Enum.Parse<JobKind>(r.GetString(1)), r.GetString(2),
                JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(3)) ?? [], Time(r.GetString(4)))
            {
                State = Enum.Parse<JobState>(r.GetString(5)),
                StartedUtc = r.IsDBNull(6) ? null : Time(r.GetString(6)),
                FinishedUtc = r.IsDBNull(7) ? null : Time(r.GetString(7)),
                Message = r.IsDBNull(8) ? null : r.GetString(8),
                HighestHeat = r.IsDBNull(9) ? null : r.GetInt32(9),
                Model = r.IsDBNull(10) ? null : r.GetString(10),
                Use = r.IsDBNull(11) ? null : JsonSerializer.Deserialize<JobUse>(r.GetString(11)),
            }, values);

    private List<StoredFile> Files(string where, string id) =>
        Read("SELECT id, job, name, path, bytes, created, module, about FROM files " + where, r =>
            new StoredFile(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4),
                Time(r.GetString(5)), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7)), ("$id", id));

    private List<T> Read<T>(string sql, Func<SqliteDataReader, T> row, params (string, object?)[] values)
    {
        lock (_gate)
        {
            using SqliteCommand command = Command(sql, values);
            using SqliteDataReader reader = command.ExecuteReader();
            List<T> rows = [];
            while (reader.Read())
                rows.Add(row(reader));
            return rows;
        }
    }

    private int Run(string sql, params (string, object?)[] values)
    {
        using SqliteCommand command = Command(sql, values);
        return command.ExecuteNonQuery();
    }

    private object? Scalar(string sql, params (string, object?)[] values)
    {
        using SqliteCommand command = Command(sql, values);
        return command.ExecuteScalar();
    }

    private SqliteCommand Command(string sql, (string Name, object? Value)[] values)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in values)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private static string Text(DateTimeOffset time) => time.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Time(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
}
