#!/bin/sh
# Starts the HaveOne demo under Wine. Everything stays in this folder: the Wine prefix
# in wine/, the matches in data/. Remove the folder and nothing is left behind.
set -e

here=$(dirname "$(readlink -f "$0")")

if ! command -v wine >/dev/null 2>&1; then
    echo "Wine fehlt. Bitte installieren, z. B.:  sudo apt install wine"
    echo "Wine is missing. Please install it, e.g.:  sudo apt install wine"
    exit 1
fi

WINEPREFIX="$here/wine"
export WINEPREFIX
export WINEARCH=win64

if [ ! -d "$WINEPREFIX" ]; then
    echo "Wine wird eingerichtet, das dauert einen Moment ..."
    echo "Setting up Wine, this takes a moment ..."
    # no Mono and no Gecko: a self contained .NET application needs neither, and this
    # way Wine does not ask to download them
    WINEDLLOVERRIDES="mscoree,mshtml=d" wineboot -u >/dev/null 2>&1
fi

# the matches and the logs go next to this script, not into the prefix; the app wants a
# Windows path for HAVEONE_DATA
mkdir -p "$here/data"
HAVEONE_DATA=$(winepath -w "$here/data" 2>/dev/null) || HAVEONE_DATA=""
if [ -n "$HAVEONE_DATA" ]; then
    export HAVEONE_DATA
fi

echo "HaveOne startet. Esc beendet, F1 und F2 schalten die Bots ein."
echo "HaveOne is starting. Esc quits, F1 and F2 switch the bots on."

cd "$here/app"
exec wine HaveOne.exe "$@"
