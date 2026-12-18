using System.Diagnostics;

namespace Modelr.Kit;

/// <summary>
/// One speed limit for every download on the Mac at once, however many there are: the agent sets it from its settings,
/// and every download that goes through the agent waits its turn here.
/// </summary>
public static class Bandwidth
{
    // A little allowed at once, so a download doesn't stutter while staying within the limit over each second.
    private static readonly TimeSpan Burst = TimeSpan.FromMilliseconds(250);

    private static readonly Lock Gate = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long _bytesPerSecond;
    private static TimeSpan _next;

    /// <summary>The limit in bytes a second, or 0 for none. Changing it applies at once, to downloads already going too.</summary>
    public static long BytesPerSecond
    {
        get => Interlocked.Read(ref _bytesPerSecond);
        set => Interlocked.Exchange(ref _bytesPerSecond, Math.Max(0, value));
    }

    /// <summary>Waits until these bytes may be taken, which with no limit is at once.</summary>
    public static async Task UseAsync(int bytes, CancellationToken cancellationToken)
    {
        long limit = BytesPerSecond;
        if (limit <= 0 || bytes <= 0)
            return;
        TimeSpan wait;
        lock (Gate)
        {
            TimeSpan now = Clock.Elapsed;
            TimeSpan start = _next > now ? _next : now;
            _next = start + TimeSpan.FromSeconds((double)bytes / limit);
            wait = _next - now - Burst;
        }
        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
    }
}
