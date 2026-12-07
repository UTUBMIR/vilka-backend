namespace Vilka.Storage;

// Saves uploads under wwwroot, which only works for local development:
// container and serverless filesystems are ephemeral. Swap for Blob/S3 later.
public class LocalFileStorage(IWebHostEnvironment environment) : IFileStorage {
    public async Task<string> SaveAsync(Stream content, string fileName, CancellationToken cancellationToken = default) {
        var webRoot = environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        var directory = Path.Combine(webRoot, "images", "products");
        Directory.CreateDirectory(directory);

        // Never reuse the client's file name
        var storedName = $"{Guid.NewGuid():N}{Path.GetExtension(fileName).ToLowerInvariant()}";
        await using var target = File.Create(Path.Combine(directory, storedName));
        await content.CopyToAsync(target, cancellationToken);

        return $"/images/products/{storedName}";
    }
}
