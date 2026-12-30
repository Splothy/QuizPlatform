namespace Application.Common.Interfaces.Services;

public interface ICurrentAccount
{
    Guid Id { get; }
    bool IsSuperAdmin { get; }
    bool IsAdministrator { get; }
}
