namespace SmartBackupMove.Core.Models;

public sealed record ContentKey
{
    public long Length { get; }
    public string Sha256Hex { get; }

    public ContentKey(long length, string sha256Hex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentNullException.ThrowIfNull(sha256Hex);
        if (sha256Hex.Length != 64 || sha256Hex.Any(c => c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')))
            throw new ArgumentException("SHA-256 phải gồm đúng 64 ký tự hex chữ thường.", nameof(sha256Hex));
        Length = length;
        Sha256Hex = sha256Hex;
    }
}
