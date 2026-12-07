namespace Vilka.Storage;

public interface IFileStorage {
    // Stores the file and returns its public URL
    Task<string> SaveAsync(Stream content, string fileName, CancellationToken cancellationToken = default);
}
