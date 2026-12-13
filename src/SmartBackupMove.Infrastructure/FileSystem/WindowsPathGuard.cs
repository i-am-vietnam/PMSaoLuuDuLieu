using System.Collections.Immutable;
using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.FileSystem;

public sealed class WindowsPathGuard : IPathGuard
{
    public Task<PathGuardResult> ValidateAsync(string sourceRoot, string destinationRoot, CancellationToken cancellationToken) =>
        Task.Run(() => Validate(sourceRoot, destinationRoot, cancellationToken), cancellationToken);

    private static PathGuardResult Validate(string sourceRoot, string destinationRoot, CancellationToken ct)
    {
        var errors = ImmutableArray.CreateBuilder<string>();
        FileIdentity? sourceIdentity = null, destinationIdentity = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            sourceRoot = Normalize(sourceRoot);
            destinationRoot = Normalize(destinationRoot);
            using var source = NativeMethods.OpenMetadata(sourceRoot, followLinks: true);
            using var destination = NativeMethods.OpenMetadata(destinationRoot, followLinks: true);
            sourceIdentity = NativeMethods.GetInfo(source, sourceRoot).Identity;
            destinationIdentity = NativeMethods.GetInfo(destination, destinationRoot).Identity;
            var realSource = Normalize(NativeMethods.GetFinalPath(source, sourceRoot));
            var realDestination = Normalize(NativeMethods.GetFinalPath(destination, destinationRoot));
            if (sourceIdentity == destinationIdentity || IsWithin(sourceRoot, destinationRoot) || IsWithin(destinationRoot, sourceRoot) ||
                IsWithin(realSource, realDestination) || IsWithin(realDestination, realSource) ||
                HasAncestorIdentity(realSource, destinationIdentity, ct) || HasAncestorIdentity(realDestination, sourceIdentity, ct))
                errors.Add("Nguồn và đích trùng nhau hoặc lồng nhau, kể cả alias qua junction/mount point.");
            ValidateDirectoryChain(sourceRoot, ct);
            ValidateDirectoryChain(destinationRoot, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            errors.Add(ex.Message);
        }
        return new(sourceRoot, destinationRoot, sourceIdentity, destinationIdentity, errors.ToImmutable());
    }

    internal static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new ArgumentException("Cần đường dẫn thư mục đầy đủ, không dùng device path.", nameof(path));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    internal static bool IsWithin(string path, string root) =>
        string.Equals(path, root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(root) + (Path.EndsInDirectorySeparator(root) ? "" : Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

    internal static void ValidateDirectoryChain(string path, CancellationToken ct)
    {
        using var lease = DirectoryReadLease.Acquire(path, ct);
    }

    private static bool HasAncestorIdentity(string path, FileIdentity identity, CancellationToken ct)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(current)))
        {
            ct.ThrowIfCancellationRequested();
            using var handle = NativeMethods.OpenMetadata(current, followLinks: true);
            if (NativeMethods.GetInfo(handle, current).Identity == identity)
                return true;
        }
        return false;
    }
}
