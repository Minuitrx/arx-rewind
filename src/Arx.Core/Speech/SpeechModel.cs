using System.Formats.Tar;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Arx.Core.Util;
using SharpCompress.Compressors;
using SharpCompress.Compressors.BZip2;

namespace Arx.Core.Speech;

/// <summary>Adresse et empreinte exactes du modèle : un fichier différent est refusé.</summary>
public sealed record SpeechModelSource(Uri Address, long Bytes, string Sha256)
{
    /// <summary>NVIDIA Parakeet TDT 0.6B v3, converti par le projet sherpa-onnx. CC BY 4.0. Français, anglais et 23 autres langues.</summary>
    public static readonly SpeechModelSource Parakeet = new(
        new Uri("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2"),
        488_140_948, "45894326b0394a80b928be7f80dad937e94275acd0ebbd8de356c95f4d539f9d");
}

public enum SpeechModelStep { Download, Check, Unpack }

/// <summary>
/// Le modèle de transcription, téléchargé une seule fois et à la demande : il est trop gros pour
/// l'installateur. Un téléchargement coupé reprend où il s'était arrêté.
/// </summary>
public sealed class SpeechModel(string folder, SpeechModelSource source)
{
    public static readonly string[] Files = ["encoder.int8.onnx", "encoder.int8.weights", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"];

    public string Folder { get; } = Path.Combine(folder, "modele");
    public SpeechModelSource Source => source;
    private string Mark => Path.Combine(Folder, "complet.txt");
    private string Partial => Path.Combine(folder, "telechargement.partiel");

    /// <summary>Vrai seulement si tout a été vérifié et rangé.</summary>
    public bool IsReady
    {
        get
        {
            try { return File.Exists(Mark) && File.ReadAllText(Mark) == source.Sha256 && Files.All(f => File.Exists(Path.Combine(Folder, f))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    public async Task InstallAsync(HttpClient client, IProgress<(SpeechModelStep Step, double Done)>? progress = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(folder);
        if (new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace < source.Bytes * 5 / 2) throw new IOException("Pas assez de place sur le disque.");
        await DownloadAsync(client, progress, cancel);
        progress?.Report((SpeechModelStep.Check, 0));
        await using (var file = File.OpenRead(Partial))
            if (!Convert.ToHexString(await SHA256.HashDataAsync(file, cancel)).Equals(source.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                await file.DisposeAsync();
                File.Delete(Partial);
                throw new InvalidDataException("Le fichier reçu n'est pas celui attendu.");
            }
        await Task.Run(() => Unpack(progress, cancel), cancel);
        File.Delete(Partial);
        Log.Info("parole", "Modèle de transcription installé");
    }

    private async Task DownloadAsync(HttpClient client, IProgress<(SpeechModelStep, double)>? progress, CancellationToken cancel)
    {
        long have = File.Exists(Partial) ? new FileInfo(Partial).Length : 0;
        if (have == source.Bytes) return;
        if (have > source.Bytes) have = 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, source.Address);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        bool resumed = response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == have;
        await using var target = new FileStream(Partial, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write);
        await using var body = await response.Content.ReadAsStreamAsync(cancel);
        var buffer = new byte[1 << 17];
        long total = resumed ? have : 0;
        while (true)
        {
            // Une connexion muette ne doit pas laisser la barre figée pour toujours.
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            patience.CancelAfter(TimeSpan.FromSeconds(45));
            int read;
            try { read = await body.ReadAsync(buffer, patience.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new IOException("La connexion ne répond plus."); }
            if (read == 0) break;
            await target.WriteAsync(buffer.AsMemory(0, read), cancel);
            total += read;
            if (total > source.Bytes) break;
            progress?.Report((SpeechModelStep.Download, (double)total / source.Bytes));
        }
        if (total < source.Bytes) throw new IOException("Téléchargement interrompu.");
    }

    private void Unpack(IProgress<(SpeechModelStep, double)>? progress, CancellationToken cancel)
    {
        string fresh = Folder + ".neuf";
        if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
        Directory.CreateDirectory(fresh);
        using (var file = File.OpenRead(Partial))
        using (var plain = new BZip2Stream(file, CompressionMode.Decompress, false))
        using (var archive = new TarReader(plain))
        {
            var buffer = new byte[1 << 18];
            while (archive.GetNextEntry() is { } entry)
            {
                cancel.ThrowIfCancellationRequested();
                // Seuls les noms attendus sont écrits : un chemin piégé dans l'archive reste sans effet.
                string name = Path.GetFileName(entry.Name);
                if (entry.DataStream is not { } data || !Files.Contains(name)) continue;
                using var target = File.Create(Path.Combine(fresh, name));
                int read;
                while ((read = data.Read(buffer)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    target.Write(buffer, 0, read);
                    progress?.Report((SpeechModelStep.Unpack, (double)file.Position / file.Length));
                }
            }
        }
        if (Files.FirstOrDefault(f => !File.Exists(Path.Combine(fresh, f))) is { } missing) throw new InvalidDataException($"Fichier absent de l'archive : {missing}");
        File.WriteAllText(Path.Combine(fresh, Path.GetFileName(Mark)), source.Sha256);
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        Directory.Move(fresh, Folder);
    }

    public void Remove()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }
}
