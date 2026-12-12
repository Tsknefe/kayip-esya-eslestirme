using KayipEsya.Api.Services;
using Microsoft.Extensions.Configuration;
using SkiaSharp;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PhotoPublicationArtifactStorageTests
{
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "kayipesya-publication-" + Guid.NewGuid().ToString("N"));

        public PhotoStorage Original { get; }

        public PhotoPublicationArtifactStorage Artifacts { get; }

        public Fixture()
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["PhotoStorage:Root"] = Root
                    })
                .Build();

            Original = new PhotoStorage(configuration);
            Artifacts = new PhotoPublicationArtifactStorage(Original);
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }

    private static byte[] Jpeg(SKColor color)
    {
        using var bitmap = new SKBitmap(32, 24);

        bitmap.Erase(color);

        using var encoded = bitmap.Encode(
            SKEncodedImageFormat.Jpeg, 90);

        return encoded.ToArray();
    }

    [Fact]
    public void PathsAreScopedToReportAndGeneration()
    {
        using var fixture = new Fixture();

        var report = Guid.NewGuid();
        var generation = Guid.NewGuid();

        var path = fixture.Artifacts.FullPath(report, generation);

        Assert.Equal(
            Path.Combine(
                fixture.Root,
                "publications",
                $"{report:N}.{generation:N}.jpg"),
            path);

        Assert.NotEqual(
            path,
            fixture.Artifacts.FullPath(report, Guid.NewGuid()));

        Assert.NotEqual(
            path,
            fixture.Artifacts.FullPath(Guid.NewGuid(), generation));

        Assert.NotEqual(
            path,
            fixture.Original.FullPath(report));

        Assert.Throws<ArgumentException>(() =>
            fixture.Artifacts.FullPath(Guid.Empty, generation));

        Assert.Throws<ArgumentException>(() =>
            fixture.Artifacts.FullPath(report, Guid.Empty));
    }

    [Fact]
    public async Task IndependentGenerationsPreserveExistingFiles()
    {
        using var fixture = new Fixture();

        var ct = TestContext.Current.CancellationToken;
        var report = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var original = Jpeg(SKColors.White);
        var oldArtifact = Jpeg(SKColors.Blue);
        var newArtifact = Jpeg(SKColors.Red);

        Directory.CreateDirectory(fixture.Root);

        await File.WriteAllBytesAsync(
            fixture.Original.FullPath(report), original, ct);

        await fixture.Artifacts.CreateAsync(
            report, first, oldArtifact, ct);

        await fixture.Artifacts.CreateAsync(
            report, second, newArtifact, ct);

        Assert.Equal(original, await File.ReadAllBytesAsync(
            fixture.Original.FullPath(report), ct));

        Assert.Equal(oldArtifact, await File.ReadAllBytesAsync(
            fixture.Artifacts.FullPath(report, first), ct));

        Assert.Equal(newArtifact, await File.ReadAllBytesAsync(
            fixture.Artifacts.FullPath(report, second), ct));
    }

    [Fact]
    public async Task ExistingGenerationCannotBeOverwritten()
    {
        using var fixture = new Fixture();

        var ct = TestContext.Current.CancellationToken;
        var report = Guid.NewGuid();
        var generation = Guid.NewGuid();

        var first = Jpeg(SKColors.Blue);
        var replacement = Jpeg(SKColors.Red);

        await fixture.Artifacts.CreateAsync(
            report, generation, first, ct);

        await Assert.ThrowsAnyAsync<IOException>(() =>
            fixture.Artifacts.CreateAsync(
                report, generation, replacement, ct));

        Assert.Equal(first, await File.ReadAllBytesAsync(
            fixture.Artifacts.FullPath(report, generation), ct));

        Assert.Empty(Directory.GetFiles(
            fixture.Root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task InvalidArtifactCreatesNoFiles()
    {
        using var fixture = new Fixture();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            fixture.Artifacts.CreateAsync(
                Guid.NewGuid(),
                Guid.NewGuid(),
                new byte[] { 1, 2, 3, 4 }, TestContext.Current.CancellationToken));

        Assert.False(Directory.Exists(fixture.Root));
    }

    [Fact]
    public async Task CancelledCreationProducesNoArtifact()
    {
        using var fixture = new Fixture();

        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Artifacts.CreateAsync(
                Guid.NewGuid(),
                Guid.NewGuid(),
                Jpeg(SKColors.Blue),
                cancellation.Token));

        Assert.False(Directory.Exists(fixture.Root));
    }

    [Fact]
    public async Task ConcurrentCreationHasExactlyOneWinner()
    {
        using var fixture = new Fixture();

        var ct = TestContext.Current.CancellationToken;
        var report = Guid.NewGuid();
        var generation = Guid.NewGuid();

        var first = Jpeg(SKColors.Blue);
        var second = Jpeg(SKColors.Red);

        async Task<bool> TryCreate(byte[] bytes)
        {
            try
            {
                await fixture.Artifacts.CreateAsync(
                    report, generation, bytes, ct);

                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(
            TryCreate(first),
            TryCreate(second));

        Assert.Single(results, x => x);

        var actual = await File.ReadAllBytesAsync(
            fixture.Artifacts.FullPath(report, generation), ct);

        Assert.Equal(results[0] ? first : second, actual);

        Assert.Empty(Directory.GetFiles(
            fixture.Root, "*.tmp", SearchOption.AllDirectories));
    }
}