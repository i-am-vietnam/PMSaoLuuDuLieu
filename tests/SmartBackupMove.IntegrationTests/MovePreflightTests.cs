using System.Text.Json.Nodes;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Cleanup;

namespace SmartBackupMove.IntegrationTests;

public class MovePreflightTests
{
    // Các ca âm cục bộ: không phải chứng cứ cho Move hai volume, không có rename nguồn.
    [Theory]
    [InlineData("backup","xác nhận")]
    [InlineData("approval","xác nhận")]
    [InlineData("list","xác nhận")]
    [InlineData("old-confirmation","xác nhận")]
    [InlineData("digest","kế hoạch")]
    [InlineData("same-volume","cùng volume")]
    [InlineData("partial","Manifest")]
    [InlineData("not-durable","đối soát")]
    [InlineData("pending-recovery","đối soát")]
    public async Task InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(string scenario,string reason)
    {
        using var workspace=new TemporaryWorkspace();var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var result=await BaselineBackupTests.Run(plan);var mapping=Assert.Single((await BaselineBackupTests.Read(destination)).Mappings);
        var q=Path.Combine(workspace.RootPath,"quarantine");
        var request=new CleanupRequest(destination,result.JobId,mapping.MappingId,plan.PlanDigest,q,BackupMode.Move,true,true,DateTimeOffset.UtcNow);
        switch(scenario)
        {
            case "backup":request=request with {Mode=BackupMode.Backup};break;
            case "approval":request=request with {CurrentPlanApproved=false};break;
            case "list":request=request with {FileListConfirmed=false};break;
            case "old-confirmation":request=request with {ConfirmedUtc=DateTimeOffset.UtcNow.AddHours(-1)};break;
            case "digest":request=request with {PlanDigest=new string('b',64)};break;
            case "not-durable":
                using(var db=CatalogRecoveryTests.OpenRaw(Path.Combine(destination,".smartbackup"))) CatalogRecoveryTests.Execute(db,"UPDATE Jobs SET ManifestDurable=0;");break;
            case "pending-recovery":
                using(var db=CatalogRecoveryTests.OpenRaw(Path.Combine(destination,".smartbackup"))) CatalogRecoveryTests.Execute(db,"UPDATE ContentLocations SET State='Invalid',RecoveryAcknowledged=0;");break;
            case "partial":
                var path=Path.Combine(destination,".smartbackup","manifests",result.JobId+".json");
                var json=JsonNode.Parse(await File.ReadAllTextAsync(path))!;json["SchemaVersion"]=2;json["IsPartial"]=true;json["PublicationId"]=Guid.NewGuid();json["ScanComplete"]=false;json["Errors"]=new JsonArray("job chưa đầy đủ");
                await File.WriteAllTextAsync(path,json.ToJsonString());break;
        }
        var before=RestoreTests.Tree(source);
        Exception error=scenario=="partial"
            ? await Assert.ThrowsAsync<InvalidDataException>(()=>new SourceQuarantineService(true).VerifyAsync(request,CancellationToken.None))
            : await Assert.ThrowsAsync<IOException>(()=>new SourceQuarantineService(true).VerifyAsync(request,CancellationToken.None));
        Assert.Contains(reason,error.Message,StringComparison.OrdinalIgnoreCase);Assert.Equal(before,RestoreTests.Tree(source));Assert.False(Directory.Exists(q));
    }
}
