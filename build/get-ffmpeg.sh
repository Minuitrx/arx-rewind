#!/usr/bin/env bash
# Télécharge le build FFmpeg épinglé, vérifie son empreinte et l'extrait dans third_party/ffmpeg-<plateforme>.
set -euo pipefail
cd "$(dirname "$0")/.."

platform="${1:-}"
if [ -z "$platform" ]; then
  case "$(uname -s)" in Linux) platform=linux64 ;; *) platform=win64 ;; esac
fi

read_json() { python3 -c 'import json,sys; d=json.load(open("build/ffmpeg.json", encoding="utf-8")); print(d[sys.argv[1]] if len(sys.argv)==2 else d[sys.argv[1]][sys.argv[2]])' "$@" | tr -d '\r'; }
command -v python3 >/dev/null || python3() { python "$@"; }

tag="$(read_json tag)"; file="$(read_json "$platform" file)"; sha="$(read_json "$platform" sha256)"
target="third_party/ffmpeg-$platform"
if [ -f "$target/.sha256" ] && [ "$(cat "$target/.sha256")" = "$sha" ]; then echo "FFmpeg déjà présent : $target"; exit 0; fi

mkdir -p third_party
archive="third_party/$file"
curl -fL --retry 5 --retry-delay 3 -o "$archive" "https://github.com/BtbN/FFmpeg-Builds/releases/download/$tag/$file"
echo "$sha  $archive" | sha256sum -c -

rm -rf "$target" third_party/extract; mkdir -p third_party/extract
case "$file" in
  *.zip)
    # Le tar de Windows lit les zip, celui de Git Bash non.
    if command -v unzip >/dev/null; then unzip -q "$archive" -d third_party/extract
    else "$(cygpath "$SYSTEMROOT")/System32/tar.exe" -xf "$archive" -C third_party/extract; fi ;;
  *) tar -xf "$archive" -C third_party/extract ;;
esac
mv third_party/extract/*/ "$target"
rm -rf third_party/extract "$archive"
echo "$sha" > "$target/.sha256"
echo "FFmpeg prêt : $target"
