#!/usr/bin/env bash
# Builds assets/icons/cdwm.ico from the COSMIC tiling applet symbol.
# The SVG's path data is drawn with ImageMagick's own MVG renderer, so no SVG
# delegate (rsvg/inkscape) is needed and restrictive ImageMagick policies still work.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
svg="$root/assets/icons/com.system76.CosmicAppletTiling-symbolic.svg"
out="$root/assets/icons/cdwm.ico"
sizes=(16 20 24 32 40 48 64 256)
tile="#F3F3F3"
glyph="#232323"

command -v magick >/dev/null || { echo "make-ico: ImageMagick 7 (magick) is required" >&2; exit 1; }
[[ -f "$svg" ]] || { echo "make-ico: missing $svg" >&2; exit 1; }

mapfile -t paths < <(grep -o ' d="[^"]*"' "$svg" | sed -E 's/^ d="(.*)"$/\1/')
(( ${#paths[@]} > 0 )) || { echo "make-ico: no path data in $svg" >&2; exit 1; }

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

pngs=()
for n in "${sizes[@]}"; do
  scale=$(awk -v n="$n" 'BEGIN { printf "%.6f", n * 0.75 / 16 }')
  tx=$(awk -v n="$n" -v s="$scale" 'BEGIN { printf "%.6f", n / 2 - 8 * s }')
  ty=$(awk -v n="$n" -v s="$scale" 'BEGIN { printf "%.6f", n / 2 - 7.5 * s }')
  radius=$(awk -v n="$n" 'BEGIN { printf "%.3f", n * 0.22 }')
  draw="translate $tx,$ty scale $scale,$scale"
  for d in "${paths[@]}"; do draw+=" path '$d'"; done
  png="$work/$n.png"
  magick -size "${n}x${n}" xc:none \
    -fill "$tile" -draw "roundrectangle 0,0 $((n - 1)),$((n - 1)) $radius,$radius" \
    -fill "$glyph" -draw "$draw" \
    -define png:color-type=6 "$png"
  pngs+=("$png")
done

magick "${pngs[@]}" "$out"
echo "make-ico: wrote $out"
