namespace SmartBackupMove.Core.Abstractions;

public interface IByteComparer
{
    Task<bool> AreEqualAsync(Stream source, Stream destination, CancellationToken cancellationToken);
}
