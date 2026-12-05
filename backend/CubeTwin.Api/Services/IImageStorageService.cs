namespace CubeTwin.Api.Services;

public interface IImageStorageService
{
    Task<string> SaveImageAsync(Stream content, string originalFileName, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string imageReference, CancellationToken cancellationToken = default);
    bool Exists(string imageReference);
    Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default);
    string GetContentType(string imageReference);
}
