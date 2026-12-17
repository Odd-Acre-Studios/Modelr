#!/bin/bash
#
# Installs the agent on this Mac for real and takes it through its life: install, commands, an update, a broken update it
# has to go back from, a damaged download, and uninstall. For GitHub's throwaway Macs. Don't run it on your own: it uses
# the same service name as a real install.
#
# Usage:  Tests/install-test.sh <folder with two releases from Scripts/publish-agent.sh: 0.0.1 and 0.0.2>
#
set -euo pipefail
[ "${CI:-}" = true ] || { echo "This is only for GitHub's Macs."; exit 1; }
releases="$(cd "$1" && pwd)"
package=modelr-agent-osx-arm64.tar.gz
root="$HOME/modelr-test"
site="$(mktemp -d)"
export MODELR_HOME="$root" MODELR_PORT=5290 MODELR_RELEASES=http://127.0.0.1:5291

step() { printf '\n== %s\n' "$*"; }
fail() {
    printf 'FAILED: %s\n' "$*"
    tail -50 "$root"/data/logs/*.log 2>/dev/null || true
    exit 1
}
offer() { mkdir -p "$site/v$1"; cp "$2" "$site/v$1/$package"; (cd "$site/v$1" && shasum -a 256 "$package" > "$package.sha256"); latest "$1"; }
latest() { printf '{"tag_name":"v%s"}' "$1" > "$site/latest.json"; }
up() {  # wait until it answers: macOS can take 10 seconds to start something again
    local n=0
    until curl -fs -o /dev/null "http://127.0.0.1:$MODELR_PORT/update"; do
        n=$((n + 1)); [ "$n" -lt 60 ] || fail "it isn't answering"
        sleep 1
    done
}
expect() {  # expect command text
    local said
    said="$("$root/modelr" "$1")" || fail "modelr $1 didn't work: $said"
    printf '%s\n' "$said"
    case "$said" in *"$2"*) ;; *) fail "modelr $1 should say: $2" ;; esac
}

(cd "$site" && python3 -m http.server 5291 --bind 127.0.0.1 >/dev/null 2>&1) &
trap 'kill %1' EXIT
mkdir -p "$site/latest/download"
cp "$releases/0.0.1/$package" "$releases/0.0.1/$package.sha256" "$site/latest/download/"
until curl -fs -o /dev/null "$MODELR_RELEASES/latest/download/$package.sha256"; do sleep 0.2; done

step "Install 0.0.1"
echo no | bash "$releases/0.0.1/install.sh"
[ ! -e "$root" ] || fail "saying no should change nothing"
echo yes | bash "$releases/0.0.1/install.sh" || fail "it didn't install"
[ "$(ps -axo user=,command= | grep '[m]odelr-agent --data' | awk '{print $1}')" = "$(id -un)" ] || fail "it should run as the user, not root"
lsof -nP -iTCP:5290 -sTCP:LISTEN | tail -n +2 | grep -v '127.0.0.1:5290' && fail "it listens beyond this Mac"

# From here it gets its updates from this script instead of GitHub.
latest 0.0.1
echo "http://127.0.0.1:5291" > "$root/releases"
sudo launchctl kickstart -k system/com.oddacrestudios.modelr
sleep 2
up
"$root/modelr" check
expect status "Version   0.0.1"

step "The gauges"
expect health " GB of "
case "$("$root/modelr" health)" in *"Heat      can't"*) fail "the heat should be readable" ;; esac

step "Update to 0.0.2"
offer 0.0.2 "$releases/0.0.2/$package"
"$root/modelr" check
expect status "0.0.2, ready to install"
"$root/modelr" update || fail "the update should work"
expect status "Version   0.0.2"
[ ! -e "$root/trying" ] || fail "0.0.2 should have proved itself"

step "A version that says its name but can't run"
mkdir "$site/broken"
tar -xzf "$releases/0.0.2/$package" -C "$site/broken"
printf '#!/bin/bash\n[ "$1" = version ] && echo 0.0.3 && exit 0\nexit 1\n' > "$site/broken/modelr-agent"
tar -czf "$site/broken.tar.gz" -C "$site/broken" .
offer 0.0.3 "$site/broken.tar.gz"
"$root/modelr" update && fail "this update should not work"
up
expect status "Version   0.0.2"
expect status "0.0.3 didn't start properly"

step "A damaged download"
offer 0.0.4 "$releases/0.0.2/$package"
echo x >> "$site/v0.0.4/$package"
"$root/modelr" update && fail "this update should not work"
expect status "the download was damaged"

step "Back after a crash, as after a restart of the Mac"
pkill -KILL -f 'modelr-agent --data'
sleep 2
up
expect status "Version   0.0.2"

step "Installing again keeps what is there"
echo keep > "$root/data/output/keep.txt"
echo yes | bash "$releases/0.0.1/install.sh" || fail "it didn't install again"
[ -f "$root/data/output/keep.txt" ] || fail "results should be kept"

step "Uninstall"
echo yes | bash "$releases/0.0.1/install.sh" uninstall
[ ! -e /Library/LaunchDaemons/com.oddacrestudios.modelr.plist ] || fail "the startup file should be gone"
pgrep -f 'modelr-agent --data' && fail "it should have stopped"
[ -f "$root/data/output/keep.txt" ] || fail "results should be kept"
step "All good"
