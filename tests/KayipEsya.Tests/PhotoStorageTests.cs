using KayipEsya.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using SkiaSharp;
using Xunit;

namespace KayipEsya.Tests;

public class PhotoStorageTests
{
    [Fact]
    public async Task AcceptsAndTranscodesValidJpeg()
    {
        var root = Path.Combine(Path.GetTempPath(), "kayipesya-photo-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["PhotoStorage:Root"] = root }).Build();
            var storage = new PhotoStorage(config);
            var reportId = Guid.NewGuid();

            using var bitmap = new SKBitmap(16, 12);
            bitmap.Erase(SKColors.Red);
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
            var bytes = encoded.ToArray();
            using var stream = new MemoryStream(bytes);
            IFormFile upload = new FormFile(stream, 0, bytes.Length, "file", "untrusted-name.jpg");

            var result = await storage.SaveAsync(reportId, upload, CancellationToken.None);
            Assert.Equal(PhotoSaveStatus.Saved, result);
            Assert.True(File.Exists(storage.FullPath(reportId)));
            Assert.True(File.Exists(storage.FullPath(reportId, thumbnail: true)));
            Assert.Equal(PhotoSaveStatus.AlreadyExists,
                await storage.SaveAsync(reportId, upload, CancellationToken.None));
            Assert.True(storage.Delete(reportId));
            Assert.False(storage.Exists(reportId));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RejectsInvalidImage()
    {
        var root = Path.Combine(Path.GetTempPath(), "kayipesya-photo-test-" + Guid.NewGuid().ToString("N"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["PhotoStorage:Root"] = root }).Build();
        var storage = new PhotoStorage(config);
        byte[] bytes = [1, 2, 3, 4, 5];
        using var stream = new MemoryStream(bytes);
        IFormFile upload = new FormFile(stream, 0, bytes.Length, "file", "hacked.jpg");
        Assert.Equal(PhotoSaveStatus.InvalidImage,
            await storage.SaveAsync(Guid.NewGuid(), upload, CancellationToken.None));
        Assert.False(Directory.Exists(root));
    }
}
