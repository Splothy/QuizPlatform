namespace Application.Common.Interfaces.Services;

// Disposing without Complete restores the previous file state.
public interface IFileStorageChange : IDisposable
{
    void Complete();
}
