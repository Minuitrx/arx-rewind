# Composants tiers

| Composant | Licence | Source |
|---|---|---|
| FFmpeg 8.1 (DLL `avcodec`, `avformat`, `avutil`, `swresample`, `avfilter`, `swscale`, `avdevice`, et les programmes `ffmpeg` et `ffprobe`), build LGPL partagé de BtbN | LGPL 2.1 ou ultérieure, texte complet dans `FFmpeg-LGPL.txt` | https://github.com/BtbN/FFmpeg-Builds et https://github.com/FFmpeg/FFmpeg |
| FFmpeg.AutoGen.Abstractions 8.1.0 | MIT | https://github.com/Ruslan-B/FFmpeg.AutoGen |
| TerraFX.Interop.Windows 10.0.26100.6 | MIT | https://github.com/terrafx/terrafx.interop.windows |
| Avalonia 12.2.2 | MIT | https://github.com/AvaloniaUI/Avalonia |
| SkiaSharp et Skia (`libSkiaSharp.dll`) | MIT et BSD 3 clauses | https://github.com/mono/SkiaSharp |
| HarfBuzz (`libHarfBuzzSharp.dll`) | MIT | https://github.com/harfbuzz/harfbuzz |
| ANGLE (`av_libglesv2.dll`) | BSD 3 clauses | https://github.com/google/angle |
| Police Inter | SIL Open Font License 1.1 | https://github.com/rsms/inter |
| Vosk 0.3.38 (`libvosk.dll`) et Kaldi, dont il est issu | Apache 2.0, texte complet dans `Apache-2.0.txt` | https://github.com/alphacep/vosk-api et https://github.com/kaldi-asr/kaldi |
| OpenFst et OpenBLAS, compris dans `libvosk.dll` | Apache 2.0 et BSD 3 clauses | https://www.openfst.org et https://github.com/OpenMathLib/OpenBLAS |
| Modèles vocaux `vosk-model-small-fr-0.22` et `vosk-model-small-en-us-0.15` | Apache 2.0 | https://alphacephei.com/vosk/models |
| `libstdc++-6.dll`, `libgcc_s_seh-1.dll` (GCC) | GPL 3 avec exception pour les bibliothèques d'exécution, qui permet de les joindre à tout programme | https://gcc.gnu.org/onlinedocs/libstdc++/manual/license.html |
| `libwinpthread-1.dll` (mingw-w64) | MIT et BSD 3 clauses | https://www.mingw-w64.org |
| sherpa-onnx 1.12.40 (`sherpa-onnx-c-api.dll`) | Apache 2.0, texte complet dans `Apache-2.0.txt` | https://github.com/k2-fsa/sherpa-onnx |
| ONNX Runtime (`onnxruntime.dll`) | MIT | https://github.com/microsoft/onnxruntime |
| Silero VAD (`silero_vad.onnx`) | MIT | https://github.com/snakers4/silero-vad |
| SharpCompress 1.0.0 | MIT | https://github.com/adamhathcock/sharpcompress |
| Modèle Parakeet TDT 0.6B v3 de NVIDIA, converti en ONNX 8 bits par le projet sherpa-onnx. Téléchargé à la demande, absent de l'installateur | CC BY 4.0 | https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3 |
| PresentMon 2.3.1 (`PresentMon.exe`, non modifié) | MIT, © 2017-2024 Intel Corporation | https://github.com/GameTechDev/PresentMon |
| Velopack 1.2.161 | MIT | https://github.com/velopack/velopack |
| .NET 10 et projections du SDK Windows (C#/WinRT) | MIT | https://github.com/dotnet/runtime et https://github.com/microsoft/CsWinRT |

Les DLL FFmpeg ne sont pas modifiées. Elles sont chargées dynamiquement et peuvent être remplacées par une version compatible (avcodec 62, avutil 60). Le build exact et son empreinte sont dans `build/ffmpeg.json` du dépôt.
