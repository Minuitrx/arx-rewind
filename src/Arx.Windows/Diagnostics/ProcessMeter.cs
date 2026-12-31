using System.Runtime.InteropServices;
using Arx.Core.Util;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Diagnostics;

public readonly record struct ProcessSample(double PrivateWorkingSetMb, double WorkingSetMb, double CommittedMb, double PeakWorkingSetMb,
    double CpuPercent, double Gpu3DPercent, double GpuEncodePercent, bool HasGpu);

/// <summary>
/// Mesure un processus avec les compteurs de Windows. « PrivateWorkingSet » est la colonne
/// « Mémoire » du Gestionnaire des tâches.
/// </summary>
public sealed unsafe class ProcessMeter : IDisposable
{
    private const double Megabyte = 1024 * 1024;
    private readonly HANDLE _process;
    private readonly GpuCounters? _gpu;
    private ulong _lastCpu;
    private long _lastTime;

    public ProcessMeter(uint processId, bool withGpu)
    {
        _process = Win32.OpenProcess(PROCESS.PROCESS_QUERY_LIMITED_INFORMATION, BOOL.FALSE, processId);
        if (_process == HANDLE.NULL) throw new InvalidOperationException($"Processus {processId} inaccessible.");
        if (withGpu) _gpu = GpuCounters.TryOpen(processId);
        _lastCpu = CpuTime();
        _lastTime = Clock.Now;
    }

    public bool IsRunning
    {
        get
        {
            uint code;
            return Win32.GetExitCodeProcess(_process, &code) != 0 && code == 259;
        }
    }

    /// <summary>Temps processeur total consommé depuis le lancement.</summary>
    public TimeSpan TotalCpu => TimeSpan.FromTicks((long)CpuTime());

    public ProcessSample Read()
    {
        PROCESS_MEMORY_COUNTERS_EX2 memory = default;
        memory.cb = (uint)sizeof(PROCESS_MEMORY_COUNTERS_EX2);
        double privateSet;
        if (Win32.K32GetProcessMemoryInfo(_process, (PROCESS_MEMORY_COUNTERS*)&memory, memory.cb) != 0)
        {
            privateSet = memory.PrivateWorkingSetSize / Megabyte;
        }
        else
        {
            // Windows antérieur à 22H2 : pas de valeur privée exacte, l'ensemble de travail complet la majore.
            memory = default;
            memory.cb = (uint)sizeof(PROCESS_MEMORY_COUNTERS_EX);
            Win32.K32GetProcessMemoryInfo(_process, (PROCESS_MEMORY_COUNTERS*)&memory, memory.cb);
            privateSet = memory.WorkingSetSize / Megabyte;
        }

        ulong cpu = CpuTime();
        long now = Clock.Now;
        double percent = now > _lastTime ? 100.0 * (cpu - _lastCpu) / (now - _lastTime) / Environment.ProcessorCount : 0;
        _lastCpu = cpu;
        _lastTime = now;
        var (render, encode) = _gpu?.Read() ?? (0, 0);
        return new ProcessSample(privateSet, memory.WorkingSetSize / Megabyte, memory.PrivateUsage / Megabyte,
            memory.PeakWorkingSetSize / Megabyte, percent, render, encode, _gpu is not null);
    }

    private ulong CpuTime()
    {
        FILETIME created, exited, kernel, user;
        if (Win32.GetProcessTimes(_process, &created, &exited, &kernel, &user) == 0) return 0;
        return Value(kernel) + Value(user);
        static ulong Value(FILETIME time) => (ulong)time.dwHighDateTime << 32 | time.dwLowDateTime;
    }

    public void Dispose()
    {
        _gpu?.Dispose();
        Win32.CloseHandle(_process);
    }

    /// <summary>Compteurs « GPU Engine », les mêmes que ceux du Gestionnaire des tâches.</summary>
    private sealed class GpuCounters : IDisposable
    {
        private const uint FormatDouble = 0x200, NoCap = 0x8000;
        private const int MoreData = unchecked((int)0x800007D2);

        [StructLayout(LayoutKind.Sequential)]
        private struct Item
        {
            public char* Name;
            public uint Status;
            public double Value;
        }

        private readonly nint _query;
        private readonly nint _counter;

        private GpuCounters(nint query, nint counter)
        {
            _query = query;
            _counter = counter;
        }

        public static GpuCounters? TryOpen(uint processId)
        {
            if (NativeMethods.PdhOpenQueryW(null, 0, out nint query) != 0) return null;
            string path = $@"\GPU Engine(pid_{processId}_*)\Utilization Percentage";
            if (NativeMethods.PdhAddEnglishCounterW(query, path, 0, out nint counter) != 0 || NativeMethods.PdhCollectQueryData(query) != 0)
            {
                NativeMethods.PdhCloseQuery(query);
                return null;
            }
            return new GpuCounters(query, counter);
        }

        public (double Render, double Encode) Read()
        {
            if (NativeMethods.PdhCollectQueryData(_query) != 0) return default;
            uint size = 0;
            if (NativeMethods.PdhGetFormattedCounterArrayW(_counter, FormatDouble | NoCap, ref size, out _, null) != MoreData) return default;
            byte[] buffer = new byte[size];
            double render = 0, encode = 0;
            fixed (byte* p = buffer)
            {
                if (NativeMethods.PdhGetFormattedCounterArrayW(_counter, FormatDouble | NoCap, ref size, out uint count, p) != 0) return default;
                for (int i = 0; i < count; i++)
                {
                    var item = ((Item*)p)[i];
                    if (item.Status > 1) continue;
                    var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name);
                    // Les cartes AMD récentes nomment leur encodeur « Video Codec ».
                    if (name.Contains("engtype_VideoEncode", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("engtype_Video Codec", StringComparison.OrdinalIgnoreCase)) encode += item.Value;
                    else if (name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)) render += item.Value;
                }
            }
            return (render, encode);
        }

        public void Dispose() => NativeMethods.PdhCloseQuery(_query);
    }
}
