namespace Infrastructure.Administration;

public sealed class EditorActivity(TimeProvider clock)
{
    private long busyUntil;
    public void Touch() => Interlocked.Exchange(ref busyUntil, clock.GetUtcNow().AddSeconds(30).Ticks);
    internal bool Recent => clock.GetUtcNow().Ticks < Interlocked.Read(ref busyUntil);
}
