# MoldKit

The geometry behind the [Molds page](../app/molds.md): a round outline in, printable parts out. No screen and no packages.

| File in `Molds/src/MoldKit` | Holds |
|---|---|
| `Profile.cs` | The outline, and reading it from a model or CSV |
| `MoldBuilder.cs` | The parts, and choosing the core |
| `Mechanism.cs` | Every fixed size: rails, pins, lid, thread, nut, with the reason for each |
| `Release.cs` | Whether each piece gets out through the opening |
| `MoldChecker.cs` | The checks, made on the finished parts |
| `Settings.cs`, `Files.cs`, `Solid.cs` | Gaps, STL and 3MF, and the calls to Manifold |

The sizes are Modelr's own. Only the idea, pieces that slide on a core and lock under a lid, was seen elsewhere.

## Building it

`manifoldc.dll` is compiled from the source in `Molds/native` when MoldKit is first built, in about half a minute, and never committed. It
needs CMake, and Visual Studio with **Desktop development with C++**. So it builds on Windows only, and isn't in `Modelr.Agent.slnx`.
Where the source is from and how to update it: [../../Molds/native/README.md](../../Molds/native/README.md).

If the whole folder was moved or copied, delete `Molds/src/MoldKit/obj` first: CMake remembers where it was and refuses to build elsewhere.

## Changing it

- A small change can trap a piece in the clay or jam the lid. Make the samples and read the checks:

```bash
dotnet run --project Molds/src/MoldKit.Cli -c Release -- --out test1 --sphere 160x120
```

- `Molds/samples` has shapes and the numbers they gave. When a size changes on purpose, put the new `report.json`'s numbers there.
- The lid locks clockwise, the way the nut tightens. The other way, tightening the nut would open it.
- The checks can't tell how a printer does. Print the fit test after changing a gap or a rail.
