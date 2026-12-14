using System.Text.Json;
using System.Text.Json.Serialization;
namespace SmartBackupMove.Infrastructure.Windows;

[JsonConverter(typeof(VerificationTokenConverter))]
public sealed class VerificationToken
{
    private readonly object owner;
    private readonly Func<bool> alive;
    private int consumed;
    internal VerificationToken(object owner,Func<bool> alive) {this.owner=owner;this.alive=alive;}
    internal void Consume(object owner)
    {
        if(!ReferenceEquals(this.owner,owner)||!alive()) throw new InvalidOperationException("Token không thuộc phiên còn sống.");
        if(Interlocked.Exchange(ref consumed,1)!=0) throw new InvalidOperationException("Token đã dùng; phải xác minh lại.");
    }
}
internal sealed class VerificationTokenConverter : JsonConverter<VerificationToken>
{
    public override VerificationToken Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options) => throw new NotSupportedException("Không lưu token xác minh.");
    public override void Write(Utf8JsonWriter writer,VerificationToken value,JsonSerializerOptions options) => throw new NotSupportedException("Không lưu token xác minh.");
}
