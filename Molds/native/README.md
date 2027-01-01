# Manifold, from source

MoldKit cuts and joins solids with [Manifold](https://github.com/elalish/manifold), under the Apache License 2.0 (`manifold/LICENSE`).

- `manifold/` is its source, unchanged: `src`, `include`, `bindings/c` and `cmake/version.h.in` from version 4.0.0, commit
  `2800e3b453e4c16b4c28530d8cdaa6451d423369`. Its tests, samples and other languages are left out.
- `CMakeLists.txt` and `manifoldc.def` are ours. They make one `manifoldc.dll` with only the functions MoldKit calls.
- Building MoldKit builds it, into `Molds/src/MoldKit/obj`. It needs CMake and Visual Studio's C++ tools, which GitHub's Windows
  computers have. **No DLL is kept in the repo.**

To update: replace those folders with the new version's, build, and run the tests. The functions' arguments can change between
versions, and `Molds/src/MoldKit/Solid.cs` has to match them.
