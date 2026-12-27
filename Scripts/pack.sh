#!/usr/bin/env bash
#
# Builds the app's installer the way release.yml does, without releasing it.
# Usage:  ./Scripts/pack.sh [output folder]     (default: artifacts/app)
#
# Makes <folder>/Releases (Modelr-win-Setup.exe and the update packages) and <folder>/publish (the app, uninstalled).
# Needs:  dotnet tool install -g vpk --version 1.2.161
#
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

out="${1:-artifacts/app}"
version="$(sed -nE 's|.*<VersionPrefix>([^<]+)</VersionPrefix>.*|\1|p' Directory.Build.props)"

rm -rf "$out"
# The command line first, into the same folder: they share .NET, and the app needs more of it.
tfm="$(sed -nE 's|.*<ModelrWindowsTfm>([^<]+)</ModelrWindowsTfm>.*|\1|p' Directory.Build.props)"
dotnet publish Src/Modelr.Cli --framework "$tfm" --configuration Release --runtime win-x64 --self-contained true --output "$out/publish"
dotnet publish Src/Modelr.App --configuration Release --runtime win-x64 --self-contained true --output "$out/publish"
vpk pack --packId Modelr --packVersion "$version" --packDir "$out/publish" --mainExe Modelr.exe --runtime win-x64 \
    --packTitle Modelr --packAuthors "Odd Acre Studios" --icon Src/Modelr.App/Assets/icon.ico --outputDir "$out/Releases"
ls -l "$out/Releases"
