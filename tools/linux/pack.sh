#!/bin/sh
# Builds pc-monitor-linux-x64.tar.gz (program + installer). Works from Git Bash on Windows too. Usage: sh tools/linux/pack.sh <output folder>
set -eu
[ -n "${1:-}" ] || { echo "Usage: sh tools/linux/pack.sh <output folder>" >&2; exit 1; }
src=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
mkdir -p "$1"
out=$(cd "$1" && pwd)
rm -rf "$out/pc-monitor"
dotnet publish "$src/../../src/PcMonitor.Linux" -c Release -r linux-x64 --self-contained -p:DebugType=none -o "$out/pc-monitor/app" -v q
cp "$src/install.sh" "$src/pc-monitor-helper@.service" "$src/pc-monitor.desktop" "$src/pc-monitor.svg" "$out/pc-monitor/"
tar -C "$out" -czf "$out/pc-monitor-linux-x64.tar.gz" pc-monitor
echo "$out/pc-monitor-linux-x64.tar.gz"
