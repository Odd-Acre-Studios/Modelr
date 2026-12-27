#!/usr/bin/env bash
#
# Builds the agent for an Apple chip Mac, the way release.yml does, without releasing it.
# Usage:  ./Scripts/publish-agent.sh [output folder] [version]     (default: artifacts/release, the version in
#                                                                   Directory.Build.props)
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

out="${1:-artifacts/release}"
version="${2:-$(sed -nE 's|.*<VersionPrefix>([^<]+)</VersionPrefix>.*|\1|p' Directory.Build.props)}"
package=modelr-agent-osx-arm64.tar.gz

rm -rf "$out"
mkdir -p "$out"
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
# Both into one folder: they share .NET, so the commands add little. The agent last, as it needs more of it.
for project in Modelr.Cli Modelr.Agent; do
    dotnet publish "Src/$project" --framework net10.0 --configuration Release --runtime osx-arm64 --self-contained true \
        -p:VersionPrefix="$version" --output "$stage"
done
find "$stage" -name '*.pdb' -delete
cp Deploy/start.sh Deploy/modelr LICENSE "$stage/"
chmod +x "$stage/modelr-agent" "$stage/modelr-cli" "$stage/start.sh" "$stage/modelr"
# No owner names: the package is public.
tar --owner=0 --group=0 --numeric-owner -czf "$out/$package" -C "$stage" .
(cd "$out" && sha256sum "$package" > "$package.sha256")
cp Deploy/install.sh "$out/"
echo "v$version is in $out"
ls -l "$out"
