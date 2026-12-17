#!/bin/bash
#
# Installs the Modelr agent on this Mac, or repairs it. Run it as yourself, not with sudo:
#
#   bash <(curl -fsSL https://github.com/Odd-Acre-Studios/Modelr/releases/latest/download/install.sh)
#
# It shows what it will do and asks first. After this, "modelr update" does the rest.
#
#   MODELR_HOME    where to put it (default: ~/modelr)
#   MODELR_PORT    the port on 127.0.0.1 (default: 5280)
#
# Add "uninstall" at the end to remove it. Your results, jobs and settings are left where they are.
#
# Written for macOS's own bash, 3.2.
#
set -u
root="${MODELR_HOME:-$HOME/modelr}"
releases="${MODELR_RELEASES:-https://github.com/Odd-Acre-Studios/Modelr/releases}"
package=modelr-agent-osx-arm64.tar.gz
label=com.oddacrestudios.modelr
plist="/Library/LaunchDaemons/$label.plist"

say() { printf '%s\n' "$*"; }
die() { printf 'STOP: %s\n' "$*" >&2; exit 1; }
agree() {
    local answer
    printf 'Type yes to go ahead: '; read -r answer
    [ "$answer" = yes ] || { say "Nothing was changed."; exit 0; }
}
loaded() { sudo launchctl print "system/$label" >/dev/null 2>&1; }
unload() {
    loaded || return 0
    sudo launchctl bootout "system/$label" 2>/dev/null
    local n=0
    while loaded && [ "$n" -lt 60 ]; do sleep 1; n=$((n + 1)); done
    ! loaded || die "the agent that is running now wouldn't stop"
}

[ "$(uname -s)/$(uname -m)" = Darwin/arm64 ] || die "this is for a Mac with an Apple chip"
[ "$(id -u)" -ne 0 ] || die "run this as yourself, not with sudo. It asks for your password when it needs it."
case "$root" in /*) ;; *) die "MODELR_HOME has to be a full path" ;; esac
case "$root" in *[!A-Za-z0-9/._-]*) die "the folder can only have letters, digits, and . _ - in its path: $root" ;; esac

if [ "${1:-}" = uninstall ]; then
    say "== This would"
    say "  Stop the agent, so it no longer starts with the Mac (needs your password)"
    say "  Delete the program in   $root"
    say "  Keep your data in       $root/data"
    agree
    sudo -v || die "this needs your Mac password"
    unload
    sudo rm -f "$plist"
    rm -rf "$root/versions" "$root/start.sh" "$root/modelr" "$root/current" "$root/previous" "$root/trying" "$root/failed" "$root/port"
    say "DONE."
    exit 0
fi

port="${MODELR_PORT:-$(tr -d '[:space:]' 2>/dev/null < "$root/port")}"
port="${port:-5280}"
case "$port" in *[!0-9]*) die "MODELR_PORT has to be a number" ;; esac
if [ -d "$root" ] && [ ! -f "$root/current" ] && [ ! -d "$root/data" ] && [ -n "$(ls -A "$root")" ]; then
    die "$root already has something else in it. Choose another folder with MODELR_HOME."
fi

work="$(mktemp -d)" || die "couldn't make a temporary folder"
trap 'rm -rf "$work"' EXIT
say "Downloading the newest version"
curl -fsSL -o "$work/$package" "$releases/latest/download/$package" || die "couldn't download it"
curl -fsSL -o "$work/$package.sha256" "$releases/latest/download/$package.sha256" || die "couldn't download its checksum"
(cd "$work" && shasum -a 256 -c "$package.sha256" >/dev/null 2>&1) || die "the download was damaged. Run this again."
mkdir "$work/agent" && tar -xzf "$work/$package" -C "$work/agent" || die "couldn't unpack it"
version="$("$work/agent/modelr-agent" version)" || die "it doesn't run on this Mac. Tell Claude what is above this line."
case "$version" in ''|*[!0-9.]*) die "it gave a version that makes no sense: $version" ;; esac

say "== This would"
say "  Install version    $version"
[ -f "$root/current" ] && say "  In place of        $(cat "$root/current")"
say "  In the folder      $root"
say "  Start it at boot   as $(id -un), from $plist (needs your password, this once)"
say "  Listen only on     127.0.0.1:$port, which nothing outside this Mac can reach"
agree
sudo -v || die "this needs your Mac password"

unload
if lsof -nP -iTCP:"$port" -sTCP:LISTEN >/dev/null 2>&1; then
    die "something else is using port $port. Choose another with MODELR_PORT=5281"
fi
mkdir -p "$root/versions" "$root/data/logs" || die "couldn't create $root"
rm -rf "$root/versions/$version"
mv "$work/agent" "$root/versions/$version" || die "couldn't put the program in place"
cp "$root/versions/$version/start.sh" "$root/versions/$version/modelr" "$root/" && chmod +x "$root/start.sh" "$root/modelr" || die "couldn't finish"
printf '%s\n' "$version" > "$root/current"
printf '%s\n' "$port" > "$root/port"
rm -f "$root/trying" "$root/failed" "$root/previous"
touch "$root/data/logs/start.log"

cat > "$work/agent.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>Label</key><string>$label</string>
    <key>UserName</key><string>$(id -un)</string>
    <key>ProgramArguments</key>
    <array><string>/bin/bash</string><string>$root/start.sh</string></array>
    <key>EnvironmentVariables</key>
    <dict>
        <key>HOME</key><string>$HOME</string>
        <key>PATH</key><string>/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin</string>
    </dict>
    <key>WorkingDirectory</key><string>$root</string>
    <key>RunAtLoad</key><true/>
    <key>KeepAlive</key><true/>
    <key>ExitTimeOut</key><integer>45</integer>
    <key>StandardOutPath</key><string>/dev/null</string>
    <key>StandardErrorPath</key><string>$root/data/logs/start.log</string>
</dict>
</plist>
EOF
plutil -lint "$work/agent.plist" >/dev/null || die "the startup file came out wrong"
sudo install -o root -g wheel -m 644 "$work/agent.plist" "$plist" || die "couldn't add the startup file"
sudo launchctl enable "system/$label"
sudo launchctl bootstrap system "$plist" || die "macOS wouldn't start it"

n=0
until curl -fsS -o /dev/null "http://127.0.0.1:$port/update" 2>/dev/null; do
    n=$((n + 1))
    [ "$n" -lt 60 ] || { tail -20 "$root/data/logs/start.log" "$root/data/logs/agent.log" 2>/dev/null; die "it was installed, but isn't answering. Tell Claude what is above this line."; }
    sleep 1
done
say ""
"$root/modelr" status
say ""
say "DONE. From now on:  $root/modelr update"
