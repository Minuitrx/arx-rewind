#!/usr/bin/env bash
# Télécharge le moteur vocal Vosk et ses deux petits modèles, vérifie leurs empreintes, et les range dans third_party/voix.
set -euo pipefail
cd "$(dirname "$0")/.."
command -v python3 >/dev/null || python3() { python "$@"; }
target=third_party/voix
mark="$(sha256sum build/voix.json | cut -d' ' -f1)"
if [ -f "$target/.version" ] && [ "$(cat "$target/.version")" = "$mark" ]; then echo "Voix déjà présente : $target"; exit 0; fi
rm -rf "$target"; mkdir -p "$target/tmp"

extract() {
  if command -v unzip >/dev/null; then unzip -q "$1" -d "$2"; else "$(cygpath "$SYSTEMROOT")/System32/tar.exe" -xf "$1" -C "$2"; fi
}
for part in fr en moteur; do
  read -r url sha < <(python3 -c 'import json,sys; d=json.load(open("build/voix.json", encoding="utf-8"))[sys.argv[1]]; print(d["url"], d["sha256"])' "$part" | tr -d '\r')
  curl -fL --retry 5 --retry-delay 3 -sS -o "$target/tmp/$part.zip" "$url"
  echo "$sha  $target/tmp/$part.zip" | sha256sum -c -
  mkdir -p "$target/tmp/$part"
  extract "$target/tmp/$part.zip" "$target/tmp/$part"
done
mv "$target"/tmp/fr/*/ "$target/fr"
mv "$target"/tmp/en/*/ "$target/en"
mv "$target/tmp/moteur/build/lib/win-x64" "$target/win64"
mv "$target/tmp/moteur/build/lib/linux-x64" "$target/linux64"
rm -rf "$target/tmp"
echo "$mark" > "$target/.version"
echo "Voix prête : $target"
