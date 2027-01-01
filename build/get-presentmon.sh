#!/usr/bin/env bash
# Télécharge PresentMon, l'outil d'Intel qui mesure les images des jeux, et vérifie son empreinte.
set -euo pipefail
cd "$(dirname "$0")/.."
command -v python3 >/dev/null || python3() { python "$@"; }
target=third_party/presentmon/PresentMon.exe
read -r url sha < <(python3 -c 'import json; d=json.load(open("build/presentmon.json", encoding="utf-8")); print(d["url"], d["sha256"])' | tr -d '\r')
if [ -f "$target" ] && echo "$sha  $target" | sha256sum -c --status; then echo "PresentMon déjà présent"; exit 0; fi
mkdir -p "$(dirname "$target")"
curl -fL --retry 5 --retry-delay 3 -sS -o "$target" "$url"
echo "$sha  $target" | sha256sum -c -
