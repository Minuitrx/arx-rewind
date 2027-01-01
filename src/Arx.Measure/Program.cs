using System.Diagnostics;
using System.Globalization;
using System.Text;
using Arx.Core.Util;
using Arx.Windows.Diagnostics;

const double budgetMb = 150;
const string agentName = "ArxRewind";

Console.OutputEncoding = Encoding.UTF8;
int seconds = Number("--secondes") ?? 60;
string? reportPath = Option("--rapport");
bool automatic = args.Contains("--auto");

int code = Measure();
if (!automatic)
{
    Console.WriteLine();
    Console.WriteLine("Appuie sur une touche pour fermer.");
    if (!Console.IsInputRedirected) Console.ReadKey(true);
}
return code;

int Measure()
{
    uint process;
    using (var agent = Process.GetProcessesByName(agentName).OrderBy(p => p.Id).FirstOrDefault())
    {
        if (agent is null)
        {
            Console.WriteLine("ARX REWIND ne tourne pas. Lance-le, puis recommence.");
            return 2;
        }
        process = (uint)agent.Id;
    }

    var report = new StringBuilder();
    Write($"ARX REWIND · mesure de l'agent pendant {seconds} s ({DateTime.Now:yyyy-MM-dd HH:mm})");
    foreach (string line in SystemReport.Lines()) Write("  " + line);
    Write("");
    Console.WriteLine("Garde ton jeu au premier plan pendant la mesure.");
    Write("   temps |  RAM privée |  RAM totale | RAM engagée |    CPU |  GPU 3D | Encodeur");

    using var meter = new ProcessMeter(process, withGpu: true);
    MeasureSummary ram = new(), total = new(), committed = new(), cpu = new(), gpu = new(), encoder = new();
    bool hasGpu = false;
    var clock = Stopwatch.StartNew();
    for (int second = 1; second <= seconds; second++)
    {
        var wait = TimeSpan.FromSeconds(second) - clock.Elapsed;
        if (wait > TimeSpan.Zero) Thread.Sleep(wait);
        if (!meter.IsRunning)
        {
            Write("L'agent s'est arrêté pendant la mesure.");
            return 2;
        }
        var s = meter.Read();
        hasGpu |= s.HasGpu;
        ram.Add(s.PrivateWorkingSetMb);
        total.Add(s.WorkingSetMb);
        committed.Add(s.CommittedMb);
        cpu.Add(s.CpuPercent);
        gpu.Add(s.Gpu3DPercent);
        encoder.Add(s.GpuEncodePercent);
        if (second % 5 == 0 || second == 1)
            Write(string.Create(CultureInfo.InvariantCulture,
                $"{second,6} s | {s.PrivateWorkingSetMb,8:0.0} Mo | {s.WorkingSetMb,8:0.0} Mo | {s.CommittedMb,8:0.0} Mo | {s.CpuPercent,4:0.00} % | {s.Gpu3DPercent,5:0.0} % | {s.GpuEncodePercent,5:0.0} %"));
    }

    Write("");
    Write($"RAM privée (colonne « Mémoire » du Gestionnaire des tâches) : {ram.Describe("Mo")}");
    Write($"RAM totale, DLL partagées comprises : {total.Describe("Mo")}");
    Write($"Mémoire engagée : {committed.Describe("Mo")}");
    Write($"CPU, tous cœurs confondus : {cpu.Describe("%", "0.00")}");
    Write(hasGpu ? $"GPU 3D : {gpu.Describe("%")}" : "GPU : compteurs Windows indisponibles");
    if (hasGpu) Write($"Encodeur vidéo : {encoder.Describe("%")}");
    Write("");
    bool held = ram.Max < budgetMb;
    Write(held
        ? $"Budget de {budgetMb:0} Mo TENU : maximum mesuré {ram.Max.ToString("0.0", CultureInfo.InvariantCulture)} Mo."
        : $"Budget de {budgetMb:0} Mo DÉPASSÉ : maximum mesuré {ram.Max.ToString("0.0", CultureInfo.InvariantCulture)} Mo.");

    // La commande vocale est un programme à part : elle s'ajoute, mais hors budget de l'agent.
    foreach (var voice in Process.GetProcessesByName("ArxVoix"))
        using (voice)
        using (var voiceMeter = new ProcessMeter((uint)voice.Id, withGpu: false))
        {
            voiceMeter.Read();
            Thread.Sleep(3000);
            var s = voiceMeter.Read();
            Write(string.Create(CultureInfo.InvariantCulture, $"Commande vocale active, en plus : {s.PrivateWorkingSetMb:0.0} Mo de RAM privée, {s.CpuPercent:0.00} % de CPU."));
        }

    Save(report.ToString());
    return held ? 0 : 1;

    void Write(string line)
    {
        Console.WriteLine(line);
        report.AppendLine(line);
    }
}

void Save(string text)
{
    string path = reportPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ArxRewind", "journaux", $"mesure-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, text);
        Console.WriteLine($"Rapport : {path}");
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
        Console.WriteLine($"Rapport non enregistré : {e.Message}");
    }
}

string? Option(string name)
{
    int index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

int? Number(string name) => int.TryParse(Option(name), out int value) && value > 0 ? value : null;
