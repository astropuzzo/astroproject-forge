using System.Collections.Concurrent;
using System.IO.Enumeration;
using AstroForge.Core.Models;
using AstroForge.Core.Parsing;
using AstroForge.Core.Sessions;

namespace AstroForge.Core.Scanning;

/// <param name="Read">The images read since the last report.</param>
public sealed record ScanProgress(int Completed, int Total, string CurrentFile, IReadOnlyList<FrameMetadata>? Read = null);

public sealed class ProjectScanner
{
    private static readonly string[] Extensions = [".fit", ".fits", ".fts", ".xisf"];
    /// <summary>The folders WBPP fills with copies of every frame, one per step.</summary>
    private static readonly string[] WbppSteps = ["calibrated", "cosmetized", "debayered", "registered", "ldd_lps"];
    public int LastCacheHits { get; private set; }
    /// <summary>Images left out because PixInsight or Siril had already worked on them: counted as frames they would be the same night three times over.</summary>
    public int LastProcessedFiles { get; private set; }
    public bool LastSkippedSteps { get; private set; }
    public int LastParsedFiles { get; private set; }

    public async Task<IReadOnlyList<FrameMetadata>> ScanAsync(
        IEnumerable<string> roots,
        SessionSettings sessionSettings,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default,
        IHeaderCache? cache = null,
        bool keepProcessed = false)
    {
        // Enumeration already carries size and write time (on Windows for free from the directory listing): no stat per file.
        LastSkippedSteps = false;
        var files = roots.SelectMany(Enumerate).DistinctBy(file => file.FullName, IO.PathIdentity.Comparer).ToArray();
        var frames = new FrameMetadata[files.Length];
        var completed = 0;
        var cacheHits = 0;
        var parsedFiles = 0;
        // Thousands of files would flood the UI thread with one report each: report about every 0.5%, always the last one.
        var progressStep = Math.Max(1, files.Length / 200);
        var recent = new ConcurrentQueue<FrameMetadata>();
        // Header reads are small and synchronous: the bounded parallel loop keeps a fixed number of workers busy without
        // paying the async overhead per file.
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Length), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2), CancellationToken = cancellationToken }, (index, token) =>
        {
            var info = files[index];
            var path = info.FullName;
            try
            {
                Dictionary<string, object?> headers;
                if (cache?.TryGet(path, info.Length, info.LastWriteTimeUtc.Ticks, out headers!) == true)
                    Interlocked.Increment(ref cacheHits);
                else
                {
                    headers = path.EndsWith(".xisf", StringComparison.OrdinalIgnoreCase)
                        ? XisfHeaderReader.Read(path, token)
                        : FitsHeaderReader.Read(path, token);
                    cache?.Put(path, info.Length, info.LastWriteTimeUtc.Ticks, headers);
                    Interlocked.Increment(ref parsedFiles);
                }
                frames[index] = FrameClassifier.Classify(path, headers, sessionSettings);
                // Masters in WBPP's own folder were made from files that are probably here too.
                if (frames[index].IsMaster && info.Directory is { Parent: { } output } folder && folder.Name.Equals("master", StringComparison.OrdinalIgnoreCase)
                    && WbppSteps.Append("logs").Any(step => Directory.Exists(System.IO.Path.Join(output.FullName, step)))) frames[index].IsProcessed = true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                var frame = new FrameMetadata { Path = path, Kind = FrameKind.Unknown };
                frame.Issues.Add(new("image.unreadable", IssueSeverity.Error, exception.Message));
                frames[index] = frame;
            }
            frames[index].Length = info.Length;
            recent.Enqueue(frames[index]);
            var done = Interlocked.Increment(ref completed);
            if (progress is not null && (done % progressStep == 0 || done == files.Length))
            {
                var read = new List<FrameMetadata>();
                while (recent.TryDequeue(out var frame)) read.Add(frame);
                progress.Report(new(done, files.Length, info.Name, read));
            }
            return ValueTask.CompletedTask;
        });
        if (cache is not null) await cache.SaveAsync(cancellationToken);
        LastCacheHits = cacheHits;
        LastParsedFiles = parsedFiles;
        // Masters are kept whatever they went through: a master Flat is calibrated by nature.
        var usable = frames.Where(frame => keepProcessed || frame.IsMaster || !frame.IsProcessed).ToArray();
        LastProcessedFiles = frames.Length - usable.Length;
        Array.Sort(usable, (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Path, right.Path));
        return usable;
    }

    private IEnumerable<FileInfo> Enumerate(string root)
    {
        if (File.Exists(root) && IsImage(System.IO.Path.GetFileName(root))) return [new FileInfo(System.IO.Path.GetFullPath(root))];
        if (!Directory.Exists(root)) return [];
        // One folder that cannot be read (System Volume Information on a drive root) must not abort the whole scan.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        return new FileSystemEnumerable<FileInfo>(System.IO.Path.GetFullPath(root), (ref FileSystemEntry entry) => (FileInfo)entry.ToFileSystemInfo(), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory && IsImage(entry.FileName),
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
            {
                if (!IsWbppStep(ref entry)) return true;
                LastSkippedSteps = true;
                return false;
            }
        };
    }

    // "._name" files are macOS resource forks left on shared drives, not images.
    private static bool IsImage(ReadOnlySpan<char> name)
    {
        if (name.StartsWith("._")) return false;
        foreach (var extension in Extensions) if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // Only next to WBPP's own "master" or "logs": somebody else's folder called "registered" is read.
    private static bool IsWbppStep(ref FileSystemEntry entry)
    {
        foreach (var step in WbppSteps)
            if (entry.FileName.Equals(step, StringComparison.OrdinalIgnoreCase))
                return Directory.Exists(System.IO.Path.Join(entry.Directory, "master")) || Directory.Exists(System.IO.Path.Join(entry.Directory, "logs"));
        return false;
    }
}
