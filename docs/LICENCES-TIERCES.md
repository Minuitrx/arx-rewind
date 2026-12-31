# Composants tiers

| Composant | Licence | Source |
|---|---|---|
| FFmpeg 8.1 (DLL `avcodec`, `avformat`, `avutil`, `swresample`), build LGPL partagé de BtbN | LGPL 2.1 ou ultérieure, texte complet dans `FFmpeg-LGPL.txt` | https://github.com/BtbN/FFmpeg-Builds et https://github.com/FFmpeg/FFmpeg |
| FFmpeg.AutoGen.Abstractions 8.1.0 | MIT | https://github.com/Ruslan-B/FFmpeg.AutoGen |
| TerraFX.Interop.Windows 10.0.26100.6 | MIT | https://github.com/terrafx/terrafx.interop.windows |
| Velopack 1.2.161 | MIT | https://github.com/velopack/velopack |
| .NET 10 et projections du SDK Windows (C#/WinRT) | MIT | https://github.com/dotnet/runtime et https://github.com/microsoft/CsWinRT |

Les DLL FFmpeg ne sont pas modifiées. Elles sont chargées dynamiquement et peuvent être remplacées par une version compatible (avcodec 62, avutil 60). Le build exact et son empreinte sont dans `build/ffmpeg.json` du dépôt.
