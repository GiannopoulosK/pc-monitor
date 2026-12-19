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

cat > "$unit" <<EOF
[Unit]
Description=PC Monitor fan helper
After=systemd-modules-load.service
StartLimitIntervalSec=0

[Service]
ExecStart=$bin helper --uid $uid
Restart=always
RestartSec=1
RuntimeDirectory=pc-monitor
RuntimeDirectoryPreserve=yes
Environment=DOTNET_EnableDiagnostics=0
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
RestrictAddressFamilies=AF_UNIX

[Install]
WantedBy=multi-user.target
EOF

cat > "$menu" <<EOF
[Desktop Entry]
Type=Application
Name=PC Monitor
Comment=Temperatures and fan control
Exec=$bin
Icon=pc-monitor
Categories=System;Monitor;
StartupWMClass=pc-monitor
EOF

cat > "$icon" <<EOF
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="9" fill="#23282C"/><g fill="#3DDC97">
<ellipse cx="19.2" cy="9.2" rx="3.6" ry="6.6"/><ellipse cx="19.2" cy="9.2" rx="3.6" ry="6.6" transform="rotate(72 16 16)"/>
<ellipse cx="19.2" cy="9.2" rx="3.6" ry="6.6" transform="rotate(144 16 16)"/><ellipse cx="19.2" cy="9.2" rx="3.6" ry="6.6" transform="rotate(216 16 16)"/>
<ellipse cx="19.2" cy="9.2" rx="3.6" ry="6.6" transform="rotate(288 16 16)"/></g><circle cx="16" cy="16" r="3" fill="#23282C"/></svg>
EOF

systemctl daemon-reload
systemctl enable pc-monitor-helper
systemctl restart pc-monitor-helper
echo "Installed. Check the sensors first:  pc-monitor --status"
echo "Then open PC Monitor from the app menu. It starts in dry run: it does not move the fans until you turn that off in Settings."
