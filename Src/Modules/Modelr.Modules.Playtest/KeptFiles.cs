using System.IO.Compression;
using System.Text.Json.Serialization;

namespace Modelr.Modules.Playtest;

/// <summary>What became of the files the runs kept, for the report.</summary>
/// <param name="CutOff">The seeds still being played when the job was stopped, whose files are as they were at that moment.</param>
internal sealed record KeptSummary(int Runs, int Files, long Bytes, IReadOnlyList<int> CutOff, IReadOnlyList<LeftOut> LeftOut)
{
    public static KeptSummary Nothing { get; } = new(0, 0, 0, [], []);

    /// <summary>False for a game that keeps no files, whose report then says nothing about it.</summary>
    [JsonIgnore]
    public bool Any => Files > 0 || LeftOut.Count > 0;
}

/// <summary>Something a run kept that isn't in the zip, or not all of it.</summary>
internal sealed record LeftOut(int Seed, string Why);

/// <summary>
/// Packs what the runs leave in their keep folders, each as it ends: that way they never add up on the disk unpacked, and little
/// is left to do when the job is stopped and has seconds to save its report. The zip grows in the job's work folder, and
/// becomes the job's result with the rest of the report in it. Whatever goes wrong here is noted and never thrown, because the
/// results of the runs matter more.
/// </summary>
internal sealed class KeptFiles(string zip, KeptLimits limits, Func<string, Stream> create, Action<string> say) : IDisposable
{
    /// <summary>What even an empty file counts as, so a great many small ones reach the limit too.</summary>
    private const long SmallestFile = 4096;

    /// <summary>Left free on the disk for everything else, the report included.</summary>
    private const long SpareSpace = 1_000_000_000;

    private const string NotPacked = "The zip with the kept files couldn't be written, so none of them were kept.";

    private readonly SemaphoreSlim _one = new(1);
    private readonly byte[] _buffer = new byte[128 * 1024];
    private readonly List<int> _seeds = [];
    private readonly List<int> _cutOff = [];
    private readonly List<LeftOut> _leftOut = [];
    private Stream? _stream;
    private ZipArchive? _archive;
    private bool _broken;
    private long _used;
    private int _files;
    private long _bytes;
    private long _stoppedAt = long.MaxValue;

    /// <summary>To ask for only when no run is being packed.</summary>
    public KeptSummary Summary => new(_seeds.Count, _files, _bytes, [.. _cutOff.Order()], [.. _leftOut.OrderBy(l => l.Seed)]);

    /// <summary>The job is being stopped. The agent waits only so long, so soon no more is packed.</summary>
    public void HurryUp() => Interlocked.CompareExchange(ref _stoppedAt, Environment.TickCount64, long.MaxValue);

    /// <summary>Packs what a run kept, if anything. Nothing the run started may still be running.</summary>
    /// <param name="folder">The run's own folder.</param>
    /// <param name="cutOff">It was stopped with the job, so it has no result.</param>
    public async Task AddAsync(int seed, string folder, bool cutOff)
    {
        await _one.WaitAsync().ConfigureAwait(false);
        try
        {
            Pack(seed, new DirectoryInfo(Path.Combine(folder, Contract.KeepName)), cutOff);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!_seeds.Contains(seed))
                _seeds.Add(seed);
            Break(exception);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// Adds the rest of the report and moves the zip to where results go. False if there is no zip: nothing was kept, or it
    /// couldn't be written. The report then needs a zip of its own.
    /// </summary>
    public bool Finish(string to, Action<ZipArchive> addRest)
    {
        if (_archive is null)
            return false;
        try
        {
            addRest(_archive);
            _archive.Dispose();
            _archive = null;
            _stream!.Dispose();
            File.Move(zip, to);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Break(exception);
            return false;
        }
    }

    public void Dispose()
    {
        Close();
        _one.Dispose();
    }

    /// <summary>
    /// A name in the zip that stays inside the run's folder wherever it is unpacked. A Mac allows characters in a name that mean
    /// something else in a path on Windows.
    /// </summary>
    internal static string EntryName(int seed, IEnumerable<string> path) => $"seed-{seed}/" + string.Join('/', path.Select(SafeName));

    private static string SafeName(string name)
    {
        string safe = string.Concat(name.Select(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c) ? '_' : c));
        return safe.Trim('.', ' ').Length == 0 ? new string('_', safe.Length) : safe;
    }

    private void Pack(int seed, DirectoryInfo keep, bool cutOff)
    {
        if (!keep.Exists)
            return;
        var found = new Found();
        bool fits = IsLink(keep) ? found.SkipLink() : Look(keep, [], found);
        // Whole or not at all: half of a run's files could pass for all of them.
        string? whyNot = !fits ? $"Its files came to more than {Report.Size(limits.Run)}, the most for one run, so none of them were kept."
            : found.Files.Count == 0 ? null
            : _broken ? NotPacked
            : _used + found.Counted > limits.Job
                ? $"Its files didn't fit in the {Report.Size(limits.Job)} for the whole job, so none of them were kept."
            : TooLate ? "The job was being stopped, with no time left to pack its files, so none of them were kept."
            : new DriveInfo(Path.GetDirectoryName(zip)!).AvailableFreeSpace < found.Bytes + SpareSpace
                ? "The disk was nearly full, so none of its files were kept."
            : null;
        if (whyNot is not null)
        {
            _leftOut.Add(new LeftOut(seed, whyNot));
            return;
        }
        if (found.Files.Count > 0)
            Pack(seed, found, cutOff);
        if (found.Links > 0)
            _leftOut.Add(new LeftOut(seed, "It kept links to other files or folders. Links aren't followed."));
        if (found.Unreadable.Count > 0)
            _leftOut.Add(new LeftOut(seed, $"Not everything it kept could be read: {found.Unreadable[0]}"
                + (found.Unreadable.Count > 1 ? $" and {found.Unreadable.Count - 1} more." : ".")));
    }

