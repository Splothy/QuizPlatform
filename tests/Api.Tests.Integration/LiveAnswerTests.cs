using System.Text.Json;
using Application.Quizzes.Editor;
using Application.Quizzes.Live;
using Application.Quizzes.Play;
using Domain.Quizzes.Live;
using Infrastructure.Live;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;

namespace Api.Tests.Integration;

public sealed class LiveAnswerTests(IntegrationTestWebFactory factory) : LiveApiTest(factory)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Queued_answers_respect_other_writers_and_individual_deadlines(bool barrier)
    {
        using var host = await Member();
        var doc = await Document();
        var q = doc.Questions!.Single();
        var room = await Lobby(host, doc, new { game = false });
        using var screen = await Connect(host, room);
        using var first = await Join(room, "First");
        using var second = await Join(room, "Second");
        using var a = await Connect(first, room);
        using var b = await Connect(second, room);
        await Post(host, room.Path + "/start", new { room.Revision });
        var live = await DbContext.LiveRooms.AsNoTracking().SingleAsync(r => r.Id == room.Id);
        var seats = await DbContext.LiveSeats.AsNoTracking().Where(s => s.RunId == room.Id).ToArrayAsync();
        var signal = Factory.Services.GetRequiredService<LiveSignal>();
        async Task<object> Queue(LiveSeat seat, DateTime received)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var game = scope.ServiceProvider.GetRequiredService<LiveGame>();
            var player = new Player(seat.PlayerId, seat.DeviceId, true, seat.Name, seat.Name);
            var command = new LiveCommand(room.Id, player, LiveAction.Answer, new(live.Revision, q.Id),
                new(q.Id, Guid.NewGuid(), 0, new([q.Options![0].Id])));
            return await signal.AnswerAsync(new QueuedAnswer(game, command, received, default));
        }
        var deadline = live.Deadline!.Value;
        Task<object> before, next;
        Task<IDisposable>? writer;
        using (await signal.EnterAsync(room.Id, default))
        {
            before = Queue(seats[0], deadline.AddMilliseconds(-2));
            writer = barrier ? signal.EnterAsync(room.Id, default) : null;
            next = Queue(seats[1], barrier ? deadline.AddMilliseconds(-1) : deadline);
        }
        if (writer != null)
        {
            using (await writer)
            {
                await before;
                Assert.False(next.IsCompleted);
                Assert.Equal(1, await DbContext.LiveSeats.CountAsync(s => s.RunId == room.Id && s.Confirmed));
            }
            await next;
        }
        else
        {
            await before;
            Assert.Equal(409, (await Assert.ThrowsAsync<EditorException>(() => next)).Status);
        }
        Assert.Equal(2, await DbContext.Attempts.CountAsync(x => x.RunId == room.Id));
        Assert.Equal(barrier ? 2 : 1, await DbContext.Attempts.CountAsync(x => x.RunId == room.Id && x.Points == 1000));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Queued_answers_validate_independently_and_close_once(bool poll)
    {
        using var host = await Member();
        var q = poll ? Question("poll") with { Anonymous = true } : Question();
        var room = await Lobby(host, (await Document()) with { Questions = [q] }, new { game = false });
        using var screen = await Connect(host, room);
        using var first = await Join(room, "First");
        using var second = await Join(room, "Second");
        using var a = await Connect(first, room);
        using var b = await Connect(second, room);
        var state = await Post(host, room.Path + "/start", new { room.Revision });
        var revision = state.GetProperty("revision").GetInt64();
        var seats = await DbContext.LiveSeats.AsNoTracking().Where(s => s.RunId == room.Id).ToArrayAsync();
        LiveCommand Command(LiveSeat s) => new(room.Id, new Player(s.PlayerId, s.DeviceId, true, s.Name, s.Name),
            LiveAction.Answer, new(revision, q.Id), new(q.Id, Guid.NewGuid(), 0, new([q.Options![0].Id])));
        async Task<JsonElement> SendAnswer(LiveCommand command, CancellationToken token = default)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var game = scope.ServiceProvider.GetRequiredService<ILiveGame>();
            return JsonSerializer.SerializeToElement(await game.ExecuteAsync(command, token), JsonSerializerOptions.Web);
        }

        var one = Command(seats[0]);
        var two = Command(seats[1]);
        using var cancel = new CancellationTokenSource();
        Task<JsonElement> cancelled, invalid, wrongDevice, accepted, replay, conflict, closing, after;
        var signal = Factory.Services.GetRequiredService<LiveSignal>();
        using (await signal.EnterAsync(room.Id, default))
        {
            // Hold the writer so all requests are guaranteed to be in the same batch.
            cancelled = SendAnswer(two, cancel.Token);
            invalid = SendAnswer(two with { Answer = two.Answer! with { Answer = new([Guid.NewGuid()]) } });
            wrongDevice = SendAnswer(two with { Actor = two.Actor with { Device = Guid.NewGuid() } });
            accepted = SendAnswer(one);
            replay = SendAnswer(one);
            conflict = SendAnswer(Command(seats[0]));
            closing = SendAnswer(two);
            after = SendAnswer(two);
            cancel.Cancel();
            Assert.False(closing.IsCompleted);
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.Equal(400, (await Assert.ThrowsAsync<EditorException>(() => invalid)).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<EditorException>(() => wrongDevice)).Status);
        Assert.Equal("question", (await accepted).GetProperty("phase").GetString());
        Assert.True((await replay).GetProperty("replay").GetBoolean());
        Assert.Equal(409, (await Assert.ThrowsAsync<EditorException>(() => conflict)).Status);
        Assert.Equal("finished", (await closing).GetProperty("phase").GetString());
        Assert.True((await after).GetProperty("replay").GetBoolean());
        Assert.Equal(2, await DbContext.Attempts.CountAsync(x => x.RunId == room.Id && x.Points == (poll ? 0 : 1000)));
        if (poll)
        {
            var ids = (await DbContext.PlayRuns.AsNoTracking().SingleAsync(r => r.Id == room.Id)).Polls;
            var tally = await DbContext.Polls.SingleAsync(p => ids.Contains(p.Id));
            Assert.Equal(2, tally.Counts.Sum());
        }
    }
}
