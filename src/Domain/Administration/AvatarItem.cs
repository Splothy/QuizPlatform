namespace Domain.Administration;

public sealed class AvatarItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Kind { get; set; }
    public required string Name { get; set; }
    public required string AssetKey { get; set; }
    public bool Enabled { get; set; } = true;
}
