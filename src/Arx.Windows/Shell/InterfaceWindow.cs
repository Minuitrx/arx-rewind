using System.Diagnostics;
using Arx.Core.Util;

namespace Arx.Windows.Shell;

/// <summary>L'interface est un programme à part, lancé à la demande. Un seul exemplaire à la fois.</summary>
public static class InterfaceWindow
{
    public const string FileName = "ArxRewind.App.exe";
    private const string MutexName = @"Local\ArxRewindInterface", ShowName = @"Local\ArxRewindInterfaceShow";

    /// <summary>Vrai tant que l'interface est ouverte : une mise à jour ne doit pas la fermer.</summary>
    public static bool IsOpen
    {
        get
        {
            if (!Mutex.TryOpenExisting(MutexName, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
    }

    public static bool Open()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, FileName)) { UseShellExecute = false });
            return process is not null;
        }
        catch (Exception e)
        {
            Log.Error("interface", "Ouverture impossible", e);
            return false;
        }
    }

    /// <summary>Côté interface : réserve la place, ou réveille celle qui est déjà ouverte.</summary>
    public sealed class Claim : IDisposable
    {
        private readonly Mutex _mutex;
        private readonly EventWaitHandle _show = new(false, EventResetMode.AutoReset, ShowName);
        private readonly RegisteredWaitHandle? _wait;

        public Claim()
        {
            _mutex = new Mutex(true, MutexName, out bool first);
            IsFirst = first;
            if (first) _wait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Shown?.Invoke(), null, Timeout.Infinite, executeOnlyOnce: false);
            else _show.Set();
        }

        public bool IsFirst { get; }
        public event Action? Shown;

        public void Dispose()
        {
            _wait?.Unregister(null);
            _show.Dispose();
            _mutex.Dispose();
        }
    }
}
