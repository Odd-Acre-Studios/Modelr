using System.Globalization;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>
/// Reads how far a program has got from its output, and reports it as a part of the whole job: a job of two steps can give
/// the first 0 to 15 and the second 15 to 100. Understands the progress bars Python tools draw (tqdm's "45%|####  | 9/20 [")
/// and a plain "step 3/8".
/// </summary>
/// <param name="steps">
/// Only count a bar of this many steps: a tool may draw other bars first, such as one for loading its model.
/// </param>
/// <param name="only">Only count lines that contain this, such as the name of the bar that matters.</param>
/// <param name="passes">
/// For a tool that draws its bar again from the start for each stage: each stage's share of this part, in order.
/// </param>
public sealed partial class ProgressLines(
    IModuleContext context, int from = 0, int to = 100, int? steps = null, string? only = null, IReadOnlyList<int>? passes = null)
{
    private int _last = -1;
    private string? _lastLine;
    private int _pass = -1;
    private int _passPercent = int.MaxValue;

    /// <summary>
    /// Reports what the line says, if anything. False for a progress bar redrawn at the same place, which is not worth
    /// showing again: such a bar redraws many times a second.
    /// </summary>
    public bool Read(string line)
    {
        if (line == _lastLine)
            return false; // the same bar, drawn again
        _lastLine = line;
        if ((only is null || line.Contains(only, StringComparison.Ordinal) ? Percent(line, steps) : null) is not { } percent)
            return true;
        int overall = from + ((to - from) * Within(Math.Clamp(percent, 0, 100)) / 100);
        if (overall == _last)
            return false;
        _last = overall;
        context.Progress(overall);
        return true;
    }

    /// <summary>How far through the whole part, given how far through the stage the bar is.</summary>
    private int Within(int percent)
    {
        if (passes is not { Count: > 0 })
            return percent;
        if (percent < _passPercent || _pass < 0)
            _pass = Math.Min(_pass + 1, passes.Count - 1); // drawn again from the start: the next stage
        _passPercent = percent;
        int total = Math.Max(1, passes.Sum());
        return (100 * passes.Take(_pass).Sum() + (passes[_pass] * percent)) / total;
    }

    /// <summary>Reports the start of this part, for a step whose program says nothing of its progress.</summary>
    public void Start() => context.Progress(_last = from);

    /// <summary>How far the line says it has got, from 0 to 100, or null if it doesn't say.</summary>
    public static int? Percent(string line, int? steps = null)
    {
        if (steps is not null)
        {
            Match counted = Count().Match(line) is { Success: true } c ? c : Step().Match(line);
            return counted.Success && int.Parse(counted.Groups[2].Value, CultureInfo.InvariantCulture) == steps
                ? 100 * int.Parse(counted.Groups[1].Value, CultureInfo.InvariantCulture) / steps.Value
                : null;
        }
        if (Bar().Match(line) is { Success: true } bar)
            return int.Parse(bar.Groups[1].Value, CultureInfo.InvariantCulture);
        if ((Count().Match(line) is { Success: true } count ? count : Step().Match(line)) is { Success: true } found
            && int.Parse(found.Groups[2].Value, CultureInfo.InvariantCulture) is > 0 and var total)
            return 100 * int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture) / total;
        return null;
    }

    [GeneratedRegex(@"(\d{1,3})%\s*\|")]
    private static partial Regex Bar();

    // A bar without its percent: "9/20 [00:03<00:04, 2.1it/s]".
    [GeneratedRegex(@"\b(\d+)/(\d+)\s+\[")]
    private static partial Regex Count();

    [GeneratedRegex(@"\bstep\s+(\d+)\s*/\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex Step();
}
