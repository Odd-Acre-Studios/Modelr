using System.Globalization;
using System.Text.RegularExpressions;

namespace Modelr.Core.Modules;

/// <summary>A job's checked values, as a module reads them. An optional input left empty is null.</summary>
public sealed class InputValues(IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string> filePaths)
{
    public string? Optional(string id) => values.GetValueOrDefault(id);

    public string Text(string id) =>
        Optional(id) ?? throw new InvalidOperationException($"There is no value for '{id}'.");

    public long Integer(string id) => long.Parse(Text(id), CultureInfo.InvariantCulture);

    public double Number(string id) => double.Parse(Text(id), CultureInfo.InvariantCulture);

    /// <summary>Where a file input is on this computer.</summary>
    public string? FilePath(string id) => filePaths.GetValueOrDefault(id);
}

/// <summary>The values to use, and what is wrong with any that can't be used, by input id.</summary>
public sealed record CheckedValues(
    IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string> Problems);

/// <summary>Checks a job's values. The app and the agent both use it, so they can't disagree.</summary>
public static partial class ValueRules
{
    public const int LongestText = 10_000;

    public static CheckedValues Check(ModuleDescription description, IReadOnlyDictionary<string, string> given)
    {
        Dictionary<string, string> values = [];
        Dictionary<string, string> problems = [];
        foreach (InputDescription input in description.Inputs)
        {
            string? value = given.GetValueOrDefault(input.Id);
            if (string.IsNullOrWhiteSpace(value))
                value = input.Default;
            if (string.IsNullOrWhiteSpace(value))
            {
                if (input.Required)
                    problems[input.Id] = "This is needed.";
                continue;
            }
            if (Problem(input, value) is { } problem)
                problems[input.Id] = problem;
            else
                values[input.Id] = value;
        }
        foreach (string unknown in given.Keys.Where(id => description.Inputs.All(i => i.Id != id)))
            problems[unknown] = "This module has no such input.";
        return new CheckedValues(values, problems);
    }

    /// <summary>What is wrong with one value, or null.</summary>
    public static string? Problem(InputDescription input, string value)
    {
        switch (input.Type)
        {
            case InputType.Text:
                if (value.Length > LongestText)
                    return $"This can be {LongestText} characters at most.";
                // A null character would cut a program's argument short.
                return value.Contains('\0') ? "This has a character that can't be used." : null;
            case InputType.Name:
                return Name().IsMatch(value) ? null : "Use up to 80 letters, digits, - and _.";
            case InputType.Integer:
                return long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole)
                    ? OutOfRange(input, whole)
                    : "This should be a whole number.";
            case InputType.Number:
                const NumberStyles Style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
                return double.TryParse(value, Style, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
                    ? OutOfRange(input, number)
                    : "This should be a number.";
            case InputType.Choice:
                return input.Choices.Contains(value) ? null : "This should be one of: " + string.Join(", ", input.Choices) + ".";
            case InputType.File:
                return FileId().IsMatch(value) ? null : "This should be the id of a file.";
            default:
                return "This kind of input isn't known.";
        }
    }

    private static string? OutOfRange(InputDescription input, double value)
    {
        if (value < input.Min)
            return string.Create(CultureInfo.InvariantCulture, $"This should be {input.Min} or more.");
        return value > input.Max ? string.Create(CultureInfo.InvariantCulture, $"This should be {input.Max} or less.") : null;
    }

    // \z, not $, which would let a line break through at the end.
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,80}\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"^[0-9a-f]{32}\z")]
    private static partial Regex FileId();
}
