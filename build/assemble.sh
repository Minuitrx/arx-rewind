#!/usr/bin/env bash
# Réunit dans artifacts/app exactement ce que reçoit l'utilisateur.
set -euo pipefail
cd "$(dirname "$0")/.."
rm -rf artifacts/app
mkdir -p artifacts/app/licences
cp artifacts/publication/agent/ArxRewind.exe artifacts/publication/mesure/ArxMesure.exe artifacts/app/
for dll in avutil-60 swresample-6 avcodec-62 avformat-62; do
  cp "third_party/ffmpeg-win64/bin/$dll.dll" artifacts/app/
done
cp third_party/ffmpeg-win64/LICENSE.txt artifacts/app/licences/FFmpeg-LGPL.txt
cp docs/LICENCES-TIERCES.md artifacts/app/licences/

# Une bibliothèque native oubliée par la publication empêcherait l'agent de démarrer.
extra="$(find artifacts/publication -name '*.dll' -printf '%f\n' | sort -u)"
if [ -n "$extra" ]; then echo "DLL inattendues dans la publication : $extra"; exit 1; fi
