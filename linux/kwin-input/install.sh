#!/bin/sh
set -eu
HERE=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
BUILD=$(mktemp -d)
trap 'rm -rf "$BUILD"' EXIT HUP INT TERM
echo "Building Cat Cursor against this machine's installed KWin development headers."
cmake -S "$HERE" -B "$BUILD" -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_INSTALL_PREFIX=/usr -DKDE_INSTALL_USE_QT_SYS_PATHS=ON
cmake --build "$BUILD" --parallel 2
echo "Installing the version-matched plugin into Qt's KWin plugin directory."
echo "This requires administrator permission only for copying the built plugin."
sudo cmake --install "$BUILD"
echo "Done. Close and reopen Cat Cursor. No KWin restart is needed."
