#!/usr/bin/env bash
# Usage: svg-to-png.sh input.svg [output.png]
set -euo pipefail

if (( $# < 1 || $# > 2 )) || [[ ${1,,} != *.svg || ! -f $1 ]]; then
    echo "Usage: $0 input.svg [output.png]" >&2
    exit 2
fi

src=$(realpath -- "$1")
out=${2-${1%.*}.png}
if [[ ${out,,} != *.png || -d $out || $src -ef $out ]]; then
    echo "Invalid PNG path: $out" >&2
    exit 2
fi

tmp=$(mktemp -d -- "$(dirname -- "$out")/.svg-to-png.XXXXXXXX")
trap "cleanup" EXIT
cleanup() { rm -rf -- "$tmp"; }
render=$(realpath -- "$tmp")/render.png

# Render the whole square page, keeping the designed margins and alpha.
if command -v inkscape >/dev/null; then
    inkscape "$src" --export-area-page --export-width=512 --export-height=512 \
        --export-background-opacity=0 --export-filename="$render"
elif command -v ksvgtopng >/dev/null; then
    QT_QPA_PLATFORM=offscreen ksvgtopng 512 512 "$src" "$render"
else
    echo "Install Inkscape or ksvgtopng to render SVG." >&2
    exit 1
fi

# PNG32 forces RGBA even when the SVG has an opaque background.
magick "$render" -colorspace sRGB -alpha on -filter Lanczos -resize 128x128! \
    -depth 8 -strip "PNG32:$tmp/icon.png"
mv -f -- "$tmp/icon.png" "$out"
echo "$out (128x128, sRGB, RGBA8)"
