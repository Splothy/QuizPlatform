namespace Infrastructure.Persistence;

// Part zero retains the original single-batch layout. Text games can use smaller seat groups.
internal sealed class LiveAnswerBatch
{
    public Guid RunId { get; init; }
    public int Part { get; init; }
    public int Position { get; init; }
    public required byte[] Payload { get; init; }
}
