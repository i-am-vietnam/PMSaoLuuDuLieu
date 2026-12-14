using SmartBackupMove.Core.Models;
using System.Buffers;
using System.Security.Cryptography;
namespace SmartBackupMove.Infrastructure.FileSystem;
public static class VerifiedByteComparison
{
    public static async Task<bool> CompareAsync(Stream first,Stream second,ContentKey expected,CancellationToken ct,Action<long>? onRead=null)
    {
        const int size=64*1024;var a=ArrayPool<byte>.Shared.Rent(size);var b=ArrayPool<byte>.Shared.Rent(size);
        using var hashA=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);using var hashB=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long length=0;
        try
        {
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                var x=await first.ReadAtLeastAsync(a.AsMemory(0,size),size,false,ct).ConfigureAwait(false);
                var y=await second.ReadAtLeastAsync(b.AsMemory(0,size),size,false,ct).ConfigureAwait(false);
                onRead?.Invoke(x+y);ct.ThrowIfCancellationRequested();
                if(x!=y||!a.AsSpan(0,x).SequenceEqual(b.AsSpan(0,y))) return false;
                if(x==0) return length==expected.Length&&Convert.ToHexStringLower(hashA.GetHashAndReset())==expected.Sha256Hex&&Convert.ToHexStringLower(hashB.GetHashAndReset())==expected.Sha256Hex;
                length+=x;if(length>expected.Length) return false;
                hashA.AppendData(a,0,x);hashB.AppendData(b,0,y);
            }
        }
        finally {ArrayPool<byte>.Shared.Return(a);ArrayPool<byte>.Shared.Return(b);}
    }
}
