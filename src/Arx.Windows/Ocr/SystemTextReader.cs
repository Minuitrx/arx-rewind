using System.Runtime.InteropServices.WindowsRuntime;
using Arx.Core.Shield;
using Arx.Core.Util;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Arx.Windows.Ocr;

/// <summary>La reconnaissance de texte intégrée à Windows : hors ligne, rien à installer ni à télécharger.</summary>
public sealed class SystemTextReader : ITextReader
{
    private readonly OcrEngine _engine;

    private SystemTextReader(OcrEngine engine) => _engine = engine;

    /// <summary>Nul si aucune langue de Windows n'a sa reconnaissance de texte.</summary>
    public static SystemTextReader? TryOpen()
    {
        try
        {
            // Toute langue à lettres latines lit les adresses et les pseudos.
            var engine = OcrEngine.TryCreateFromUserProfileLanguages() ??
                         OcrEngine.AvailableRecognizerLanguages.OrderBy(l => l.Script == "Latn" ? 0 : 1).Select(l => OcrEngine.TryCreateFromLanguage(new Language(l.LanguageTag))).FirstOrDefault(e => e is not null);
            if (engine is null) return null;
            Log.Info("bouclier", $"Lecture de texte : {engine.RecognizerLanguage.LanguageTag}");
            return new SystemTextReader(engine);
        }
        catch (Exception e)
        {
            Log.Warn("bouclier", $"Reconnaissance de texte indisponible : {e.Message}");
            return null;
        }
    }

    public async Task<IReadOnlyList<TextLine>> ReadAsync(byte[] bgra, int width, int height)
    {
        using var image = SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(0, width * height * 4), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
        var result = await _engine.RecognizeAsync(image);
        return
        [
            .. result.Lines.Select(line => new TextLine(
            [
                .. line.Words.Select(w => new TextWord(w.Text, new Box(w.BoundingRect.X / width, w.BoundingRect.Y / height, w.BoundingRect.Width / width, w.BoundingRect.Height / height))),
            ])),
        ];
    }

    public void Dispose() { }
}
