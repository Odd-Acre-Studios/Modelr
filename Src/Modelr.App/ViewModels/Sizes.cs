using Avalonia.Data.Converters;

namespace Modelr.App.ViewModels;

public static class Sizes
{
    /// <summary>Room for a few prompts, one per line.</summary>
    public static readonly FuncValueConverter<bool, double> PromptHeight = new(isPrompt => isPrompt ? 110 : 0);

    /// <summary>A size as people say it: 1 KB, 250 MB, 15.2 GB.</summary>
    public static string Bytes(long bytes) => bytes switch
    {
        < 1_000_000 => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Max(1, (bytes + 999) / 1000)} KB"),
        < 1_000_000_000 => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / 1e6:0} MB"),
        _ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / 1e9:0.#} GB"),
    };
}
