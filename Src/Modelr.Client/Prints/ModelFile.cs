using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Modelr.Client.Prints;

/// <summary>What a 3MF says about itself. It is a zip, and came from anywhere: only so much of it is ever read.</summary>
public static partial class ModelFile
{
    private const int MostOfText = 64 * 1024, MostOfPicture = 16 * 1024 * 1024;

    /// <summary>The plate as the slicer last drew it, or else the picture its maker gave it.</summary>
    private static readonly string[] Pictures =
        ["Metadata/plate_1.png", "Auxiliaries/.thumbnails/thumbnail_middle.png", "Metadata/thumbnail.png", "Thumbnails/thumbnail.png"];

    public static IReadOnlyList<string> Types { get; } = ["3mf", "stl", "step", "stp", "obj"];

    public static bool Takes(string path) => Types.Contains(Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase);

    /// <summary>What it is and who made it, such as "Belly mug by Someone", or empty.</summary>
    public static string Design(string path) => Read(path, zip =>
    {
        if (Entry(zip, "3D/3dmodel.model") is not { } model)
            return "";
        // It is at the start, before a model that can be hundreds of megabytes.
        Dictionary<string, string> said = [];
        foreach (Match match in Metadata().Matches(Encoding.UTF8.GetString(Start(model, MostOfText))))
            said.TryAdd(match.Groups[1].Value, WebUtility.HtmlDecode(match.Groups[2].Value).Trim());
        string title = said.GetValueOrDefault("Title", ""), by = said.GetValueOrDefault("Designer", "");
        return title.Length > 0 && by.Length > 0 ? $"{title} by {by}" : title;
    }) ?? "";

    /// <summary>Its picture, as a PNG, or null.</summary>
    public static byte[]? Picture(string path) => Read(path, zip =>
        Pictures.Select(name => Entry(zip, name)).FirstOrDefault(e => e is { Length: > 0 and <= MostOfPicture }) is { } picture
            ? Start(picture, MostOfPicture) : null);

    private static T? Read<T>(string path, Func<ZipArchive, T?> read) where T : class
    {
        if (!Path.GetExtension(path).Equals(".3mf", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(path);
            return read(zip);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            return null; // it can still be printed, or the slicer says what is wrong with it
        }
    }

    private static ZipArchiveEntry? Entry(ZipArchive zip, string name) =>
        zip.Entries.FirstOrDefault(e => e.FullName.TrimStart('/').Equals(name, StringComparison.OrdinalIgnoreCase));

    private static byte[] Start(ZipArchiveEntry entry, int most)
    {
        using Stream from = entry.Open();
        var start = new byte[Math.Min(most, Math.Max(0, entry.Length))];
        return start[..from.ReadAtLeast(start, start.Length, throwOnEndOfStream: false)];
    }

    [GeneratedRegex("<metadata name=\"(Title|Designer)\"[^>]*>([^<]*)<")]
    private static partial Regex Metadata();
}
