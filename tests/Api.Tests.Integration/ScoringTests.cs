using Domain.Quizzes.Editor;
using Xunit;

namespace Api.Tests.Integration;

public sealed class ScoringTests
{
    internal static Prompt[] Sample()
    {
        static Choice Item(string text, bool correct = false, string? right = null)
            => new(Guid.NewGuid(), text, Correct: correct, Match: right);
        return
        [
            new(Guid.NewGuid(), "single", "Single", [Item("A", true), Item("B")]),
            new(Guid.NewGuid(), "multiple", "Multiple", [Item("A", true), Item("B", true), Item("C"), Item("D")]),
            new(Guid.NewGuid(), "boolean", "Boolean", [Item("Правда", true), Item("Неправда")]),
            new(Guid.NewGuid(), "text", "Text", Accepted: ["Café Noir", "Black coffee"]),
            new(Guid.NewGuid(), "order", "Order", [Item("1"), Item("2"), Item("3"), Item("4"), Item("5")]),
            new(Guid.NewGuid(), "matching", "Matching", [Item("A", right: "1"), Item("B", right: "2")]),
            new(Guid.NewGuid(), "poll", "Poll", [Item("Yes"), Item("No")])
        ];
    }

    [Theory]
    [InlineData("none", 500)]
    [InlineData("zero", 0)]
    [InlineData("proportional", 0)]
    [InlineData("custom", 300)]
    public void PartialMultipleChoiceUsesTheConfiguredPenalty(string penalty, int expected)
    {
        var q = Sample()[1];
        var rules = new QuizDefaults(Partial: true, Penalty: penalty, Percent: 20);
        var selected = new ResponseInput([q.Options![0].Id, q.Options[2].Id]);
        Assert.Equal(expected, AnswerScoring.Evaluate(q, rules, selected, 0, false).Points);
        Assert.Equal(0, AnswerScoring.Evaluate(q, rules with { Partial = false }, selected, 0, false).Points);
    }

    [Fact]
    public void PairOrderMatchingNfcAndTimerScoringAreConsistent()
    {
        var questions = Sample();
        var rules = new QuizDefaults(Partial: true, Seconds: 20);
        var order = questions[4].Options!;
        var selected = new[] { 0, 2, 3, 1, 4 }.Select(i => order[i].Id).ToArray();
        Assert.Equal(800, AnswerScoring.Evaluate(questions[4], rules, new(selected), 0, false).Points);
        var pairs = new Dictionary<Guid, string> { [questions[5].Options![0].Id] = "1" };
        Assert.Equal(500, AnswerScoring.Evaluate(questions[5], rules, new(Matches: pairs), 0, false).Points);
        var answer = new ResponseInput(Text: "  CAFE\u0301   NOIR ");
        Assert.Equal(875, AnswerScoring.Evaluate(questions[3], rules, answer, 5000, true).Points);
        Assert.Equal(0, AnswerScoring.Evaluate(questions[3] with { CaseSensitive = true }, rules, answer, 0, false).Points);
        Assert.Equal(0, AnswerScoring.Evaluate(questions[3], rules, answer, 20001, false).Points);
        Assert.Equal(1, AnswerScoring.Evaluate(questions[3] with { Points = 1 }, rules, answer, 20000, true).Points);
        Assert.Null(AnswerScoring.Evaluate(questions[6], rules, new(), 0, true).Correct);
        Assert.Throws<ArgumentException>(() => AnswerScoring.Evaluate(questions[4], rules,
            new([selected[0], selected[0]]), 0, false));
    }

    [Fact]
    public void RoundsOnlyAfterPartialCreditPenaltiesAndSpeed()
    {
        var order = Sample()[4];
        var options = order.Options![..4];
        var rules = new QuizDefaults(Points: 3, Partial: true, Seconds: 20);
        var answer = new ResponseInput([options[0].Id, options[1].Id, options[3].Id, options[2].Id]);
        Assert.Equal(3, AnswerScoring.Evaluate(order with { Options = options }, rules, answer, 0, false).Points);

        var pairs = Enumerable.Range(1, 6).Select(i => new Choice(Guid.NewGuid(), $"A{i}", Match: $"B{i}")).ToArray();
        var matching = Sample()[5] with { Options = pairs };
        var five = new ResponseInput(Matches: pairs.Take(5).ToDictionary(o => o.Id, o => o.Match!));
        Assert.Equal(3, AnswerScoring.Evaluate(matching, rules, five, 0, false).Points);
        Assert.Equal(1, AnswerScoring.Evaluate(matching, rules, five, 20000, true).Points);

        var multi = Sample()[1];
        var choices = multi.Options!.Append(new Choice(Guid.NewGuid(), "E")).ToArray();
        var selected = new ResponseInput([choices[0].Id, choices[2].Id]);
        // (1/2 - 1/3) × 3 = 0.5
        Assert.Equal(1, AnswerScoring.Evaluate(multi with { Options = choices, Penalty = "proportional" },
            rules, selected, 0, false).Points);
        // (1/2 - 0.25) × 4 × 0.5 = 0.5. Slightly more penalty must still round down.
        var custom = multi with { Points = 4, Penalty = "custom", Percent = 25 };
        Assert.Equal(1, AnswerScoring.Evaluate(custom, rules, selected, 20000, true).Points);
        Assert.Equal(0, AnswerScoring.Evaluate(custom with { Percent = 25.00000000000000000000000001m },
            rules, selected, 20000, true).Points);
    }

    [Fact]
    public void InvalidKeysImagesAndSettingsBlockPublication()
    {
        var q = Sample()[1];
        var options = q.Options!.Select(o => o with { Correct = true }).ToArray();
        Assert.NotEmpty(PublicationRules.Validate(q with { Options = options, Penalty = "proportional" }, new()));
        Assert.NotEmpty(PublicationRules.Validate(q with { Points = 1_000_001 }, new()));
        options[0] = options[0] with { Text = null, Image = new(Guid.NewGuid()) };
        Assert.NotEmpty(PublicationRules.Validate(q with { Options = options }, new()));
        options[0] = options[0] with { Image = new(Guid.NewGuid(), "Picture") };
        Assert.Empty(PublicationRules.Validate(q with { Options = options }, new()));
    }
}
