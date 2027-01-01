#!/usr/bin/env bash
# Réunit dans artifacts/app exactement ce que reçoit l'utilisateur.
set -euo pipefail
cd "$(dirname "$0")/.."
rm -rf artifacts/app
mkdir -p artifacts/app/licences
cp artifacts/publication/agent/ArxRewind.exe artifacts/publication/mesure/ArxMesure.exe artifacts/publication/interface/ArxRewind.App.exe artifacts/publication/voix/ArxVoix.exe artifacts/app/
# Les outils ffmpeg et ffprobe servent à l'interface. L'agent ne charge que les quatre premières DLL.
cp third_party/ffmpeg-win64/bin/ffmpeg.exe third_party/ffmpeg-win64/bin/ffprobe.exe artifacts/app/
for dll in avutil-60 swresample-6 avcodec-62 avformat-62 avfilter-11 swscale-9 avdevice-62; do
  cp "third_party/ffmpeg-win64/bin/$dll.dll" artifacts/app/
done
cp third_party/ffmpeg-win64/LICENSE.txt artifacts/app/licences/FFmpeg-LGPL.txt
# Le moteur vocal et ses deux langues. Seul ArxVoix.exe les charge.
cp third_party/voix/win64/*.dll artifacts/app/
mkdir -p artifacts/app/voix
cp -r third_party/voix/fr third_party/voix/en artifacts/app/voix/
# La transcription. Son modèle n'est pas ici : il se télécharge depuis les réglages.
cp artifacts/publication/texte/ArxTexte.exe artifacts/publication/texte/onnxruntime.dll artifacts/publication/texte/sherpa-onnx-c-api.dll artifacts/publication/texte/silero_vad.onnx artifacts/app/
# La mesure des images par seconde. Il ne tourne que si elle est activée, pendant une partie.
bash build/get-presentmon.sh
cp third_party/presentmon/PresentMon.exe artifacts/app/
cp docs/Apache-2.0.txt artifacts/app/licences/
cp docs/LICENCES-TIERCES.md artifacts/app/licences/

# Une bibliothèque native oubliée par la publication empêcherait l'agent de démarrer.
interface="av_libglesv2.dll libHarfBuzzSharp.dll libSkiaSharp.dll"
for dll in $interface; do cp "artifacts/publication/interface/$dll" artifacts/app/; done
known="$interface onnxruntime.dll sherpa-onnx-c-api.dll"
extra="$(find artifacts/publication -name '*.dll' -printf '%f\n' | sort -u | grep -vxF "$(tr ' ' '\n' <<< "$known")" || true)"
if [ -n "$extra" ]; then echo "DLL inattendues dans la publication : $extra"; exit 1; fi
