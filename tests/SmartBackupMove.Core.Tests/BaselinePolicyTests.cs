using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class BaselinePolicyTests
{
    [Fact]
    public void LatestBaseline_IgnoresUnfinishedJobsAndOtherRoots()
    {
        var root=Guid.NewGuid(); var other=Guid.NewGuid();
        var completed=new CatalogJob(Guid.NewGuid(),Guid.NewGuid(),new string('a',64),root,Guid.NewGuid(),BackupMode.Backup,OperationState.BackupVerified,true,TestData.Time)
            {ManifestDurable=true,CatalogSequence=1};
        var unfinished=completed with {JobId=Guid.NewGuid(),ManifestDurable=false,Status=OperationState.NeedsRecovery,CatalogSequence=100};
        var unrelated=completed with {JobId=Guid.NewGuid(),SourceRootId=other,CatalogSequence=200};
        var original=new SourceMapping(Guid.NewGuid(),completed.JobId,root,"Đ.txt","id",TestData.Key(),Guid.NewGuid(),"{}",null);
        var snapshot=new CatalogSnapshot([], [completed,unfinished,unrelated],[],
            [original, original with {MappingId=Guid.NewGuid(),JobId=unfinished.JobId},original with {MappingId=Guid.NewGuid(),SourceRootId=other,JobId=unrelated.JobId}],[],[]);
        Assert.Equal(original,BaselineHistory.Latest(snapshot,root,"đ.txt"));
    }

    [Fact]
    public void BaselineIdentityAndState_AreBoundToDeterministicPlanDigest()
    {
        var file=TestData.File("file.txt");
        var mapping=new SourceMapping(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),file.RelativePath,file.FileId,file.ContentKey!,Guid.NewGuid(),"{}",null);
        var location=new ContentLocation(mapping.LocationId,Guid.NewGuid(),mapping.ContentKey,"saved.txt",new("v","f"),TestData.Time,LocationState.Committed);
        var baseline=new BaselineEvidence(mapping,location,VerificationState.BytesEqual);
        var evidence=new PlanningEvidence([],0,0){Baselines=[baseline]};
        var planner=new BackupPlanner(TestData.Time,TestData.PlanId);
        var plan=planner.Build(TestData.Request,TestData.Scan(file),TestData.Scan(),evidence);
        Assert.Equal(plan.PlanDigest,planner.Build(TestData.Request,TestData.Scan(file),TestData.Scan(),evidence).PlanDigest);
        Assert.NotEqual(plan.PlanDigest,planner.Build(TestData.Request,TestData.Scan(file),TestData.Scan(),evidence with
            {Baselines=[baseline with {Mapping=mapping with {MappingId=Guid.NewGuid()}}]}).PlanDigest);
        var conflict=planner.Build(TestData.Request,TestData.Scan(file),TestData.Scan(),evidence with {Baselines=[baseline with {DestinationState=VerificationState.Mismatch}]});
        Assert.NotEqual(plan.PlanDigest,conflict.PlanDigest);
        Assert.Equal(ActionKind.Conflict,Assert.Single(conflict.Actions).Kind);
    }

    [Theory]
    [InlineData(false,"new",VerificationState.Missing,true,VersionDecision.ReuseExisting)]
    [InlineData(false,"new",VerificationState.Missing,false,VersionDecision.CopyNew)]
    [InlineData(true,"same",VerificationState.BytesEqual,true,VersionDecision.Unchanged)]
    [InlineData(true,"new",VerificationState.BytesEqual,false,VersionDecision.CreateVersion)]
    [InlineData(true,"same",VerificationState.Mismatch,true,VersionDecision.Conflict)]
    [InlineData(true,"new",VerificationState.Mismatch,false,VersionDecision.Conflict)]
    [InlineData(true,"absent",VerificationState.BytesEqual,false,VersionDecision.KeepHistory)]
    [InlineData(true,"same",VerificationState.Missing,false,VersionDecision.Blocked)]
    [InlineData(true,"new",VerificationState.Unverified,false,VersionDecision.Blocked)]
    public void Spec71_DecisionTable(bool hasBaseline,string source,VerificationState target,bool candidate,VersionDecision expected)
    {
        var key=new ContentKey(3,new string('a',64));
        var baseline=hasBaseline ? new SourceMapping(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"file","id",key,Guid.NewGuid(),"{}",null) : null;
        var current=source=="absent" ? null : source=="same" ? key : new ContentKey(3,new string('b',64));
        Assert.Equal(expected,ConflictPolicy.Evaluate(baseline,current,target,candidate));
    }
}
