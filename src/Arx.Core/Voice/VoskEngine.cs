using System.Runtime.InteropServices;
using System.Text.Json;
using Arx.Core.Util;

namespace Arx.Core.Voice;

/// <summary>
/// Reconnaissance vocale Vosk, hors ligne, limitée à une liste de phrases. Un seul fil.
/// Le dossier courant doit contenir les modèles : Vosk ne sait pas lire un chemin Windows accentué.
/// </summary>
public sealed unsafe partial class VoskModel : IDisposable
{
    internal const string Library = "libvosk";
    private nint _model;

    /// <param name="relativePath">Dossier du modèle, relatif au dossier courant et sans accent.</param>
    public VoskModel(string relativePath)
    {
        vosk_set_log_level(-1);
        LoadOnOneThread();
        if (!Directory.Exists(relativePath)) throw new DirectoryNotFoundException($"Modèle vocal absent : {relativePath}");
        _model = vosk_model_new(relativePath);
        if (_model == 0) throw new InvalidDataException($"Modèle vocal illisible : {relativePath}");
    }

    /// <summary>
    /// Au chargement, le moteur lance 8 fils, et sa bibliothèque de calcul réserve 128 Mo pour chacun de ceux qui
    /// travaillent en même temps. Un seul suffit : 30 ms de plus, et quelques centaines de Mo réservés en moins.
    /// </summary>
    private static void LoadOnOneThread()
    {
        if (NativeLibrary.TryLoad(Library, typeof(VoskModel).Assembly, null, out nint library) && NativeLibrary.TryGetExport(library, "_ZN5kaldi13g_num_threadsE", out nint threads)) *(int*)threads = 1;
        else Log.Warn("voix", "Nombre de fils du moteur non réglable : plus de mémoire sera réservée.");
    }

    internal nint Handle => _model;

    public bool Knows(string word) => vosk_model_find_word(_model, word) >= 0;

    public static string PathFor(bool french) => french ? "voix/fr" : "voix/en";

    public void Dispose()
    {
        if (_model != 0) vosk_model_free(_model);
        _model = 0;
    }

    [LibraryImport(Library)] private static partial void vosk_set_log_level(int level);
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)] private static partial nint vosk_model_new(string path);
    [LibraryImport(Library)] private static partial void vosk_model_free(nint model);
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)] private static partial int vosk_model_find_word(nint model, string word);
}

/// <summary>Écoute un flux mono et rend chaque phrase terminée.</summary>
public sealed unsafe partial class VoskListener : IDisposable
{
    private nint _recognizer;
    private float[] _scaled = [];

    public VoskListener(VoskModel model, int rate, string grammar)
    {
        _recognizer = vosk_recognizer_new_grm(model.Handle, rate, grammar);
        if (_recognizer == 0) throw new InvalidOperationException("La liste de phrases a été refusée par le moteur vocal.");
        vosk_recognizer_set_words(_recognizer, 1);
    }

    /// <summary>Rend les mots de la phrase qui vient de finir, ou nul si elle continue.</summary>
    public IReadOnlyList<HeardWord>? Feed(ReadOnlySpan<float> mono)
    {
        // Vosk attend l'échelle d'un son 16 bits.
        if (_scaled.Length < mono.Length) _scaled = new float[mono.Length];
        for (int i = 0; i < mono.Length; i++) _scaled[i] = Math.Clamp(mono[i], -1f, 1f) * 32767;
        int ended;
        fixed (float* data = _scaled) ended = vosk_recognizer_accept_waveform_f(_recognizer, data, mono.Length);
        if (ended < 0) throw new InvalidOperationException("Le moteur vocal s'est arrêté.");
        return ended == 0 ? null : Parse(vosk_recognizer_result(_recognizer));
    }

    /// <summary>Termine la phrase en cours, sans attendre de silence.</summary>
    public IReadOnlyList<HeardWord> Finish() => Parse(vosk_recognizer_final_result(_recognizer));

    private static List<HeardWord> Parse(byte* text) => Parse(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text));

    public static List<HeardWord> Parse(ReadOnlySpan<byte> json)
    {
        var words = new List<HeardWord>();
        try
        {
            var reader = new Utf8JsonReader(json);
            using var document = JsonDocument.ParseValue(ref reader);
            if (!document.RootElement.TryGetProperty("result", out var result)) return words;
            foreach (var word in result.EnumerateArray())
                words.Add(new HeardWord(word.GetProperty("word").GetString() ?? "", word.GetProperty("start").GetDouble(), word.GetProperty("end").GetDouble()));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Log.Warn("voix", $"Réponse du moteur illisible : {e.Message}");
            words.Clear();
        }
        return words;
    }

    public void Dispose()
    {
        if (_recognizer != 0) vosk_recognizer_free(_recognizer);
        _recognizer = 0;
    }

    [LibraryImport(VoskModel.Library, StringMarshalling = StringMarshalling.Utf8)] private static partial nint vosk_recognizer_new_grm(nint model, float rate, string grammar);
    [LibraryImport(VoskModel.Library)] private static partial void vosk_recognizer_set_words(nint recognizer, int words);
    [LibraryImport(VoskModel.Library)] private static partial int vosk_recognizer_accept_waveform_f(nint recognizer, float* data, int length);
    [LibraryImport(VoskModel.Library)] private static partial byte* vosk_recognizer_result(nint recognizer);
    [LibraryImport(VoskModel.Library)] private static partial byte* vosk_recognizer_final_result(nint recognizer);
    [LibraryImport(VoskModel.Library)] private static partial void vosk_recognizer_free(nint recognizer);
}
