using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Speech;
using SherpaOnnx;

// Transcrit des clips, hors ligne. Un programme à part : le modèle occupe près de 1 Go de RAM, et tout est
// rendu à Windows dès qu'il s'arrête.
//   ArxTexte <dossier du modèle> <dossier de ffmpeg>
// Entrée : un chemin de clip par ligne. Sortie : une réponse JSON par ligne. Fin de l'entrée : fin du programme.
Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
if (args.Length < 2) return 2;
try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; }
catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }

string model = Path.GetFullPath(args[0]), voices = Path.Combine(model, "silero_vad.onnx");
var tool = new FFmpegTool(Path.GetFullPath(args[1]));
if (!File.Exists(voices)) File.Copy(Path.Combine(AppContext.BaseDirectory, "silero_vad.onnx"), voices);
// Le moteur ne reçoit que des noms courts : il lit mal les dossiers accentués de Windows.
Directory.SetCurrentDirectory(model);
using var transcriber = new Transcriber(tool);
while (Console.ReadLine() is { } path)
{
    if (path.Length == 0) continue;
    SpeechAnswer answer;
    try { answer = new SpeechAnswer { Path = path, Words = await transcriber.ReadAsync(path) }; }
    catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or ToolException or JsonException or UnauthorizedAccessException)
    {
        answer = new SpeechAnswer { Path = path, Error = e.Message };
    }
    Console.WriteLine(JsonSerializer.Serialize(answer, SpeechJson.Default.SpeechAnswer));
}
return 0;

internal sealed class Transcriber(FFmpegTool tool) : IDisposable
{
    private const int Rate = 16000, Window = 512;
    private static readonly int Threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
    private OfflineRecognizer? _recognizer;

    private OfflineRecognizer Recognizer
    {
        get
        {
            if (_recognizer is not null) return _recognizer;
            var config = new OfflineRecognizerConfig();
            config.ModelConfig.Transducer.Encoder = "encoder.int8.onnx";
            config.ModelConfig.Transducer.Decoder = "decoder.int8.onnx";
            config.ModelConfig.Transducer.Joiner = "joiner.int8.onnx";
            config.ModelConfig.Tokens = "tokens.txt";
            config.ModelConfig.ModelType = "nemo_transducer";
            config.ModelConfig.NumThreads = Threads;
            return _recognizer = new OfflineRecognizer(config);
        }
    }

    /// <summary>Le micro et Discord séparément, sans le bruit du jeu. Sinon, tout le son du clip.</summary>
    public async Task<SpokenWord[]> ReadAsync(string path)
    {
        var media = await tool.ProbeAsync(path);
        var tracks = media.Audio.Where(a => a.Role is AudioRole.Microphone or AudioRole.Chat).ToList();
        if (tracks.Count == 0) tracks = [.. media.Audio.Take(1)];
        var words = new List<SpokenWord>();
        foreach (var track in tracks)
        {
            float[] sound = await DecodeAsync(path, track.Index);
            foreach (var (start, end) in Speech(sound))
            {
                using var stream = Recognizer.CreateStream();
                stream.AcceptWaveform(Rate, sound[start..end]);
                Recognizer.Decode(stream);
                var result = stream.Result;
                words.AddRange(WordBuilder.FromTokens(result.Tokens ?? [], result.Timestamps ?? [], (double)start / Rate, (double)end / Rate, track.Role));
            }
        }
        return [.. words.OrderBy(w => w.Start)];
    }

    private async Task<float[]> DecodeAsync(string path, int track)
    {
        // Une piste commencée en retard garde son décalage : sans cela, tous les instants seraient faux.
        using var process = Process.Start(tool.Command("ffmpeg", ["-v", "error", "-i", path, "-map", $"0:a:{track}", "-af", "aresample=16000:async=1:first_pts=0,pan=mono|c0=0.5*c0+0.5*c1", "-f", "f32le", "pipe:1"]))
            ?? throw new InvalidOperationException("ffmpeg n'a pas démarré.");
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync();
        using var memory = new MemoryStream();
        await process.StandardOutput.BaseStream.CopyToAsync(memory);
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new ToolException("ffmpeg", process.ExitCode, await errors);
        var sound = new float[memory.Length / 4];
        Buffer.BlockCopy(memory.GetBuffer(), 0, sound, 0, sound.Length * 4);
        return sound;
    }

    /// <summary>Les passages où quelqu'un parle, élargis d'un quart de seconde.</summary>
    private static List<(int Start, int End)> Speech(float[] sound)
    {
        var config = new VadModelConfig { SampleRate = Rate, NumThreads = 1 };
        config.SileroVad.Model = "silero_vad.onnx";
        config.SileroVad.Threshold = 0.35f;
        config.SileroVad.MinSilenceDuration = 0.5f;
        config.SileroVad.MinSpeechDuration = 0.15f;
        config.SileroVad.MaxSpeechDuration = 18;
        config.SileroVad.WindowSize = Window;
        using var detector = new VoiceActivityDetector(config, 60);
        var found = new List<(int Start, int End)>();
        void Collect()
        {
            while (!detector.IsEmpty())
            {
                var segment = detector.Front();
                found.Add((segment.Start, segment.Start + segment.Samples.Length));
                detector.Pop();
            }
        }
        for (int at = 0; at + Window <= sound.Length; at += Window)
        {
            detector.AcceptWaveform(sound[at..(at + Window)]);
            Collect();
        }
        detector.Flush();
        Collect();
        const int margin = Rate / 4;
        for (int i = 0; i < found.Count; i++)
        {
            int before = i == 0 ? 0 : found[i - 1].End, after = i + 1 < found.Count ? (found[i].End + found[i + 1].Start) / 2 : sound.Length;
            found[i] = (Math.Max(before, found[i].Start - margin), Math.Min(Math.Max(after, found[i].End), found[i].End + margin));
        }
        return found;
    }

    public void Dispose() => _recognizer?.Dispose();
}
