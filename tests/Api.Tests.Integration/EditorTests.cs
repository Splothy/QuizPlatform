using System.Net.Http.Json;
using System.Text.Json;
using Application.Quizzes.Editor;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class EditorTests(IntegrationTestWebFactory factory) : QuizApiTest(factory)
{
    [Fact]
    public async Task LibraryUsageIncludesTrashAndIsIndependentOfSearch()
    {
        using var owner = await Member();
        var draft = await Create(owner, await Document());
        var second = await Create(owner, await Document());
        Assert.Equal(NoContent, (await owner.DeleteAsync($"{Root}/{second.Id}")).StatusCode);
        var filtered = await Read<JsonElement>(await owner.GetAsync(Root + "/mine?search=" + Guid.NewGuid()));
        Assert.Equal(0, filtered.GetProperty("total").GetInt32());
        var usage = filtered.GetProperty("usage");
        Assert.Equal(1, usage.GetProperty("active").GetInt32());
        Assert.Equal(1, usage.GetProperty("trashed").GetInt32());
        Assert.Equal(5, usage.GetProperty("quizLimit").GetInt32());
        Assert.Equal(50, usage.GetProperty("questionLimit").GetInt32());
        Assert.Equal(10485760L, usage.GetProperty("limitBytes").GetInt64());
        var page = await Read<JsonElement>(await owner.GetAsync(Root + "/mine"));
        Assert.Equal(draft.Id, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task BookmarksArePrivateIdempotentAndFollowPublicationAccess()
    {
        using var owner = await Member();
        using var reader = await Member();
        using var guest = Guest();
        var doc = await Document();
        var draft = await Create(owner, doc);
        var path = $"{Root}/{draft.Id}";
        var mark = path + "/bookmark";
        Assert.Equal(NotFound, (await reader.PutAsync(mark, null)).StatusCode);
        var version = await Publish(owner, draft);
        Assert.Equal(Unauthorized, (await guest.GetAsync(Root + "?saved=true")).StatusCode);
        await RefreshCsrfAsync(guest);
        Assert.Equal(Unauthorized, (await guest.PutAsync(mark, null)).StatusCode);
        foreach (var result in await Task.WhenAll(reader.PutAsync(mark, null), reader.PutAsync(mark, null)))
            Assert.Equal(NoContent, result.StatusCode);
        var list = await Read<JsonElement>(await reader.GetAsync(Root + "?saved=true&search=" + doc.Title));
        Assert.True(Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("bookmarked").GetBoolean());
        Assert.True((await Read<JsonElement>(await reader.GetAsync(path))).GetProperty("bookmarked").GetBoolean());
        Assert.False((await Read<JsonElement>(await owner.GetAsync(path))).GetProperty("bookmarked").GetBoolean());
        Assert.DoesNotContain(draft.Id.ToString(), await owner.GetStringAsync(Root + "?saved=true"));
        Assert.Contains(draft.Id.ToString(), await guest.GetStringAsync(Root + "?quizId=" + draft.Id));
        Assert.DoesNotContain(draft.Id.ToString(), await guest.GetStringAsync(Root + "?quizId=" + Guid.NewGuid()));
        Assert.DoesNotContain(draft.Id.ToString(), await reader.GetStringAsync(Root + "/mine"));
        Assert.Equal(NoContent, (await reader.DeleteAsync(mark)).StatusCode);
        Assert.Equal(NoContent, (await reader.DeleteAsync(mark)).StatusCode);
        Assert.DoesNotContain(draft.Id.ToString(), await reader.GetStringAsync(Root + "?saved=true"));
        Assert.Equal(NoContent, (await reader.PutAsync(mark, null)).StatusCode);
        await Publish(owner, draft with { Revision = version.Revision }, "private");
        Assert.Equal(NotFound, (await reader.PutAsync(mark, null)).StatusCode);
        Assert.DoesNotContain(draft.Id.ToString(), await reader.GetStringAsync(Root + "?saved=true"));
        Assert.DoesNotContain(draft.Id.ToString(), await guest.GetStringAsync(Root + "?quizId=" + draft.Id));
        Assert.Equal(NoContent, (await owner.DeleteAsync(path)).StatusCode);
        Assert.Equal(NoContent, (await owner.DeleteAsync(path + "/permanent")).StatusCode);
        Assert.False(await DbContext.QuizBookmarks.AnyAsync(b => b.QuizId == new QuizId(draft.Id)));
    }

    [Fact]
    public async Task DraftReplaysAreIdempotentAndStaleWritesAreRejected()
    {
        using var owner = await Member();
        using var other = await Member();
        var empty = await Create(owner, new());
        var path = $"{Root}/{empty.Id}";
        Assert.Equal(BadRequest, (await owner.PostAsJsonAsync(path + "/publish", new { empty.Revision })).StatusCode);
        Assert.Equal(NotFound, (await other.GetAsync(path + "/draft")).StatusCode);
        Assert.Equal(NotFound, (await other.GetAsync(path + "/preview")).StatusCode);
        Assert.Equal(NotFound, (await Save(other, empty, await Document())).StatusCode);
        var doc = await Document();
        var saved = await Read<DraftResult>(await Save(owner, empty, doc));
        var replay = await Read<DraftResult>(await Save(owner, empty, doc));
        Assert.Equal(saved.Revision, replay.Revision);
        var changes = await Task.WhenAll(Save(owner, saved, doc with { Title = "First" }),
            Save(owner, saved, doc with { Title = "Second" }));
        Assert.Single(changes, r => r.StatusCode == Conflict);
        var latest = await Read<DraftResult>(Assert.Single(changes, r => r.StatusCode == OK));
        Assert.Equal(Conflict, (await owner.PostAsJsonAsync(path + "/publish", new { saved.Revision })).StatusCode);
        Assert.Equal(BadRequest, (await owner.PostAsJsonAsync(path + "/publish",
            new { latest.Revision, visibility = "public" })).StatusCode);
        await Publish(owner, latest, "private");
        Assert.Equal(NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(OK, (await owner.GetAsync(path)).StatusCode);
        Assert.Contains(empty.Id.ToString(), await owner.GetStringAsync(Root + "/mine"));
    }

    [Fact]
    public async Task PreviewSkipsIncompleteQuestionsWithoutChangingTheDraft()
    {
        using var owner = await Member();
        var doc = await Document(10);
        foreach (var i in new[] { 2, 5, 8 }) doc.Questions![i] = doc.Questions[i] with { Options = [] };
        var d = await Create(owner, doc);
        var path = $"{Root}/{d.Id}";
        var preview = await Read<JsonElement>(await owner.GetAsync(path + "/preview"));
        Assert.Equal(7, preview.GetProperty("ready").GetInt32());
        Assert.Equal(7000, preview.GetProperty("maxPoints").GetInt32());
        Assert.Equal(new[] { 3, 6, 9 }, preview.GetProperty("skipped").Deserialize<int[]>());
        Assert.DoesNotContain("correct", preview.ToString(), StringComparison.OrdinalIgnoreCase);
        var first = doc.Questions![0];
        var score = await Read<AnswerScore>(await owner.PostAsJsonAsync(path + "/preview/answer",
            new { d.Revision, questionId = first.Id, answer = new { selected = new[] { first.Options![0].Id } },
                elapsedMs = 7500, game = true }));
        Assert.Equal(875, score.Points);
        var invalid = await owner.PostAsJsonAsync(path + "/publish", new { d.Revision });
        Assert.Equal(BadRequest, invalid.StatusCode);
        var errors = (await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.Equal(3, errors.EnumerateObject().Count());
        Assert.Empty(await owner.GetFromJsonAsync<object[]>(path + "/versions") ?? throw new InvalidOperationException());
        Assert.Equal(10, (await owner.GetFromJsonAsync<DraftResult>(path + "/draft"))!.Document.Questions!.Length);
        foreach (var i in new[] { 2, 5, 8 }) doc.Questions[i] = Question();
        await Publish(owner, await Read<DraftResult>(await Save(owner, d, doc)));
    }

    [Fact]
    public async Task PublicationIsSeparateAndOnlySubstantiveChangesAdvanceVariant()
    {
        using var owner = await Member();
        using var guest = Guest();
        var doc = await Document(2);
        var draft = await Create(owner, doc);
        var path = $"{Root}/{draft.Id}";
        var first = await Publish(owner, draft);
        var card = await guest.GetStringAsync(path);
        Assert.DoesNotContain("correct", card, StringComparison.OrdinalIgnoreCase);
        var category = doc.CategoryIds!;
        var list = await Read<JsonElement>(await guest.GetAsync(Root + $"?search={doc.Title}&categoryId={category[0]}&categoryId={category[1]}&minMinutes=1&maxMinutes=1"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        draft = await Read<DraftResult>(await Save(owner, draft with { Revision = first.Revision }, doc with { Title = "New title" }));
        Assert.Equal(card, await guest.GetStringAsync(path));
        var second = await Publish(owner, draft);
        Assert.Equal(first.Variant, second.Variant);
        var changed = doc with { Defaults = new(Seconds: 60) };
        draft = await Read<DraftResult>(await Save(owner, draft with { Revision = second.Revision }, changed));
        var third = await Publish(owner, draft, "unlisted");
        Assert.Equal(2, third.Variant);
        Assert.DoesNotContain(draft.Id.ToString(), await guest.GetStringAsync(Root));
        Assert.Equal(OK, (await guest.GetAsync(path)).StatusCode);
        Assert.Equal(1, await DbContext.QuizVersions.CountAsync(v => v.QuizId == new QuizId(draft.Id) && v.Payload != null));
    }

    [Fact]
    public async Task CategoryMergeUpdatesPublishedCardAndInvalidatesStaleDraft()
    {
        using var owner = await Member();
        var old = global::Tests.Data.Categories.CategoriesTestData.Create("Merge source");
        var next = global::Tests.Data.Categories.CategoriesTestData.Create("Merge target");
        DbContext.Categories.AddRange(old, next);
        await DbContext.SaveChangesAsync();
        var doc = (await Document()) with { CategoryIds = [old.Id.Value, next.Id.Value] };
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        (await Client.DeleteAsync($"/categories/{old.Id.Value}?replacementId={next.Id.Value}")).EnsureSuccessStatusCode();
        var saved = await Read<DraftResult>(await owner.GetAsync(path + "/draft"));
        Assert.True(saved.Revision > v.Revision);
        Assert.Equal(next.Id.Value, Assert.Single(saved.Document.CategoryIds!));
        var card = await Read<JsonElement>(await owner.GetAsync(path));
        Assert.Equal(next.Id.Value, Assert.Single(card.GetProperty("categoryIds").EnumerateArray()).GetGuid());
        Assert.Equal(Conflict, (await Save(owner, d with { Revision = v.Revision },
            doc with { Title = "Stale" })).StatusCode);
    }

    [Fact]
    public async Task PublicCoverAndCopyPreviewHaveDifferentPermissions()
    {
        using var owner = await Member();
        using var guest = Guest();
        using var member = await Member();
        var id = await Upload(owner);
        var doc = (await Document()) with { Questions = [Question() with { Image = new(id) }] };
        var d = await Create(owner, doc);
        var path = $"{Root}/{d.Id}/media/{id}";
        var v = await Publish(owner, d);
        Assert.Equal(NotFound, (await guest.GetAsync(path)).StatusCode);
        using var preview = await member.GetAsync(path);
        Assert.Equal(OK, preview.StatusCode);
        var tag = preview.Headers.ETag!.ToString();
        Assert.Equal(NotFound, (await ConditionalGet(guest, path, tag)).StatusCode);
        var next = await Publish(owner, d with { Revision = v.Revision }, allowCopy: false);
        Assert.Equal(NotFound, (await ConditionalGet(member, path, tag)).StatusCode);
        Assert.Equal(NotFound, (await member.GetAsync(path)).StatusCode);
        var changed = await Read<DraftResult>(await Save(owner, d with { Revision = next.Revision },
            doc with { Cover = new(id) }));
        await Publish(owner, changed, allowCopy: false);
        Assert.Equal(OK, (await guest.GetAsync(path)).StatusCode);
        Assert.Equal(NotFound, (await owner.GetAsync($"/quizzes/{d.Id}")).StatusCode);
    }

    [Fact]
    public async Task PendingUploadIsPrivateAndDoesNotBlockAnotherWriter()
    {
        using var owner = await Member();
        using var other = await Member();
        var store = Factory.Services.GetRequiredService<TestMediaStore>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.AfterWrite = () =>
        {
            started.TrySetResult();
            return release.Task;
        };
        var pending = Upload(owner);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            store.AfterWrite = null;
            var id = await DbContext.MediaAssets.Where(a => a.Uploading).Select(a => a.Id).SingleAsync();
            Assert.Equal(NotFound, (await owner.GetAsync("/api/media/" + id)).StatusCode);
            Assert.Equal(Conflict, (await owner.DeleteAsync("/api/media/" + id)).StatusCode);
            Assert.Equal(Conflict, (await SendFile(owner)).StatusCode);
            Assert.NotEqual(id, await Upload(other).WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally
        {
            store.AfterWrite = null;
            release.TrySetResult();
        }
        Assert.Equal(OK, (await owner.GetAsync("/api/media/" + await pending)).StatusCode);
    }

    [Fact]
    public async Task FailedWriteIsHiddenUntilCleanupReleasesReservation()
    {
        using var member = await Member();
        var store = Factory.Services.GetRequiredService<TestMediaStore>();
        store.AfterWrite = () => throw new IOException("Lost storage response");
        try { Assert.Equal(ServiceUnavailable, (await SendFile(member)).StatusCode); }
        finally { store.AfterWrite = null; }
        var list = await Read<JsonElement>(await member.GetAsync("/api/media"));
        Assert.Equal(0, list.GetProperty("total").GetInt32());
        Assert.True(list.GetProperty("usedBytes").GetInt64() > 0);
        var cleanup = await Read<JsonElement>(await member.PostAsync("/api/media/cleanup", null));
        Assert.Equal(1, cleanup.GetProperty("deleted").GetInt32());
        Assert.NotEqual(Guid.Empty, await Upload(member));
    }

    [Fact]
    public async Task LibraryUsesAuthorTitlesForIdenticallyNamedDraftsAndEnforcesQuotaIncludingTrash()
    {
        using var owner = await Member();
        var doc = await Document();
        var first = await Create(owner, doc);
        await Create(owner, doc);
        var page = await Read<JsonElement>(await owner.GetAsync(Root + "/mine"));
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.All(page.GetProperty("items").EnumerateArray(), row =>
            Assert.Equal(doc.Title, row.GetProperty("title").GetString()));
        Assert.Equal(NoContent, (await owner.DeleteAsync($"{Root}/{first.Id}")).StatusCode);
        for (var i = 0; i < 3; i++) await Create(owner, new());
        Assert.Equal(Conflict, (await owner.PostAsJsonAsync(Root, doc)).StatusCode);
        Assert.Equal(NoContent, (await owner.DeleteAsync($"{Root}/{first.Id}/permanent")).StatusCode);
        await Create(owner, doc);
    }

    [Fact]
    public async Task CopiedImagesAndSourceAttributionSurviveDeletion()
    {
        using var owner = await Member();
        using var member = await Member();
        var image = await Upload(owner);
        Assert.Equal(image, await Upload(owner));
        Assert.Equal(NotFound, (await member.GetAsync("/api/media/" + image)).StatusCode);
        var doc = (await Document(3)) with { Cover = new(image) };
        var d = await Create(owner, doc);
        Assert.Equal(Conflict, (await owner.DeleteAsync("/api/media/" + image)).StatusCode);
        var published = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        Assert.DoesNotContain("correct", await member.GetStringAsync(path + "/duplicate-preview"),
            StringComparison.OrdinalIgnoreCase);
        var questions = doc.Questions!;
        var request = new { versionId = published.VersionId, questionIds = new[] { questions[2].Id, questions[0].Id } };
        var copy = await Read<DraftResult>(await member.PostAsJsonAsync(path + "/duplicate", request));
        var copiedImage = copy.Document.Cover!.AssetId;
        Assert.NotEqual(image, copiedImage);
        Assert.Equal(new[] { questions[0].Id, questions[2].Id }, copy.Document.Questions!.Select(q => q.Id));
        Assert.Null(copy.PublishedId);
        await Publish(member, copy);
        Assert.Equal(NoContent, (await owner.DeleteAsync(path)).StatusCode);
        Assert.Equal(NoContent, (await owner.PostAsync(path + "/restore", null)).StatusCode);
        Assert.Equal(NoContent, (await owner.DeleteAsync(path)).StatusCode);
        Assert.Equal(NoContent, (await owner.DeleteAsync(path + "/permanent")).StatusCode);
        var card = await Read<JsonElement>(await member.GetAsync($"{Root}/{copy.Id}"));
        Assert.Equal(doc.Title, card.GetProperty("sourceTitle").GetString());
        Assert.Equal(JsonValueKind.Null, card.GetProperty("sourceId").ValueKind);
        var file = await member.GetAsync("/api/media/" + copiedImage);
        Assert.Equal("image/webp", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Forbidden, (await member.GetAsync("/api/admin/storage")).StatusCode);
    }

    [Fact]
    public async Task DeleteFailureKeepsQuotaAndRetryReleasesIt()
    {
        using var member = await Member();
        var id = await Upload(member);
        var store = Factory.Services.GetRequiredService<TestMediaStore>();
        store.FailDelete = true;
        try
        {
            Assert.Equal(ServiceUnavailable, (await member.DeleteAsync("/api/media/" + id)).StatusCode);
            Assert.True(await DbContext.MediaAssets.AnyAsync(a => a.Id == id && a.Deleting));
        }
        finally { store.FailDelete = false; }
        Assert.Equal(NoContent, (await member.DeleteAsync("/api/media/" + id)).StatusCode);
        Assert.False(await DbContext.MediaAssets.AnyAsync(a => a.Id == id));
        Assert.Equal(OK, (await Client.GetAsync("/api/admin/storage")).StatusCode);
    }

    [Fact]
    public async Task AllSevenTypesPublishAndPreviewWithoutExposingKeys()
    {
        using var owner = await Member();
        var questions = ScoringTests.Sample();
        var doc = (await Document()) with { Questions = questions };
        var d = await Create(owner, doc);
        var path = $"{Root}/{d.Id}";
        var preview = await Read<JsonElement>(await owner.GetAsync(path + "/preview"));
        Assert.Equal(7, preview.GetProperty("ready").GetInt32());
        Assert.Equal(6000, preview.GetProperty("maxPoints").GetInt32());
        Assert.DoesNotContain("accepted", preview.GetRawText());
        Assert.DoesNotContain("correct", preview.GetRawText());
        var single = await Read<JsonElement>(await owner.GetAsync(path + "/preview?questionId=" + questions[6].Id));
        Assert.Equal(1, single.GetProperty("ready").GetInt32());
        Assert.Equal(0, single.GetProperty("maxPoints").GetInt32());
        var v = await Publish(owner, d);
        var changed = await Read<DraftResult>(await Save(owner, d with { Revision = v.Revision },
            doc with { Questions = [questions[6]] }));
        await Publish(owner, changed);
    }

    [Fact]
    public async Task CatalogSearchCombinesFieldsWithoutExposingOtherVisibilityModes()
    {
        using var author = await Member();
        using var other = await Member();
        using var named = await Member();
        using var guest = Guest();
        var word = "Фізика" + Guid.NewGuid().ToString("N")[..6];
        var category = await Read<JsonElement>(await Client.PostAsJsonAsync("/categories", new { name = word }));
        var categoryId = category.GetProperty("id").GetGuid();
        (await named.PutAsJsonAsync("/api/auth/me", new
        {
            firstName = "Test", lastName = "Editor", nickname = word, profileType = "Teacher"
        })).EnsureSuccessStatusCode();

        var doc = await Document();
        var basic = doc with { CategoryIds = doc.CategoryIds!.Where(id => id != categoryId).ToArray() };
        var titled = basic with { Title = word };
        var matches = new List<Guid>();
        async Task Add(HttpClient browser, QuizDocument quiz)
        {
            var item = await Create(browser, quiz);
            await Publish(browser, item);
            matches.Add(item.Id);
        }
        await Add(author, titled);
        await Add(author, basic with { Description = word });
        await Add(author, basic with { CategoryIds = [categoryId] });
        await Add(named, basic);
        await Add(author, titled with
        {
            Title = word + " 2", Description = word, CategoryIds = [categoryId, basic.CategoryIds![0]]
        });
        await Create(other, titled);
        await Publish(other, await Create(other, titled), "private");
        await Publish(other, await Create(other, titled), "unlisted");
        var found = new List<Guid>();
        for (int page = 1; page <= 3; ++page)
        {
            var list = await Read<JsonElement>(await guest.GetAsync(
                $"{Root}?search={Uri.EscapeDataString(word)}&page={page}&pageSize=2"));
            Assert.Equal(5, list.GetProperty("total").GetInt32());
            found.AddRange(list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()));
        }
        Assert.Equal(matches.Order(), found.Order());
    }

    [Fact]
    public async Task DurationFilterUsesGlobalTimerThenRoundedQuestionTimesOrUntimed()
    {
        using var author = await Member();
        using var guest = Guest();
        var quiz = await Document(20);
        var draft = await Create(author, quiz);
        async Task Check(QuizDocument doc, int? minutes)
        {
            draft = await Read<DraftResult>(await Save(author, draft, doc));
            var published = await Publish(author, draft);
            draft = draft with { Revision = published.Revision };
            async Task<int> Matches(string query)
            {
                var list = await Read<JsonElement>(await guest.GetAsync($"{Root}?search={doc.Title}&{query}"));
                return list.GetProperty("total").GetInt32();
            }
            Assert.Equal(minutes == null ? 1 : 0, await Matches("untimed=true"));
            Assert.Equal(minutes == null ? 0 : 1, await Matches("minMinutes=1&maxMinutes=10"));
            if (minutes != null) Assert.Equal(1, await Matches($"minMinutes={minutes}&maxMinutes={minutes}"));
        }
        var timed = quiz.Defaults! with { TotalSeconds = 480 };
        await Check(quiz with { Defaults = timed }, 8);
        await Check(quiz, 10);
        quiz.Questions![0] = quiz.Questions[0] with { Seconds = 0 };
        await Check(quiz, null);
        await Check(quiz with { Defaults = timed }, 8);
        await Check(quiz with { Defaults = timed with { TotalSeconds = 61 } }, 2);
    }

    [Fact]
    public async Task LowerQuestionLimitAllowsOnlyExistingSizeOrFurtherReductions()
    {
        using var author = await Member();
        var id = (await author.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("id").GetGuid();
        var path = $"/api/admin/users/{id}/limits";
        var doc = await Document(101);
        QuizDocument Sized(int count) => doc with { Questions = doc.Questions![..count] };
        var draft = await Create(author, Sized(49));
        async Task Resize(int count)
        {
            draft = await Read<DraftResult>(await Save(author, draft, Sized(count)));
            Assert.Equal(count, draft.Document.Questions!.Length);
        }
        async Task Reject(int count)
        {
            Assert.Equal(Conflict, (await Save(author, draft, Sized(count))).StatusCode);
            var stored = await Read<DraftResult>(await author.GetAsync($"{Root}/{draft.Id}/draft"));
            Assert.Equal(draft.Revision, stored.Revision);
            Assert.Equal(draft.Document.Questions!.Select(q => q.Id), stored.Document.Questions!.Select(q => q.Id));
        }

        await Resize(50);
        await Reject(51);
        (await Client.PutAsJsonAsync(path, new { questionLimit = 100 })).EnsureSuccessStatusCode();
        await Resize(100);
        await Reject(101);
        await Resize(80);
        var published = await Publish(author, draft);
        (await Client.DeleteAsync(path)).EnsureSuccessStatusCode();
        draft = await Read<DraftResult>(await Save(author, draft with { Revision = published.Revision },
            Sized(80) with { Title = "Updated after quota change" }));
        published = await Publish(author, draft);
        draft = draft with { Revision = published.Revision };
        await Reject(81);
        await Resize(70);
        await Reject(71);
        await Resize(49);
        await Resize(50);
    }

    [Fact]
    public async Task CopyChecksCurrentPermissionsRevisionSelectionAndQuota()
    {
        using var owner = await Member();
        using var member = await Member();
        var me = (await owner.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/admin/users/{me}/limits", new { questionLimit = 80 })).EnsureSuccessStatusCode();
        var doc = await Document(80);
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        var all = doc.Questions!.Select(p => p.Id).ToArray();
        Task<HttpResponseMessage> Copy(Guid[] ids) => member.PostAsJsonAsync(path + "/duplicate",
            new { versionId = v.VersionId, questionIds = ids });
        Assert.Equal(BadRequest, (await Copy([])).StatusCode);
        Assert.Equal(BadRequest, (await Copy([all[0], all[0]])).StatusCode);
        Assert.Equal(BadRequest, (await Copy([Guid.NewGuid()])).StatusCode);
        Assert.Equal(Conflict, (await Copy(all[..51])).StatusCode);
        var copy = await Read<DraftResult>(await Copy(all[30..].Reverse().ToArray()));
        Assert.Equal(all[30..], copy.Document.Questions!.Select(p => p.Id));
        (await Client.DeleteAsync($"/api/admin/users/{me}/limits")).EnsureSuccessStatusCode();
        var saved = await Read<DraftResult>(await Save(owner, d with { Revision = v.Revision },
            doc with { Title = "New title" }));
        var next = await Publish(owner, saved);
        Assert.Equal(Conflict, (await Copy([all[0]])).StatusCode);
        await Publish(owner, saved with { Revision = next.Revision }, allowCopy: false);
        Assert.Equal(Forbidden, (await member.GetAsync(path + "/duplicate-preview")).StatusCode);
        Assert.Equal(Forbidden, (await Copy([all[0]])).StatusCode);
        Assert.Equal(1, (await member.GetFromJsonAsync<JsonElement>(Root + "/mine")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ApprovedChangesReplaceBlockedContentAndCopiesAreOnlyQueued()
    {
        using var owner = await Member();
        using var member = await Member();
        var doc = await Document();
        var draft = await Create(owner, doc);
        var version = await Publish(owner, draft);
        var path = $"{Root}/{draft.Id}";
        var copy = await Read<DraftResult>(await member.PostAsJsonAsync(path + "/duplicate",
            new { versionId = version.VersionId, questionIds = new[] { doc.Questions![0].Id } }));
        await Publish(member, copy);
        var endpoint = $"/api/admin/quizzes/{draft.Id}/moderate";
        (await Client.PostAsJsonAsync(endpoint, new { action = "block", reason = "Review" })).EnsureSuccessStatusCode();
        Assert.Equal(NotFound, (await member.GetAsync(path)).StatusCode);
        Assert.Contains(copy.Id.ToString(), await Client.GetStringAsync("/api/admin/quizzes?status=copies"));
        Assert.Equal(OK, (await owner.GetAsync(Root + "/" + copy.Id)).StatusCode);
        var corrected = await Read<DraftResult>(await Save(owner, draft with { Revision = version.Revision },
            doc with { Title = "Corrected" }));
        (await owner.PostAsync(path + "/review", null)).EnsureSuccessStatusCode();
        Assert.Equal(Conflict, (await Save(owner, corrected, doc)).StatusCode);
        (await Client.PostAsJsonAsync(endpoint, new { action = "approve", reason = "Reviewed" })).EnsureSuccessStatusCode();
        Assert.Contains("Corrected", await member.GetStringAsync(path));
    }

    [Fact]
    public async Task MediaAccessValidationAndReuseAreScopedToTheOwner()
    {
        using var owner = await Member();
        using var member = await Member();
        using var fake = new MultipartFormDataContent();
        fake.Add(new ByteArrayContent([0, 1, 2]), "file", "looks-like.png");
        Assert.Equal(BadRequest, (await owner.PostAsync("/api/media", fake)).StatusCode);
        var file = await Upload(owner);
        var doc = (await Document()) with { Cover = new(file) };
        Assert.Equal(NotFound, (await member.PostAsJsonAsync(Root, doc)).StatusCode);
        var draft = await Create(owner, doc);
        var first = await Publish(owner, draft);
        var changed = await Read<DraftResult>(await Save(owner, draft with { Revision = first.Revision },
            doc with { Cover = null }));
        Assert.Equal(Conflict, (await owner.DeleteAsync("/api/media/" + file)).StatusCode);
        var next = await Publish(owner, changed);
        Assert.True(await DbContext.MediaAssets.AnyAsync(a => a.Id == file && a.UnusedSince != null));
        await Read<DraftResult>(await Save(owner, changed with { Revision = next.Revision }, doc));
        (await owner.PostAsync("/api/media/cleanup", null)).EnsureSuccessStatusCode();
        Assert.Equal(OK, (await owner.GetAsync("/api/media/" + file)).StatusCode);
        Assert.Contains(file.ToString(), await owner.GetStringAsync("/api/media"));
    }
}
