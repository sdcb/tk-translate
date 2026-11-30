#!/bin/sh
# Removes this TKTranslate install: the launcher entry, the PATH link, and this directory.
# Your settings and history in ~/.local/share/TKTranslate are kept.
set -eu
DIR="$(cd "$(dirname "$0")" && pwd)"
MANIFEST="$DIR/.tktranslate-install"
[ -f "$MANIFEST" ] && [ -x "$DIR/TKTranslate" ] || { echo "$DIR does not look like a TKTranslate install; nothing removed." >&2; exit 1; }

link="$(sed -n 's/^link=//p' "$MANIFEST")"
entry="$(sed -n 's/^entry=//p' "$MANIFEST")"
# Only remove the link if it still points at this install.
if [ -n "$link" ] && [ -L "$link" ] && [ "$(readlink "$link")" = "$DIR/TKTranslate" ]; then rm -f "$link"; fi
[ -z "$entry" ] || rm -f "$entry"
rm -rf "$DIR"
echo "TKTranslate removed from $DIR"
