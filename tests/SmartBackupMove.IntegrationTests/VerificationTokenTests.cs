using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.IntegrationTests;

public class VerificationTokenTests
{
    [Fact]
    public void TokenCannotBeConstructedPubliclyOrSerialized()
    {
        Assert.Empty(typeof(VerificationToken).GetConstructors());
        var token=new VerificationToken(new object(),()=>true);
        Assert.Throws<NotSupportedException>(()=>JsonSerializer.Serialize(token));
        Assert.Throws<NotSupportedException>(()=>JsonSerializer.Deserialize<VerificationToken>("{}"));
    }
    [Fact]
    public void TokenIsBoundToLiveOwnerAndCanOnlyBeUsedOnce()
    {
        var owner=new object();var alive=true;var token=new VerificationToken(owner,()=>alive);
        Assert.Throws<InvalidOperationException>(()=>token.Consume(new object()));
        token.Consume(owner);Assert.Throws<InvalidOperationException>(()=>token.Consume(owner));
        var expired=new VerificationToken(owner,()=>alive);alive=false;
        Assert.Throws<InvalidOperationException>(()=>expired.Consume(owner));
    }
    [Fact]
    public void ProductMoveGateRemainsFalseWithoutNativeTwoVolumeEvidence()=>Assert.False(MoveFeatures.MoveFeatureVerified);
}
