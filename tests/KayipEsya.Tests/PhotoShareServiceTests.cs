using KayipEsya.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using SkiaSharp;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PhotoShareServiceTests
{
    private sealed class Fixture : IAsyncDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(),
            "kayipesya-share-" + Guid.NewGuid().ToString("N"));
        public Guid Id { get; } = Guid.NewGuid();
        public PhotoStorage Storage { get; }
        public PhotoShareService Share { get; }

        public Fixture()
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["PhotoStorage:Root"] = Root }).Build();
            Storage = new PhotoStorage(config);
            Share = new PhotoShareService(Storage);
        }

        public async Task UploadAsync()
        {
            using var bitmap = new SKBitmap(120, 80);
            bitmap.Erase(SKColors.White);
            using var canvas = new SKCanvas(bitmap);
            using var paint = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(new SKRect(25, 10, 65, 40), paint);
            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 95);
            var bytes = encoded.ToArray();
            using var stream = new MemoryStream(bytes);
            var form = new FormFile(stream, 0, bytes.Length, "file", "test.jpg");
            Assert.Equal(PhotoSaveStatus.Saved,
                await Share.SaveOriginalAsync(Id, form, CancellationToken.None));
        }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public void InvalidRedactionCoordinatesAreRejectedBeforeImageProcessing()
    {
        Assert.False(PhotoShareService.ValidRegions(null));
        Assert.False(PhotoShareService.ValidRegions(
            [new PhotoMaskRectangle(double.NaN, 0, .1, .1)]));
        Assert.False(PhotoShareService.ValidRegions(
            [new PhotoMaskRectangle(.9, 0, .2, .1)]));
        Assert.False(PhotoShareService.ValidRegions(
            [new PhotoMaskRectangle(-.1, 0, .2, .1)]));
        Assert.False(PhotoShareService.ValidRegions(
            [new PhotoMaskRectangle(0, 0, 0, .2)]));
        Assert.False(PhotoShareService.ValidRegions(
            Enumerable.Repeat(new PhotoMaskRectangle(0, 0, .1, .1), 25).ToArray()));
        Assert.True(PhotoShareService.ValidRegions([]));
        Assert.True(PhotoShareService.ValidRegions(
            [new PhotoMaskRectangle(.15, .1, .5, .4)]));
    }

    [Fact]
    public async Task MaskedPreviewChangesPixelsAndNeverPublishesAutomatically()
    {
        await using var fixture = new Fixture();
        await fixture.UploadAsync();
        var source = await File.ReadAllBytesAsync(fixture.Storage.FullPath(fixture.Id),
            TestContext.Current.CancellationToken);

        var response = await fixture.Share.PrepareAsync(fixture.Id,
            [new PhotoMaskRectangle(.2, .1, .4, .4)], CancellationToken.None);
        Assert.Equal(1, response.MaskedAreas);

        var preview = await fixture.Share.ReadDraftAsync(fixture.Id, CancellationToken.None);
        Assert.NotNull(preview);
        Assert.NotEqual(source, preview);
        Assert.Null(await fixture.Share.ReadSharedAsync(fixture.Id, CancellationToken.None));

        using var bitmap = SKBitmap.Decode(preview);
        var masked = bitmap.GetPixel(45, 30);
        Assert.True(masked.Red < 30 && masked.Green < 30 && masked.Blue < 30,
            "Redacted pixels must be solid black in the encoded preview.");

        using var rawBitmap = SKBitmap.Decode(source);
        var originalPixel = rawBitmap.GetPixel(45, 30);
        Assert.True(originalPixel.Blue > 120,
            "Original owner-only photo must remain unchanged.");

        var snapshot = await fixture.Share.ReadDraftSnapshotAsync(fixture.Id, CancellationToken.None);
        Assert.NotNull(snapshot);
        Assert.True(await fixture.Share.PublishIfUnchangedAsync(
            fixture.Id, snapshot.Value.Bytes, snapshot.Value.Version, CancellationToken.None));
        Assert.NotNull(await fixture.Share.ReadSharedAsync(fixture.Id, CancellationToken.None));
    }

    [Fact]
    public async Task RevokeDuringScanPreventsLateRepublish()
    {
        await using var fixture = new Fixture();
        await fixture.UploadAsync();
        await fixture.Share.PrepareAsync(fixture.Id, [], CancellationToken.None);
        var old = await fixture.Share.ReadDraftSnapshotAsync(fixture.Id, CancellationToken.None);
        Assert.NotNull(old);
        Assert.False(await fixture.Share.RevokeAsync(fixture.Id, CancellationToken.None));

        Assert.False(await fixture.Share.PublishIfUnchangedAsync(
            fixture.Id, old.Value.Bytes, old.Value.Version, CancellationToken.None));
        Assert.Null(await fixture.Share.ReadSharedAsync(fixture.Id, CancellationToken.None));
    }

    [Fact]
    public async Task RedactionRevokesPreviouslyPublishedPhotoAndRejectsOldSnapshot()
    {
        await using var fixture = new Fixture();
        await fixture.UploadAsync();
        await fixture.Share.PrepareAsync(fixture.Id, [], CancellationToken.None);
        var old = await fixture.Share.ReadDraftSnapshotAsync(fixture.Id, CancellationToken.None);
        Assert.NotNull(old);
        Assert.True(await fixture.Share.PublishIfUnchangedAsync(
            fixture.Id, old.Value.Bytes, old.Value.Version, CancellationToken.None));
        Assert.NotNull(await fixture.Share.ReadSharedAsync(fixture.Id, CancellationToken.None));

        await fixture.Share.PrepareAsync(fixture.Id,
            [new PhotoMaskRectangle(.1, .1, .3, .3)], CancellationToken.None);
        Assert.Null(await fixture.Share.ReadSharedAsync(fixture.Id, CancellationToken.None));
        Assert.False(await fixture.Share.PublishIfUnchangedAsync(
            fixture.Id, old.Value.Bytes, old.Value.Version, CancellationToken.None));
    }

    [Fact]
    public async Task DeletingPhotoDeletesPrivateDraftAndSharedCopy()
    {
        await using var fixture = new Fixture();
        await fixture.UploadAsync();
        await fixture.Share.PrepareAsync(fixture.Id, [], CancellationToken.None);
        var scan = await fixture.Share.ReadDraftSnapshotAsync(fixture.Id, CancellationToken.None);
        Assert.NotNull(scan);
        Assert.True(await fixture.Share.PublishIfUnchangedAsync(
            fixture.Id, scan.Value.Bytes, scan.Value.Version, CancellationToken.None));

        Assert.True(await fixture.Share.DeleteAllAsync(fixture.Id, CancellationToken.None));
        Assert.False(fixture.Storage.Exists(fixture.Id));
        Assert.False(File.Exists(fixture.Storage.FullPath(fixture.Id, thumbnail: true)));
        Assert.Null(await fixture.Share.ReadDraftAsync(fixture.Id, CancellationToken.None));
        Assert.Null(await fixture.Share.ReadSharedAsync(fixture.Id, CancellationToken.None));
    }

    [Fact]
    public async Task ReuploadRequiresNewDraftAndRejectsOldScanEvenForIdenticalPhoto()
    {
        await using var fixture = new Fixture();
        var ct = CancellationToken.None;
        await fixture.UploadAsync();
        await fixture.Share.PrepareAsync(fixture.Id, [], ct);
        var old = await fixture.Share.ReadDraftSnapshotAsync(fixture.Id, ct);
        Assert.NotNull(old);
        Assert.True(await fixture.Share.PublishIfUnchangedAsync(
            fixture.Id, old.Value.Bytes, old.Value.Version, ct));

        Assert.True(await fixture.Share.DeleteAllAsync(fixture.Id, ct));
        Assert.False(await fixture.Share.DeleteAllAsync(fixture.Id, ct));
        await fixture.UploadAsync();
        Assert.Null(await fixture.Share.ReadDraftAsync(fixture.Id, ct));
        Assert.Null(await fixture.Share.ReadSharedAsync(fixture.Id, ct));
        await fixture.Share.PrepareAsync(fixture.Id, [], ct);
        Assert.False(await fixture.Share.PublishIfUnchangedAsync(
            fixture.Id, old.Value.Bytes, old.Value.Version, ct));
        Assert.Null(await fixture.Share.ReadSharedAsync(fixture.Id, ct));
    }

    private sealed class BlockingUpload(IFormFile inner) : IFormFile
    {
        public TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string ContentType => inner.ContentType;
        public string ContentDisposition => inner.ContentDisposition;
        public IHeaderDictionary Headers => inner.Headers;
        public long Length => inner.Length;
        public string Name => inner.Name;
        public string FileName => inner.FileName;
        public Stream OpenReadStream() => inner.OpenReadStream();
        public void CopyTo(Stream target) => inner.CopyTo(target);
        public async Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult(true);
            await Release.Task.WaitAsync(cancellationToken);
            await inner.CopyToAsync(target, cancellationToken);
        }
    }

    [Fact]
    public async Task DeleteWaitsForInProgressUploadAndRemovesOriginalAndThumbnail()
    {
        await using var fixture = new Fixture();
        using var bitmap = new SKBitmap(16, 12);
        bitmap.Erase(SKColors.Blue);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var bytes = encoded.ToArray();
        using var stream = new MemoryStream(bytes);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var upload = new BlockingUpload(new FormFile(stream, 0, bytes.Length, "file", "test.jpg"));
        var saving = fixture.Share.SaveOriginalAsync(fixture.Id, upload, timeout.Token);
        try
        {
            await upload.Entered.Task.WaitAsync(timeout.Token);
            var deleting = fixture.Share.DeleteAllAsync(fixture.Id, timeout.Token);
            Assert.False(deleting.IsCompleted);
            upload.Release.TrySetResult(true);
            Assert.Equal(PhotoSaveStatus.Saved, await saving);
            Assert.True(await deleting);
            Assert.False(fixture.Storage.Exists(fixture.Id));
            Assert.False(File.Exists(fixture.Storage.FullPath(fixture.Id, thumbnail: true)));
        }
        finally
        {
            upload.Release.TrySetResult(true);
            await saving;
        }
    }

}
