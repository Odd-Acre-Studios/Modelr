namespace Modelr.Client.Prints;

public static class PrintLink
{
    /// <summary>
    /// The web address that was typed, or null if it isn't one. Only these are opened: Windows would run a file or program named
    /// in its place.
    /// </summary>
    public static string? Address(string typed)
    {
        string text = typed.Trim();
        if (text.Length > 0 && !text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out Uri? address) && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
            && address.Host.Contains('.', StringComparison.Ordinal) ? address.AbsoluteUri : null;
    }
}
