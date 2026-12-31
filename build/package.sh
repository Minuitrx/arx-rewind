#!/usr/bin/env bash
# Fabrique l'installateur et le paquet de mise à jour avec Velopack.
set -euo pipefail
cd "$(dirname "$0")/.."
version="$1"
repo="https://github.com/${GITHUB_REPOSITORY:-Minuitrx/arx-rewind}"
out=artifacts/installateur
rm -rf "$out"; mkdir -p "$out"

# La version précédente sert à produire une mise à jour différentielle. Absente au premier jalon.
if [ -z "${SKIP_PREVIOUS:-}" ]; then
  vpk download github --repoUrl "$repo" --outputDir "$out" || echo "Aucune version précédente : paquet complet seulement."
fi

vpk pack --packId ArxRewindApp --packVersion "$version" --packTitle "ARX REWIND" --packAuthors "ARX REWIND" \
  --packDir artifacts/app --mainExe ArxRewind.exe --icon assets/arx-rewind.ico \
  --shortcuts StartMenuRoot --outputDir "$out"

mv "$out/ArxRewindApp-win-Setup.exe" "$out/ARX-REWIND-Installateur.exe"
rm -f "$out"/*-Portable.zip
# Les anciens paquets ont déjà leur propre Release.
find "$out" -name '*.nupkg' ! -name "*-$version-*" -delete
