using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.IntegrationTests;

public class CleanupStateContractTests
{
    [Fact]
    public async Task CompletedRealBackup_ActualOperationStateIsAcceptedByProductionAuthorizationSql()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var result=await BaselineBackupTests.Run(plan);
        var snapshot=await BaselineBackupTests.Read(destination);
        Assert.True(result.ManifestDurable);Assert.True(Assert.Single(snapshot.Jobs).ManifestDurable);
        Assert.Equal(OperationState.BackupVerified,Assert.Single(snapshot.Operations).State);
        var before=BaselineBackupTests.Tree(source);
        using var db=CatalogRecoveryTests.OpenRaw(Path.Combine(destination,".smartbackup"));
        Assert.Equal(1,Authorize(db,Assert.Single(snapshot.Mappings).MappingId));
        Assert.Equal("CleanupEligible",CatalogRecoveryTests.Scalar(db,"SELECT State FROM Operations;"));
        Assert.Equal(before,BaselineBackupTests.Tree(source));
    }

    [Fact]
    public async Task ProductionAuthorizationSql_AcceptsExactlyStateMachinePredecessorsOrIdempotentEligible()
    {
        using var workspace=new TemporaryWorkspace();var (_,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);var snapshot=await BaselineBackupTests.Read(destination);
        using var db=CatalogRecoveryTests.OpenRaw(Path.Combine(destination,".smartbackup"));
        foreach(var from in Enum.GetValues<OperationState>())
        {
            using(var reset=db.CreateCommand())
            {reset.CommandText="UPDATE Operations SET State=$state;";reset.Parameters.AddWithValue("$state",from.ToString());reset.ExecuteNonQuery();}
            var expected=OperationStateMachine.CanTransition(from,OperationState.CleanupEligible)||from==OperationState.CleanupEligible;
            var changed=Authorize(db,Assert.Single(snapshot.Mappings).MappingId);
            Assert.True(changed==(expected?1:0),$"SQL/state machine lệch ở {from}: expected {(expected?1:0)}, actual {changed}.");
        }
    }

    private static int Authorize(SqliteConnection db,Guid mappingId)
    {
        // Chạy chính câu SQL production, không sao chép danh sách state vào test.
        var root=new DirectoryInfo(AppContext.BaseDirectory);
        while(root is not null&&!File.Exists(Path.Combine(root.FullName,"SmartBackupMove.sln"))) root=root.Parent;
        Assert.NotNull(root);
        var source=File.ReadAllText(Path.Combine(root.FullName,"src","SmartBackupMove.Infrastructure","Cleanup","SourceQuarantineService.Move.cs"));
        var sql=Regex.Match(source,"UPDATE Operations SET State='CleanupEligible'[^\"]+").Value;
        Assert.NotEmpty(sql);
        using var command=db.CreateCommand();command.CommandText=sql;
        command.Parameters.AddWithValue("$mapping",mappingId.ToString());return command.ExecuteNonQuery();
    }
}
