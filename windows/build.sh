#!/bin/bash
# Cross-compile the Windows target from macOS. Needs the .NET 8 SDK; set
# DOTNET to its dotnet binary if it is not on PATH.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
# The SDK lives outside PATH on this machine; fall back to the usual spots.
if [ -z "${DOTNET:-}" ]; then
    for candidate in dotnet /tmp/dotnet/dotnet "$HOME/.dotnet/dotnet" \
                     /usr/local/share/dotnet/dotnet /opt/homebrew/bin/dotnet; do
        if command -v "$candidate" >/dev/null 2>&1 || [ -x "$candidate" ]; then
            DOTNET="$candidate"
            break
        fi
    done
fi
if [ -z "${DOTNET:-}" ]; then
    echo "dotnet not found. Install the .NET 8 SDK or set DOTNET=/path/to/dotnet" >&2
    exit 1
fi

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_ROLL_FORWARD=Major

cd "$ROOT"

echo "==> restore + build (net8.0-windows, cross-compiled from $(uname -s))"
"$DOTNET" build MichaelClip.sln -v q --nologo

APP="$ROOT/MichaelClip/bin/Debug/net8.0-windows"
echo ""
echo "Built: $APP/MichaelClip.dll"
ls -la "$APP"/MichaelClip.dll "$APP"/MichaelClip 2>/dev/null | awk '{print "       ", $5, $9}'

echo ""
echo "==> tests"
for t in ProtocolCompatibility SyncServerTests InteropTests StartupTests KeyboardTests ImageTests DiagnosticsTests FilterTests UpdateTests DiscoveryStateTests; do
    printf "       %-22s " "$t"
    "$DOTNET" run --project "tests/$t.csproj" -v q --nologo 2>&1 | tail -1
done
