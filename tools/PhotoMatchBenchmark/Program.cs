using System.Security.Cryptography;
using System.Text.Json;
using KayipEsya.Api.Services;

internal sealed record ImagePair(
    string PairId, string Split,
    string LeftObjectId, string RightObjectId,
    bool SamePhysicalObject, string LeftImage, string RightImage);
internal sealed record PairManifest(ImagePair[] Pairs);
internal sealed record BenchmarkOutput(
    string Protocol, int SuppliedPairs, int ExcludedUnusablePairs,
    int ScoredPairs, PhotoMatchBenchmark.Summary Evaluation,
    string Limitations);

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            Run(args);
            return 0;
        }
        catch (Exception e)
        {
            // Never include image names, paths or a source stack trace in output.
            Console.Error.WriteLine("Benchmark rejected input: " +
                (e is ArgumentException or InvalidDataException or JsonException
                    ? "invalid or insufficient consented dataset."
                    : "image processing or output failed."));
            return 1;
        }
    }

    private static void Run(string[] args)
    {
        if (args.Length != 6 || args[0] != "--manifest" ||
            args[2] != "--root" || args[4] != "--output")
            throw new ArgumentException("Required --manifest --root --output.");

        var manifestFile = Path.GetFullPath(args[1]);
        var root = Path.GetFullPath(args[3]);
        var output = Path.GetFullPath(args[5]);
        var relativeOutput = Path.GetRelativePath(root, output);
        if (Path.GetExtension(output).ToLowerInvariant() != ".json" ||
            string.Equals(output, manifestFile, StringComparison.OrdinalIgnoreCase) ||
            Path.IsPathRooted(relativeOutput) ||
            relativeOutput == ".." ||
            relativeOutput.StartsWith(".." + Path.DirectorySeparatorChar,
                StringComparison.Ordinal))
            throw new InvalidDataException("Unsafe output destination.");
        if (!Directory.Exists(root) || !File.Exists(manifestFile))
            throw new InvalidDataException("Missing offline dataset.");
        var file = new FileInfo(manifestFile);
        if (file.Length is < 1 or > 2_000_000)
            throw new InvalidDataException("Manifest size invalid.");

        var manifest = JsonSerializer.Deserialize<PairManifest>(
            File.ReadAllText(manifestFile),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (manifest?.Pairs is null || manifest.Pairs.Length is < 1 or > 10000)
            throw new InvalidDataException("Invalid pair manifest.");
        if (manifest.Pairs.Any(p => p is null))
            throw new InvalidDataException("Null pair.");

        // Reject object-ID leakage and inconsistent ground-truth labels BEFORE
        // excluding any unreadable images. The holdout stays object-disjoint.
        PhotoMatchBenchmark.Evaluate(manifest.Pairs.Select(p =>
            new PhotoMatchBenchmark.PairScore(
                p.PairId, p.Split, p.LeftObjectId, p.RightObjectId,
                p.SamePhysicalObject, 0)).ToArray());

        var scores = new List<PhotoMatchBenchmark.PairScore>();
        int excluded = 0;
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var shaCache = new Dictionary<string, string>(StringComparer.Ordinal);
        var imageCache = new Dictionary<string, PhotoFingerprint?>(StringComparer.Ordinal);
        foreach (var p in manifest.Pairs)
        {
            string left = SafeFile(root, p.LeftImage);
            string right = SafeFile(root, p.RightImage);
            string leftHash = Sha(left, shaCache);
            string rightHash = Sha(right, shaCache);
            if (leftHash == rightHash)
                throw new InvalidDataException("Duplicate photographic evidence.");

            RegisterHash(leftHash, p.LeftObjectId, hashes);
            RegisterHash(rightHash, p.RightObjectId, hashes);

            var leftFingerprint = Fingerprint(left, imageCache);
            var rightFingerprint = Fingerprint(right, imageCache);
            if (leftFingerprint is null || rightFingerprint is null)
            {
                excluded++;
                continue;
            }
            scores.Add(new PhotoMatchBenchmark.PairScore(
                p.PairId, p.Split, p.LeftObjectId, p.RightObjectId,
                p.SamePhysicalObject,
                PhotoSimilarity.Score(leftFingerprint, rightFingerprint)));
        }

        if (scores.Count == 0)
            throw new InvalidDataException("No usable image pairs.");

        var summary = PhotoMatchBenchmark.Evaluate(scores);
        var result = new BenchmarkOutput(
            "offline-v1", manifest.Pairs.Length, excluded, scores.Count,
            summary, "Exploratory paired-image scores only. Same-object labels " +
            "require different authorized photographs. No confidence intervals, " +
            "production calibration, ownership claim or model update.");
        // Aggregate output contains no source images, filenames, object IDs
        // or user identities. No network I/O; no live DB access.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(result,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
            { WriteIndented = true });
        // Do not follow directory links or an existing linked output file.
        string outputParent = Path.GetDirectoryName(output)!;
        if (File.Exists(output) &&
            (File.GetAttributes(output) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked output file.");
        var parentRelative = Path.GetRelativePath(root, outputParent);
        string outputComponent = root;
        if ((File.GetAttributes(outputComponent) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked output root.");
        if (parentRelative != ".")
        {
            foreach (var component in parentRelative.Split(
                new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                outputComponent = Path.Combine(outputComponent, component);
                if (Directory.Exists(outputComponent) &&
                    (File.GetAttributes(outputComponent) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked output directory.");
            }
        }
        Directory.CreateDirectory(outputParent);
        File.WriteAllBytes(output, bytes);
        Console.WriteLine("Aggregate offline benchmark completed. " +
            $"Pairs scored: {scores.Count}; excluded: {excluded}; " +
            $"status: {summary.Status}. No application setting changed.");
    }

    private static void RegisterHash(
        string hash, string objectId, Dictionary<string, string> assignments)
    {
        if (assignments.TryGetValue(hash, out var existing) &&
            !string.Equals(existing, objectId, StringComparison.Ordinal))
            throw new InvalidDataException("Conflicting duplicated image labels.");
        assignments[hash] = objectId;
    }

    private static string SafeFile(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) ||
            Path.IsPathRooted(relative) ||
            relative.Split(new[] { '/', '\\' }, StringSplitOptions.None)
                .Any(part => part is "" or "." or ".."))
            throw new InvalidDataException("Unsafe relative path.");

        string path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) +
            Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Image outside dataset root.");

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp") ||
            !File.Exists(path))
            throw new InvalidDataException("Unsupported or missing image.");
        var info = new FileInfo(path);
        if (info.Length is < 128 or > 10_000_000)
            throw new InvalidDataException("Image file size outside limits.");

        // Reject path components that are filesystem links/reparse points.
        string current = root;
        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked dataset root.");
        foreach (var part in relative.Split(new[] { '/', '\\' }))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked image path.");
        }
        return path;
    }

    private static string Sha(string path, Dictionary<string, string> cache)
    {
        if (!cache.TryGetValue(path, out string? hash))
        {
            using var file = File.OpenRead(path);
            hash = Convert.ToHexString(SHA256.HashData(file));
            cache[path] = hash;
        }
        return hash;
    }

    private static PhotoFingerprint? Fingerprint(
        string path, Dictionary<string, PhotoFingerprint?> cache)
    {
        if (!cache.TryGetValue(path, out var print))
        {
            print = PhotoSimilarity.TryFingerprint(path);
            if (print is not null && !PhotoSimilarity.HasUsableTexture(print))
                print = null;
            cache[path] = print;
        }
        return print;
    }
}
