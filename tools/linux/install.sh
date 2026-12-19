#!/bin/sh
# Installs PC Monitor for the user who runs it:   sudo sh install.sh
# Takes it off again (settings are kept):         sudo sh install.sh remove
# Expects the program in a folder named "app" next to this file.
set -eu

here=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
to=/opt/pc-monitor
bin=$to/bin/pc-monitor
unit=/etc/systemd/system/pc-monitor-helper.service
menu=/usr/share/applications/pc-monitor.desktop
icon=/usr/share/icons/hicolor/scalable/apps/pc-monitor.svg
uid=${SUDO_UID:-${PKEXEC_UID:-}}

fail() { echo "$1" >&2; exit 1; }
[ "$(id -u)" = 0 ] || fail "Run it with sudo: sudo sh install.sh"
command -v systemctl >/dev/null || fail "This installer needs a Linux with systemd."

# Ends a running copy first, so the fans go back to automatic. The command works only for the user who runs it.
quit() {
    if [ -x "$bin" ] && [ -n "$uid" ] && [ "$uid" != 0 ]; then
        sudo -H -u "#$uid" "$bin" --exit 2>/dev/null || true
    fi
    systemctl stop pc-monitor-helper 2>/dev/null || true
}

if [ "${1:-}" = remove ]; then
    quit
    systemctl disable pc-monitor-helper 2>/dev/null || true
    rm -f "$unit" "$menu" "$icon" /usr/local/bin/pc-monitor
    rm -rf "$to"
    systemctl daemon-reload
    echo "Removed. Settings are still in ~/.config/PcMonitor. If you turned on \"Start at login\", also delete ~/.config/autostart/pc-monitor.desktop."
    exit 0
fi

[ -f "$here/app/pc-monitor" ] || fail "The program is missing: $here/app/pc-monitor"
[ -n "$uid" ] && [ "$uid" != 0 ] || fail "Run it with sudo from your own account, so it knows whose app may move the fans."

quit
rm -rf "$to"
mkdir -p "$to"
cp -r "$here/app" "$to/bin"
# Only root may change what the root helper runs.
chown -R root:root "$to"
chmod -R u=rwX,go=rX "$to"
chmod 755 "$bin"
if command -v restorecon >/dev/null; then restorecon -R "$to"; fi
mkdir -p /usr/local/bin "$(dirname "$menu")" "$(dirname "$icon")"
ln -sf "$bin" /usr/local/bin/pc-monitor

sed -e "s|/usr/lib/pc-monitor/pc-monitor|$bin|" -e "s|%i|$uid|" "$here/pc-monitor-helper@.service" > "$unit"
sed "s|^Exec=.*|Exec=$bin|" "$here/pc-monitor.desktop" > "$menu"
cp "$here/pc-monitor.svg" "$icon"
chmod 644 "$unit" "$menu" "$icon"

systemctl daemon-reload
systemctl enable pc-monitor-helper
systemctl restart pc-monitor-helper
echo "Installed. Check the sensors first:  pc-monitor --status"
echo "Then open PC Monitor from the app menu. It starts in dry run: it does not move the fans until you turn that off in Settings."
