# Releasing

One version for everything, `VersionPrefix` in `Directory.Build.props`. Pushing a new one to `main` releases it, if the secret scan and the tests pass.

```bash
gh release view v0.19.0             # must say it isn't there: a used version releases nothing
./Scripts/bump-version.sh Minor     # or Patch, the usual, or Major
```

1. Bump, run the checks in [testing.md](testing.md#before-staging), stage.
2. Matt commits: hand over one line, `git -C "<repo>" commit -m "..."`, imperative, with no trailers.
3. Push, and watch: `gh run watch`.
4. Matt updates the app, which offers it, and then the agent, in Settings.

A change that only touches docs or tests needs no new version.

## The workflows

| File | When | Does |
|---|---|---|
| `ci.yml` | Every push to main and pull request, or by hand | Secret scan of the whole history; tests on Windows and Linux. Then, on main, if all passed and the version is new: packs app and agent, starts both the app and `modelr`, publishes |
| `mac.yml` | When something for the Mac changed | Tests on a Mac; a real install, update, going back and uninstall |

The Mac run doesn't hold a release up: GitHub has few Macs and sometimes cancels it. Run it again then.

A test that fails now holds the release up. If it was bad luck, run the failed jobs again: `gh run rerun <id> --failed`. Search
[quirks.md](quirks.md) before calling it that.

## What is released

| File | Made by |
|---|---|
| `Modelr-win-Setup.exe` and update packages | `Scripts/pack.sh`: the app, with `modelr-cli.exe` and `cli/modelr.exe` inside |
| `modelr-agent-osx-arm64.tar.gz` and its checksum | `Scripts/publish-agent.sh`: agent, modules, `modelr-cli`, `start.sh`, `modelr` |
| `install.sh` | `Deploy/install.sh` |

`pack.sh` needs Velopack's `vpk`, the same version as in `Directory.Packages.props`.

## Packages

Every version is in `Directory.Packages.props`. Check nuget.org before adding or changing one. .NET stays on 10, the LTS.
