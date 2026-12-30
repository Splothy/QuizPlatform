using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Infrastructure.Editor;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class QuizLimitTests(IntegrationTestWebFactory factory) : PlayApiTest(factory)
{
    [Fact]
    public void Automatic_game_name_keeps_the_account_nickname_and_whole_emoji()
    {
        var prefix = new string('x', 28);
        var nickname = prefix + "👩‍🏫abc";
        var player = new Player(Guid.NewGuid(), Guid.NewGuid(), false, nickname, "Original");
        Assert.Equal(prefix + "…", player.DisplayName(null));
        Assert.Equal(prefix + "…", player.DisplayName("Other", catalog: true));
        Assert.Equal("Other", player.DisplayName("Other"));
        Assert.Equal(nickname, player.Name);
        Assert.Throws<EditorException>(() => player.DisplayName(new string('a', 31)));
    }

    [Fact]
    public async Task Draft_limits_report_each_field_without_overwriting_the_last_revision()
    {
        using var owner = await Member();
        var q = new Prompt(Guid.NewGuid(), "text", new string('я', 1000), Accepted: [new string('ю', 512)]);
        var doc = (await Document()) with
        {
            Title = new string('і', 150), Description = new string('д', 500), Questions = [q]
        };
        var draft = await Create(owner, doc);
        var publication = await Publish(owner, draft);
        draft = draft with { Revision = publication.Revision };
        var image = new ImageUse(Guid.NewGuid(), new string('a', 251));
        var bad = doc with
        {
            Title = doc.Title + "!", Description = doc.Description + "!", Cover = image,
            Questions = [q with { Text = q.Text + "!", Accepted = [q.Accepted![0] + "!"], Image = image },
                new Prompt(Guid.NewGuid(), "matching", "Pairs",
                    [new Choice(Guid.NewGuid(), new string('x', 301), image, Match: new string('y', 301))])]
        };
        using var response = await Save(owner, draft, bad);
        Assert.Equal(BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        foreach (var field in new[] { "title", "description", "cover.alt", "questions[0].text", "questions[0].image.alt",
                     "questions[0].accepted[0]", "questions[1].options[0].text", "questions[1].options[0].match",
                     "questions[1].options[0].image.alt" })
            Assert.True(errors.TryGetProperty(field, out _), field);
        var saved = await owner.GetFromJsonAsync<DraftResult>($"{Root}/{draft.Id}/draft");
        Assert.Equal(draft.Revision, saved!.Revision);
        Assert.Equal(q.Text, saved.Document.Questions![0].Text);
    }

    [Fact]
    public async Task Compact_utf8_document_accepts_512_KiB_and_rejects_one_more_byte()
    {
        using var owner = await Member();
        var doc = await Document(50);
        var text = new string('ї', 300);
        var questions = doc.Questions!.Select(q => q with
        {
            Type = "matching", Text = new string('є', 1000),
            Options = Enumerable.Range(0, 6).Select(i => new Choice(Guid.NewGuid(), text,
                Match: text[..299] + i)).ToArray()
        }).ToArray();
        doc = doc with { Questions = questions };
        // Three-byte characters replace two-byte characters without increasing field lengths.
        var remaining = 512 * 1024 - Encoding.UTF8.GetByteCount(DocumentCodec.Encode(doc));
        Assert.InRange(remaining, 1, 49999);
        for (var i = 0; remaining > 0; i++)
        {
            var count = Math.Min(remaining, 1000);
            questions[i] = questions[i] with { Text = new string('日', count) + new string('є', 1000 - count) };
            remaining -= count;
        }
        Assert.Equal(512 * 1024, Encoding.UTF8.GetByteCount(DocumentCodec.Encode(doc)));
        var draft = await Create(owner, doc);
        using var response = await Save(owner, draft, doc with { Title = doc.Title + "!" });
        Assert.Equal(BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors")
            .TryGetProperty("document", out _));
    }

    [Fact]
    public async Task Legacy_drafts_remain_readable_and_must_be_corrected_before_publication()
    {
        using var owner = await Member();
        var draft = await Create(owner, await Document());
        var old = draft.Document with { Title = new string('x', 200) };
        var payload = DocumentCodec.Encode(old);
        await DbContext.QuizWorkspaces.Where(w => w.QuizId == new QuizId(draft.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(w => w.Draft, payload));
        var path = $"{Root}/{draft.Id}";
        Assert.Equal(BadRequest, (await owner.PostAsJsonAsync(path + "/publish", new { draft.Revision })).StatusCode);
        Assert.Equal(old.Title, (await owner.GetFromJsonAsync<DraftResult>(path + "/draft"))!.Document.Title);
        var fixedDraft = await Read<DraftResult>(await Save(owner, draft, draft.Document));
        await Publish(owner, fixedDraft);
    }

    [Fact]
    public async Task Solo_and_preview_accept_exactly_512_and_reject_overlong_answers_and_names()
    {
        using var owner = await Member();
        using var guest = await Visitor();
        var correct = new string('ґ', 512);
        var q = new Prompt(Guid.NewGuid(), "text", "Text", Accepted: [correct]);
        var draft = await Create(owner, (await Document()) with { Questions = [q] });
        var published = await Publish(owner, draft);
        var preview = $"{Root}/{draft.Id}/preview/answer";
        var bad = new ResponseInput(Text: correct + "!");
        Assert.Equal(BadRequest, (await owner.PostAsJsonAsync(preview,
            new { published.Revision, questionId = q.Id, answer = bad })).StatusCode);
        var score = await Read<AnswerScore>(await owner.PostAsJsonAsync(preview,
            new { published.Revision, questionId = q.Id, answer = new { text = correct } }));
        Assert.True(score.Correct);
        var tab = Guid.NewGuid();
        SetTab(guest, tab);
        await Get(guest, $"{Root}/{draft.Id}/rules");
        var input = new StartInput(Guid.NewGuid(), tab, published.VersionId, Name: new string('a', 31));
        var start = $"{Root}/{draft.Id}/attempts";
        Assert.Equal(BadRequest, (await guest.PostAsJsonAsync(start, input)).StatusCode);
        var state = await Post(guest, start, input with { Name = new string('a', 30) });
        var path = AttemptPath(state) + "/answers";
        var answer = new AnswerInput(q.Id, Guid.NewGuid(), 0, bad);
        Assert.Equal(BadRequest, (await guest.PostAsJsonAsync(path, answer)).StatusCode);
        await Post(guest, path, answer with { Answer = new(Text: correct) });
    }

    [Fact]
    public async Task Duplicating_a_legacy_publication_checks_the_selected_questions()
    {
        using var owner = await Member();
        using var other = await Member();
        var doc = await Document(2);
        var draft = await Create(owner, doc);
        var version = await Publish(owner, draft);
        var questions = doc.Questions!;
        questions[0] = questions[0] with { Text = new string('x', 1001) };
        var payload = DocumentCodec.Encode(doc);
        await DbContext.QuizVersions.Where(v => v.Id == version.VersionId)
            .ExecuteUpdateAsync(set => set.SetProperty(v => v.Payload, payload));
        var url = $"{Root}/{draft.Id}/duplicate";
        Assert.Equal(BadRequest, (await other.PostAsJsonAsync(url,
            new { version.VersionId, questionIds = new[] { questions[0].Id } })).StatusCode);
        var copy = await Read<DraftResult>(await other.PostAsJsonAsync(url,
            new { version.VersionId, questionIds = new[] { questions[1].Id } }));
        Assert.Single(copy.Document.Questions!);
    }

    [Fact]
    public async Task Oversized_requests_are_rejected_before_json_binding()
    {
        using var owner = await Member();
        var id = Guid.NewGuid();
        foreach (var (url, size) in new[]
        {
            (Root, 2 * 1024 * 1024), ($"{Root}/{id}/preview/answer", 16 * 1024),
            ($"/api/runs/{id}/answers", 16 * 1024), ($"/api/attempts/{id}/answers", 16 * 1024)
        })
        {
            using var body = new StringContent(new string('x', size + 1), Encoding.UTF8, "application/json");
            Assert.Equal((System.Net.HttpStatusCode)413, (await owner.PostAsync(url, body)).StatusCode);
        }
        using var streamed = JsonContent.Create(new { text = new string('x', 16 * 1024) });
        Assert.Equal((System.Net.HttpStatusCode)413,
            (await owner.PostAsync($"/api/runs/{id}/answers", streamed)).StatusCode);
    }

    [Fact]
    public void Large_detailed_image_is_resized_and_encoded_below_the_storage_limit()
    {
        using var bitmap = new SKBitmap(1600, 1600);
        var pixels = new SKColor[1600 * 1600];
        var random = new Random(97);
        for (var i = 0; i < pixels.Length; i++) pixels[i] = new SKColor((uint)random.Next() | 0xff000000);
        bitmap.Pixels = pixels;
        using var initial = bitmap.Encode(SKEncodedImageFormat.Webp, 80);
        Assert.True(initial.Size > 500 * 1024);
        using var strict = initial.AsStream();
        Assert.Equal(400, Assert.Throws<EditorException>(() => QuizImageEncoder.Encode(strict, lossless: true)).Status);
        using var input = initial.AsStream();
        var bytes = QuizImageEncoder.Encode(input, lossless: false);
        Assert.InRange(bytes.Length, 1, 500 * 1024);
        using var result = SKBitmap.Decode(bytes);
        Assert.InRange(result.Width, 1, 1599);
        Assert.Equal(result.Width, result.Height);
    }
}

public sealed class LiveLimitTests(IntegrationTestWebFactory factory) : LiveApiTest(factory)
{
    [Fact]
    public async Task Oversized_live_input_does_not_consume_the_seat_or_answer()
    {
        using var host = await Member();
        var correct = new string('я', 512);
        var q = new Prompt(Guid.NewGuid(), "text", "Text", Accepted: [correct]);
        var room = await Lobby(host, (await Document()) with { Questions = [q] });
        using var h = await Connect(host, room);
        using var player = Guest();
        await RefreshCsrfAsync(player);
        Assert.Equal(BadRequest, (await player.PostAsJsonAsync("/api/runs/join",
            new { room.Code, name = new string('a', 31) })).StatusCode);
        Assert.False(await DbContext.LiveSeats.AnyAsync(s => s.RunId == room.Id));
        await Post(player, "/api/runs/join", new { room.Code, name = new string('a', 30) });
        using var p = await Connect(player, room);
        var start = await Post(host, room.Path + "/start", new { room.Revision });
        var round = start.GetProperty("revision");
        var input = new AnswerInput(q.Id, Guid.NewGuid(), 0, new(Text: correct + "!"));
        Assert.Equal(BadRequest, (await player.PostAsJsonAsync(room.Path + "/answers", new { round, input })).StatusCode);
        input = input with { Answer = new(Text: correct) };
        var final = await Post(player, room.Path + "/answers", new { round, input });
        Assert.Equal("finished", final.GetProperty("phase").GetString());
        Assert.Equal(1, (await DbContext.Attempts.SingleAsync(a => a.RunId == room.Id)).Correct);
    }
}
