#!/usr/bin/env bash
#
# Builds and runs the agent on this computer with the fake modules, to try it. Ctrl+C stops it.
# Usage:  ./Scripts/run-agent.sh [port]
#
# What it makes is in artifacts/agent, which is never committed. Delete that folder to start again.
#
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

port="${1:-5280}"
fakes=Tests/Modelr.Modules.Fake
dotnet build "$fakes" --configuration Release --verbosity quiet
dotnet build Src/Modelr.Agent --configuration Release --verbosity quiet

# exec, so Ctrl+C goes straight to the agent.
exec dotnet Src/Modelr.Agent/bin/Release/net10.0/modelr-agent.dll \
    --data artifacts/agent --port "$port" --modules "$fakes/bin/Release/net10.0"
