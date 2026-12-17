using Avalonia.Data.Converters;

namespace Modelr.App.ViewModels;

public static class Sizes
{
    /// <summary>Room for a few prompts, one per line.</summary>
    public static readonly FuncValueConverter<bool, double> PromptHeight = new(isPrompt => isPrompt ? 110 : 0);
}
