using Modelr.Core.Api;
using Modelr.Core.Modules;

namespace Modelr.Client;

/// <summary>
/// A file an input can take: one already on the Mac, or one on this PC, which is sent to the Mac when the job is queued.
/// Once sent it stays sent, so queuing again doesn't send it again.
/// </summary>
public sealed class FileChoice
{
    private FileChoice(FileView? onMac, string? onPc) => (OnMac, OnPc) = (onMac, onPc);

    public FileView? OnMac { get; private set; }

    public string? OnPc { get; }

    public string Name => OnMac?.Name ?? Path.GetFileName(OnPc!);

    /// <summary>Beside its name in the list.</summary>
    public string Where => OnPc is not null ? (OnMac is null ? "on this PC, sent when you make it" : "from this PC")
        : OnMac is { FromPc: true } ? "sent from this PC" : "";

    public bool NeedsSending => OnMac is null;

    public static FileChoice Mac(FileView file) => new(file, null);

    public static FileChoice Pc(string path) => new(null, path);

    public void Sent(FileView file) => OnMac = file;

    /// <summary>Its copy on the Mac was deleted: it is sent again when next used.</summary>
    public void Unsent() => OnMac = null;

    /// <summary>Whether an input takes a file of this name's type.</summary>
    public static bool Takes(InputDescription input, string name) =>
        input.Accepts.Contains(Path.GetExtension(name).TrimStart('.'), StringComparer.OrdinalIgnoreCase);

    /// <summary>The file a person means: a path on this PC, or the name or id of one on the Mac. Of several with that name, the newest.</summary>
    public static async Task<(FileChoice? File, string? Problem)> FindAsync(
        AgentClient client, InputDescription input, string typed, CancellationToken cancellationToken)
    {
        string text = typed.Trim().Trim('"');
        if (File.Exists(text))
            return Problem(input, text) is { } wrong ? (null, wrong) : (Pc(Path.GetFullPath(text)), null);
        FileView? found = (await client.FilesAsync(cancellationToken)).Where(f => f.Id == text || f.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.CreatedUtc).FirstOrDefault();
        if (found is null)
            return (null, $"There is no file {text} here, or of that name on the Mac.");
        return Problem(input, found.Name) is { } unfit ? (null, unfit) : (Mac(found), null);
    }

    /// <summary>Why an input can't take a file of this name, or null if it can.</summary>
    public static string? Problem(InputDescription input, string name) =>
        Takes(input, name) ? null : $"This takes {string.Join(", ", input.Accepts)} files.";
}
