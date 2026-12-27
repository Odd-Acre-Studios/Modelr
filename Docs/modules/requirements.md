# What a module installs

A module lists what it needs as `IRequirement`s, in order. Each says whether it is there (`IsMetAsync`), what it would do (`Describe`), and
does it (`EnsureAsync`). Doing it again must be safe, so installing and repairing are the same.

**Code:** `Src/Modelr.Kit`

| Use | For | Pinned by |
|---|---|---|
| `Uv.Current` | uv, which the next three need. List it first | Version and checksum |
| `PythonTool` | A Python program from PyPI | Version |
| `PythonEnvironment` | A Python with packages, for a script | A lock file with hashes |
| `UvProject` | A Python project's own packages | Its own lock file |
| `GitSource` | Source code | Commit |
| `CMakeBuild` | A program built from a `GitSource` | That commit |
| `AppleCompiler.Instance` | Apple's command line tools. Only checked: they need a password | |
| `HuggingFaceFiles` | An AI model's files | Revision, size and checksum |
| `Homebrew` | A program from Homebrew | Nothing: Homebrew has one version of each |

```csharp
private static readonly PythonTool Mflux = new(Uv.Current, "mflux", "0.24.0", "3.12", "mflux-generate-flux2",
    sizeNote: "", bytes: 2_000_000_000);

private static readonly HuggingFaceFiles Files = new("someone/some-model", "<40 characters of the revision>",
    [new("model.safetensors", 4_500_000_000, "<sha256>")], "Download the model from Hugging Face, about 4.5 GB");

public IReadOnlyList<IRequirement> Requirements { get; } = [Uv.Current, Mflux, Files];
```

`DownloadBytes` is added up before setup starts, and setup refuses if the disk hasn't room.

## A model that needs an account

Pass `needsAccount: true`. The token saved in Settings is used, only to download. Its checksums can be left out: they are read from Hugging Face at
that revision, which shows them only to an account that agreed to the license.

## What the old script installed

The Mac may have tools in `~/ai-studio` from before Modelr. They are looked for there first (`context.EarlierInstall`):

- The pinned version is there: used as it is.
- Another version is: setup offers "Update ... in ...", and does it in place.
- AI model files: used if all are there.

Only the agent setting `earlierInstall` names that folder.

## Where things go

`~/modelr/data/tools/<tool>/<version>`, so two modules can use different versions. A shared one at the same version is one copy. AI models
are in `tools/models`, or in the old script's model folder if it has one.
