#!/bin/sh
# Puts a FrameBridge built from the sources into the user's application menu,
# from where its windows get their icon too. Nothing outside the home folder
# changes, no root needed.
#
#   install-desktop.sh <folder with FrameBridge> | --remove
set -eu
HERE=$(cd "$(dirname "$0")" && pwd)
DATA=${XDG_DATA_HOME:-$HOME/.local/share}
ENTRY=$DATA/applications/framebridge.desktop
ICONS=$DATA/icons/hicolor
ICON=$ICONS/256x256/apps/framebridge.png

case "${1:-}" in
    --remove)
        rm -f "$ENTRY" "$ICON"
        ;;
    "" | -*)
        echo "usage: $0 <folder with FrameBridge> | --remove" >&2
        exit 64
        ;;
    *)
        [ -x "$1/FrameBridge" ] || { echo "no FrameBridge in $1" >&2; exit 1; }
        folder=$(cd "$1" && pwd)
        case "$folder" in *[\"\`\$\\%]*) echo "the folder's name has a character that menu entries can't take" >&2; exit 1 ;; esac
        mkdir -p "$(dirname "$ENTRY")" "$(dirname "$ICON")"
        while IFS= read -r line; do
            case "$line" in Exec=*) line="Exec=\"$folder/FrameBridge\"" ;; esac
            printf '%s\n' "$line"
        done < "$HERE/framebridge.desktop" > "$ENTRY"
        install -m 644 "$HERE/../framebridge.png" "$ICON"
        ;;
esac
# A cache that doesn't know the icon would hide it.
if [ -f "$ICONS/icon-theme.cache" ] && command -v gtk-update-icon-cache >/dev/null; then
    gtk-update-icon-cache -q -t "$ICONS"
fi
