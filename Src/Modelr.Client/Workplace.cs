using Modelr.Core.Diagnostics;
using Modelr.Files;

namespace Modelr.Client;

/// <summary>What a program without a window needs to make things here: the same settings and record of results as the app.</summary>
public sealed class Workplace : IDisposable
{
    private readonly FileDiagSink _sink;

    /// <param name="program">Names its log, so it doesn't mix with the app's.</param>
    public Workplace(AppPaths paths, string program)
    {
        _sink = new FileDiagSink(paths.Logs, program);
        Log = new DiagLog(_sink, new LogRedactor());
        Preferences = new Preferences(new AppSettingsFile(paths.Settings), Log);
        var results = new ResultFiles(paths.Results);
        Making = new Making(Preferences, results, Log);
        Keeper = new ResultKeeper(Preferences, results, Log);
    }

    public DiagLog Log { get; }

    public Preferences Preferences { get; }

    public Making Making { get; }

    public ResultKeeper Keeper { get; }

    public void Dispose() => _sink.Dispose();
}
