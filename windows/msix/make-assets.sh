#!/usr/bin/env bash
# Makes the pictures in msix/Assets and store/ from docs/brand/icon_1024.png. Needs ImageMagick. Only when the icon changes.
set -euo pipefail
cd "$(dirname "$0")"
rm -f Assets/*.png; mkdir -p Assets ../store
# The icon without the empty border around it, so it is as big as other apps' icons in the taskbar.
art=$(mktemp --suffix=.png); trap 'rm -f "$art"' EXIT
convert ../../docs/brand/icon_1024.png -trim +repage "$art"
make() { # width height icon-size file
  convert "$art" -filter Lanczos -resize "$3x$3" -background none -gravity center -extent "$1x$2" -strip "PNG32:$4"
}
for s in 100 125 150 200 400; do
  px() { echo $(( ($1 * s + 50) / 100 )); }
  make "$(px 44)" "$(px 44)" "$(px 40)" "Assets/Square44x44Logo.scale-$s.png"
  make "$(px 50)" "$(px 50)" "$(px 46)" "Assets/StoreLogo.scale-$s.png"
  make "$(px 71)" "$(px 71)" "$(px 48)" "Assets/Square71x71Logo.scale-$s.png"
  make "$(px 150)" "$(px 150)" "$(px 84)" "Assets/Square150x150Logo.scale-$s.png"
  make "$(px 310)" "$(px 150)" "$(px 84)" "Assets/Wide310x150Logo.scale-$s.png"
  make "$(px 310)" "$(px 310)" "$(px 160)" "Assets/Square310x310Logo.scale-$s.png"
done
# Taskbar, Start list and Alt+Tab. "unplated" ones are shown without a coloured square behind them.
for t in 16 24 32 48 256; do
  make $t $t $t "Assets/Square44x44Logo.targetsize-$t.png"
  cp "Assets/Square44x44Logo.targetsize-$t.png" "Assets/Square44x44Logo.targetsize-${t}_altform-unplated.png"
  cp "Assets/Square44x44Logo.targetsize-$t.png" "Assets/Square44x44Logo.targetsize-${t}_altform-lightunplated.png"
done
make 300 300 270 ../store/tile-300.png
