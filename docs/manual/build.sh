#!/usr/bin/env bash
# Builds the user guide: the pictures (from the app, through the tests), then the Word document and its PDF.
#   docs/manual/build.sh            pictures, .docx and .pdf
#   docs/manual/build.sh --no-shots reuse the pictures in images/
# Needs the .NET 10 SDK, Node with docx (npm install here), ImageMagick and LibreOffice.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
images="$here/images"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$repo/AVAERD/AVAERD.csproj")"
out="$here/AVAERD-User-Guide"

if [[ "${1:-}" != "--no-shots" ]]; then
  mkdir -p "$images"
  MANUAL_SHOTS="$images" dotnet test "$repo/tests/AVAERD.Tests" --filter "FullyQualifiedName~RenderTests" -v q
  # Pieces cut from whole-window pictures (1600 x 940: tables panel 260 wide, canvas from x 264 to 1276,
  # details panel from 1280, menu 30 high, status bar 24).
  magick "$images/selected.png" -crop 320x560+1280+30 +repage "$images/details.png"
  magick "$images/filter.png" -crop 264x330+0+30 +repage "$images/tables-filter.png"
  magick "$images/neighbours.png" -crop 264x480+0+30 +repage "$images/tables-hidden.png"
  magick "$images/selected-close.png" -crop 1012x620+264+150 +repage "$images/selected-close-canvas.png"
  magick "$images/implied-close.png" -crop 1012x640+264+120 +repage "$images/implied-close-canvas.png"
  magick "$images/implied-on.png" -crop 320x260+1280+30 +repage "$images/implied-details.png"
  magick "$images/filter-arranged.png" -crop 1260x670+0+30 +repage "$images/filter-arranged-crop.png"
  magick "$images/implied-keys-only.png" -crop 1336x700+264+30 +repage "$images/implied-keys-only-crop.png"
  magick "$images/link-tip.png" -crop 700x330+576+390 +repage "$images/link-tip-canvas.png"
  magick "$images/column-tip.png" -crop 600x200+560+390 +repage "$images/column-tip-canvas.png"
  # health.png, review-implied.png, script-keys.png and about.png are the dialogs themselves.
fi

(cd "$here" && node build.js "$version" "$out.docx")
zip -d "$out.docx" '*/' >/dev/null 2>&1 || true
soffice --headless --convert-to pdf --outdir "$here" "$out.docx" >/dev/null
echo "Wrote $out.docx and $out.pdf (version $version)."
