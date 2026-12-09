using System.Diagnostics;

namespace FreeTape.Capture;

internal sealed class SessionTimer
{
    private readonly object gate = new();
    private readonly Stopwatch watch = new();

    public TimeSpan Elapsed { get { lock (gate) return watch.Elapsed; } }
    public TimeSpan? ActivePosition { get { lock (gate) return watch.IsRunning ? watch.Elapsed : null; } }
    public void Begin() { lock (gate) watch.Start(); }
    public void Freeze() { lock (gate) watch.Stop(); }
}