    private bool TooLate => Environment.TickCount64 - Interlocked.Read(ref _stoppedAt) >= limits.AfterStop.TotalMilliseconds;

    private void Pack(int seed, Found found, bool cutOff)
    {
        _used += found.Counted;
        _seeds.Add(seed);
        if (cutOff)
            _cutOff.Add(seed);
        if (_archive is null)
        {
            _stream = create(zip);
            _archive = new ZipArchive(_stream, ZipArchiveMode.Create, leaveOpen: true);
        }
        // Two names can become the same once they are safe, or differ only in case, which Windows doesn't tell apart.
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        int before = _files;
        foreach ((FileInfo file, string[] path) in found.Files)
        {
            string name = EntryName(seed, path);
            while (!names.Add(name))
                name += "_";
            if (!Copy(file, name))
                found.Unreadable.Add(string.Join('/', path));
        }
        if (_files > before)
            return;
        _seeds.Remove(seed);
        _cutOff.Remove(seed);
    }

    /// <summary>False if the file can't be read. A zip that can't be written throws.</summary>
    private bool Copy(FileInfo file, string name)
    {
        FileStream? from = null;
        try
        {
            // An empty one isn't opened: a pipe looks like that too, and opening it would wait forever.
            if (file.Length > 0)
                from = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        using (from)
        {
            ZipArchiveEntry entry = _archive!.CreateEntry(name, CompressionLevel.Fastest);
            // A zip can't hold other years.
            if (file.LastWriteTime.Year is >= 1980 and <= 2107)
                entry.LastWriteTime = file.LastWriteTime;
            using Stream to = entry.Open();
            while (from is not null)
            {
                int read;
                try
                {
                    read = from.Read(_buffer);
                }
                catch (IOException)
                {
                    return false;
                }
                if (read == 0)
                    break;
                to.Write(_buffer, 0, read);
                _bytes += read;
            }
        }
        _files++;
        return true;
    }

    /// <summary>Finds what is in a folder and those in it. False as soon as it is too much for one run.</summary>
    private bool Look(DirectoryInfo folder, string[] path, Found found)
    {
        try
        {
            foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
            {
                string[] at = [.. path, entry.Name];
                if (IsLink(entry))
                    found.SkipLink();
                else if (entry is DirectoryInfo inner)
                {
                    if (!Look(inner, at, found))
                        return false;
                }
                else if (entry is FileInfo file)
                {
                    found.Files.Add((file, at));
                    found.Bytes += file.Length;
                    found.Counted += Math.Max(SmallestFile, file.Length);
                    if (found.Counted > limits.Run)
                        return false;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            found.Unreadable.Add(string.Join('/', [Contract.KeepName, .. path]));
        }
        return true;
    }

    /// <summary>Symbolic links and, on Windows, junctions: they could lead to anything on the computer.</summary>
    private static bool IsLink(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>A zip that failed halfway can't be read, so everything in it is lost. Its space may be what the report needs.</summary>
    private void Break(Exception exception)
    {
        say("The files the runs kept couldn't be packed: " + exception.Message);
        _broken = true;
        Close();
        try
        {
            File.Delete(zip);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // It goes with the work folder when the job is over.
        }
        _leftOut.RemoveAll(l => _seeds.Contains(l.Seed));
        _leftOut.AddRange(_seeds.Select(seed => new LeftOut(seed, NotPacked)));
        _seeds.Clear();
        _cutOff.Clear();
        _files = 0;
        _bytes = 0;
    }

    private void Close()
    {
        try
        {
            using (_stream)
                _archive?.Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // Only reached when the zip isn't wanted anymore.
        }
        _archive = null;
        _stream = null;
    }

    private sealed class Found
    {
        public List<(FileInfo File, string[] Path)> Files { get; } = [];

        public List<string> Unreadable { get; } = [];

        public long Bytes { get; set; }

        /// <summary>Toward the limits.</summary>
        public long Counted { get; set; }

        public int Links { get; private set; }

        /// <summary>Always true: leaving out a link doesn't stop the rest.</summary>
        public bool SkipLink() => ++Links > 0;
    }
}

/// <summary>How much the runs may keep.</summary>
/// <param name="Run">Bytes for one run. It also limits how long packing one can take.</param>
/// <param name="Job">Bytes for all runs together, before they are packed.</param>
/// <param name="AfterStop">How long after the job is told to stop a run's files are still packed.</param>
internal sealed record KeptLimits(long Run, long Job, TimeSpan AfterStop);
