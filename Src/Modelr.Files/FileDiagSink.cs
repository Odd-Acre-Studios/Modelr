using System.Globalization;
using Modelr.Core.Diagnostics;

namespace Modelr.Files;

/// <summary>The log file: one line per entry, in UTC. Rolls to <c>name.1.log</c> at 5 MB so it can't grow forever.</summary>
public sealed class FileDiagSink : IDiagSink, IDisposable
{
    private const long MaxBytes = 5 * 1024 * 1024;

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly bool _alsoToConsole;
    private StreamWriter? _writer;

    public FileDiagSink(string folder, string name, bool alsoToConsole = false)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, name + ".log");
        _alsoToConsole = alsoToConsole;
    }

    public void Write(DiagLevel level, string scope, string message)
    {
        string line = string.Create(CultureInfo.InvariantCulture,
            $"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss.fff}Z [{level.ToString().ToUpperInvariant()}] {scope}: {message}");
        lock (_gate)
        {
            if (_alsoToConsole)
                Console.WriteLine(line);
            try
            {
                _writer ??= Open();
                if (_writer.BaseStream.Length > MaxBytes)
                {
                    _writer.Dispose();
                    File.Move(_path, Path.ChangeExtension(_path, ".1.log"), overwrite: true);
                    _writer = Open();
                }
                _writer.WriteLine(line);
            }
            catch (IOException)
            {
                // Logging must never stop the agent (a full disk, a file held open).
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private StreamWriter Open() =>
        new(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
}
