using Infrastructure.Live;
using Xunit;

namespace Api.Tests.Integration;

public sealed class LiveSignalTests
{
    [Fact]
    public async Task Overflow_does_not_split_a_room_when_a_queue_becomes_free()
    {
        var signal = new LiveSignal();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var busy = new Stack<IDisposable>();
        try
        {
            for (var i = 0; i < LiveSignal.MaxQueues; i++)
                busy.Push(await signal.EnterAsync(Guid.NewGuid(), timeout.Token));
            var id = Guid.NewGuid();
            var active = await signal.EnterAsync(id, timeout.Token);
            busy.Pop().Dispose();
            var waiting = signal.EnterAsync(id, timeout.Token);
            Assert.False(waiting.IsCompleted);
            active.Dispose();
            using var resumed = await waiting;
        }
        finally
        {
            while (busy.TryPop(out var lease)) lease.Dispose();
        }
    }

    [Fact]
    public async Task Different_rooms_with_colliding_hashes_progress_independently()
    {
        var signal = new LiveSignal();
        var first = Guid.Parse("00000001-0000-0000-0000-000000000000");
        var second = Guid.Parse("00000101-0000-0000-0000-000000000000");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var a = await signal.EnterAsync(first, timeout.Token);
        using var b = await signal.EnterAsync(second, timeout.Token);
        using var cancel = new CancellationTokenSource();
        var waiting = signal.EnterAsync(first, cancel.Token);
        Assert.False(waiting.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        var next = signal.EnterAsync(first, timeout.Token);
        Assert.False(next.IsCompleted);
        a.Dispose();
        using var resumed = await next;
    }
}
