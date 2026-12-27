namespace Modelr.Agent.Updates;

/// <summary>
/// The installed agent's folder, shared with Deploy/start.sh. Plain files say which version to run:
/// <c>current</c>, <c>previous</c> to go back to, <c>trying</c> while a new one hasn't proved itself, and <c>failed</c>
/// for one that didn't. start.sh goes back by itself, so a new version that can't start can't lock anyone out.
/// </summary>
public sealed class InstallFolder(string root)
{
    public string Versions { get; } = Path.Combine(root, "versions");

    public string? Current => Read("current");

    public string? Previous => Read("previous");

    public string? Trying => Read("trying");

    /// <summary>The last version that didn't start, if nothing has been installed since.</summary>
    public string? Failed => Read("failed");

    public string VersionFolder(string version) => Path.Combine(Versions, version);

    /// <summary>Makes a downloaded version the one to run next, on trial.</summary>
    public void SwitchTo(string version)
    {
        string old = Current ?? throw new InvalidOperationException("The install folder doesn't say which version is current.");
        Delete("failed");
        // In this order, a power cut at any point leaves something that runs and can go back.
        Write("previous", old);
        Write("trying", version);
        Write("current", version);
    }

    /// <summary>The running version works: keep it, take its scripts, and clear out all but the one before.</summary>
    public void Confirm(string version)
    {
        Take(version, "start.sh");
        Take(version, "modelr");
        Delete("trying");
        foreach (string folder in Directory.EnumerateDirectories(Versions))
        {
            if (Path.GetFileName(folder) is var name && name != version && name != Previous)
                Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Puts a script that came with a version in place of the one there.</summary>
    private void Take(string version, string script)
    {
        string from = Path.Combine(VersionFolder(version), script);
        if (!File.Exists(from))
            return;
        // Renamed into place, because the one being replaced can be running right now.
        string fresh = Path.Combine(root, script + ".new");
        File.Copy(from, fresh, overwrite: true);
        File.Move(fresh, Path.Combine(root, script), overwrite: true);
    }

    private string? Read(string name)
    {
        string path = Path.Combine(root, name);
        return File.Exists(path) && File.ReadAllText(path).Trim() is { Length: > 0 } text ? text : null;
    }

    private void Write(string name, string text)
    {
        string path = Path.Combine(root, name);
        File.WriteAllText(path + ".new", text + "\n");
        File.Move(path + ".new", path, overwrite: true);
    }

    private void Delete(string name) => File.Delete(Path.Combine(root, name));
}
