using System.IO.Compression;
using System.Security.Cryptography;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.Blender;

/// <summary>
/// An add-on for Blender, or the files one uses, as one zip at an exact version. Kept in a home of its own for Blender, so
/// nothing a person set up in Blender on the Mac changes, and nothing there can change what a job gets.
/// </summary>
/// <param name="into">Where in Blender's home it goes.</param>
internal sealed class BlenderFiles(string name, string url, string sha256, long bytes, string into, string plan) : IRequirement
{
    /// <summary>As on Windows, below the folder for programs' settings: scripts written there find an add-on's files by this path.</summary>
    private static readonly string[] AsOnWindows = ["Blender Foundation", "Blender", "5.3"];

    public string Id => name;

    public string Plan => plan;

    public long DownloadBytes => bytes;

    /// <summary>What stands in for Windows' APPDATA.</summary>
    public static string Settings(IModuleContext context) => Path.Combine(context.ToolsFolder, "blender-home");

    public static string Home(IModuleContext context) => Path.Combine([Settings(context), .. AsOnWindows]);

    private string Marker(IModuleContext context) => Path.Combine(Settings(context), "installed", $"{name}-{sha256[..12]}");

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) => Task.FromResult(File.Exists(Marker(context)));

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string zip = Path.Combine(Settings(context), name + ".zip");
        await Download.FileAsync(context, new Uri(url), zip, async path =>
        {
            await using FileStream file = File.OpenRead(path);
            return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false)) == sha256;
        }, cancellationToken).ConfigureAwait(false);
        Unpack(zip, Path.Combine(Home(context), into));
        File.Delete(zip);
        Directory.CreateDirectory(Path.GetDirectoryName(Marker(context))!);
        await File.WriteAllTextAsync(Marker(context), "", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Unpacks over what is there: several asset packs share one folder. An add-on's zip may hold it in a folder of its own.</summary>
    internal static void Unpack(string zip, string folder)
    {
        Directory.CreateDirectory(folder);
        using ZipArchive archive = ZipFile.OpenRead(zip);
        string? manifest = archive.Entries.Select(e => e.FullName).Where(n => n.EndsWith("blender_manifest.toml", StringComparison.Ordinal)).MinBy(n => n.Length);
        string inside = manifest?[..^"blender_manifest.toml".Length] ?? "";
        string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        foreach (ZipArchiveEntry entry in archive.Entries.Where(e => e.Name.Length > 0 && e.FullName.StartsWith(inside, StringComparison.Ordinal)))
        {
            string path = Path.GetFullPath(Path.Combine(folder, entry.FullName[inside.Length..]));
            if (!path.StartsWith(root, StringComparison.Ordinal))
                throw new ModuleFailedException("The download has a file that would land outside its folder. It wasn't used.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, overwrite: true);
        }
    }
}
