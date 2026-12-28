using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Modelr.Client.Lab;

/// <summary>A playtest build that describes its heroes and fights, with its rules program ready to be asked.</summary>
public sealed record LabBuild(string Path, LabGuide Guide, string Program)
{
    /// <summary>Far more than a rules program needs: a zip that would unpack to more is refused.</summary>
    private const long MostBytes = 500_000_000;

    public string Title => $"{Guide.Game} {Guide.Version}";

    /// <summary>
    /// Reads a build, and unpacks its rules program into a folder of its own under <paramref name="folder"/>. Those of other builds
    /// there are cleared away.
    /// </summary>
    public static Task<(LabBuild? Build, string? Problem)> OpenAsync(string path, string folder, CancellationToken cancellationToken) =>
        Task.Run(() => Open(path, folder, cancellationToken), cancellationToken);

    private static (LabBuild? Build, string? Problem) Open(string path, string folder, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
            return (null, "That build isn't there any more: " + path);
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(LabGuide.FileName) is not { } entry)
                return (null, "This build has nothing for the Fight lab. It needs a lab.json, which newer playtest builds have.");
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            (LabGuide? guide, string? problem) = LabGuide.Read(reader.ReadToEnd());
            if (guide is null)
                return (null, problem);
            string own = System.IO.Path.Combine(folder, Key(path));
            if (Unpack(zip, guide.Program, own, cancellationToken) is not { } program)
                return (null, "This build's rules program is missing.");
            ClearOthers(folder, own);
            return (new LabBuild(path, guide, program), null);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return (null, "This build can't be read: " + exception.Message);
        }
    }

    /// <summary>Everything beside the program in the zip, and nothing else.</summary>
    private static string? Unpack(ZipArchive zip, string program, string own, CancellationToken cancellationToken)
    {
        string root = System.IO.Path.GetFullPath(own) + System.IO.Path.DirectorySeparatorChar;
        string wanted = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, program));
        string beside = program.Contains('/') ? program[..(program.LastIndexOf('/') + 1)] : "";
        // Only a folder of its own: without one, "beside it" would be the whole game.
        if (beside.Length == 0 || !wanted.StartsWith(root, StringComparison.OrdinalIgnoreCase) || zip.GetEntry(program) is null)
            return null;
        ZipArchiveEntry[] files = [.. zip.Entries.Where(e => e.FullName.StartsWith(beside, StringComparison.Ordinal) && e.Name.Length > 0)];
        if (files.Sum(f => f.Length) > MostBytes)
            throw new InvalidDataException("its rules program is far too big.");
        foreach (ZipArchiveEntry file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string to = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, file.FullName));
            if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("a file in it would land outside its folder.");
            if (File.Exists(to) && new FileInfo(to).Length == file.Length)
                continue; // unpacked before, and maybe running
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
            file.ExtractToFile(to, overwrite: true);
        }
        return wanted;
    }

    /// <summary>Another folder for a build that was made again under the same name.</summary>
    private static string Key(string path)
    {
        var file = new FileInfo(path);
        string what = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
        return "program-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(what)))[..16];
    }

    private static void ClearOthers(string folder, string own)
    {
        foreach (string other in Directory.EnumerateDirectories(folder, "program-*").Where(d => d != own))
        {
            try
            {
                Directory.Delete(other, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Still in use, by another window: next time, then.
            }
        }
    }
}
