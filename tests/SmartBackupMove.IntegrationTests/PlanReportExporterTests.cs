using System.Text;
using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Planning;
using SmartBackupMove.Infrastructure.Reporting;

namespace SmartBackupMove.IntegrationTests;

public class PlanReportExporterTests
{
    [Theory]
    [InlineData("=SUM(A1:A2)", "\"'=SUM(A1:A2)\"")]
    [InlineData("+cmd", "\"'+cmd\"")]
    [InlineData("-1", "\"'-1\"")]
    [InlineData("@name", "\"'@name\"")]
    [InlineData("a,\"b\"\r\nc", "\"a,\"\"b\"\"\r\nc\"")]
    public void CsvCell_EscapesAndNeutralizesFormulas(string value, string expected) => Assert.Equal(expected, PlanReportExporter.CsvCell(value));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportInsideEitherRoot_IsRejected(bool source)
    {
        using var workspace = new TemporaryWorkspace();
        var result = await Result(workspace);
        var root = source ? result.Plan.Request.SourceRoot : result.Plan.Request.DestinationRoot;
        var output = Path.Combine(root, "report.json");
        await Assert.ThrowsAsync<IOException>(() => new PlanReportExporter().ExportAsync(result, output, CancellationToken.None));
        Assert.False(File.Exists(output));
    }

    [JunctionFact]
    public async Task ExportThroughJunctionAlias_IsRejected()
    {
        using var workspace = new TemporaryWorkspace();
        var result = await Result(workspace);
        var alias = Path.Combine(workspace.RootPath, "alias");
        WindowsFixture.CreateJunction(alias, result.Plan.Request.DestinationRoot);
        try
        {
            await Assert.ThrowsAsync<IOException>(() => new PlanReportExporter().ExportAsync(result, Path.Combine(alias, "report.json"), CancellationToken.None));
            Assert.False(File.Exists(Path.Combine(result.Plan.Request.DestinationRoot, "report.json")));
        }
        finally { WindowsFixture.RemoveJunction(workspace, alias); }
    }

    [Fact]
    public async Task ExportNeverOverwritesExistingFile()
    {
        using var workspace = new TemporaryWorkspace();
        var result = await Result(workspace);
        var output = Path.Combine(workspace.RootPath, "existing.json");
        await File.WriteAllTextAsync(output, "unchanged");
        await Assert.ThrowsAsync<IOException>(() => new PlanReportExporter().ExportAsync(result, output, CancellationToken.None));
        Assert.Equal("unchanged", await File.ReadAllTextAsync(output));
    }

    [Fact]
    public async Task JsonAndCsvExport_AreUtf8AndRetainCloudExclusions()
    {
        using var workspace = new TemporaryWorkspace();
        var result = await Result(workspace);
        result = result with { SourceScan = result.SourceScan with { CloudExclusions = [new("chưa tải.pdf", false, FileAttributes.Offline, "Chưa được sao lưu")] } };
        var jsonPath = Path.Combine(workspace.RootPath, "report.json");
        var csvPath = Path.Combine(workspace.RootPath, "report.csv");
        await new PlanReportExporter().ExportAsync(result, jsonPath, CancellationToken.None);
        await new PlanReportExporter().ExportAsync(result, csvPath, CancellationToken.None);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath, Encoding.UTF8));
        Assert.Equal("chưa tải.pdf", json.RootElement.GetProperty("SourceScan").GetProperty("CloudExclusions")[0].GetProperty("RelativePath").GetString());
        var csv = await File.ReadAllTextAsync(csvPath, Encoding.UTF8);
        Assert.Contains("Nguồn", csv);
        Assert.Contains("chưa tải.pdf", csv);
        Assert.Contains("Chưa được sao lưu", csv);
    }

    [Fact]
    public async Task RootReplacedAfterScan_RejectsExport()
    {
        using var workspace = new TemporaryWorkspace();
        var result = await Result(workspace);
        var source = result.Plan.Request.SourceRoot;
        Directory.Move(source, Path.Combine(workspace.RootPath, "original-source"));
        Directory.CreateDirectory(source);
        var output = Path.Combine(workspace.RootPath, "report.json");
        await Assert.ThrowsAsync<IOException>(() => new PlanReportExporter().ExportAsync(result, output, CancellationToken.None));
        Assert.False(File.Exists(output));
    }

    [JunctionFact]
    public async Task RootReplacedByJunction_RejectsExportThroughRealPath()
    {
        using var workspace = new TemporaryWorkspace();
        var result = await Result(workspace);
        var source = result.Plan.Request.SourceRoot;
        var other = WindowsFixture.CreateRoot(workspace, "other");
        Directory.Move(source, Path.Combine(workspace.RootPath, "original-source"));
        WindowsFixture.CreateJunction(source, other);
        try
        {
            var output = Path.Combine(other, "report.json");
            await Assert.ThrowsAsync<IOException>(() => new PlanReportExporter().ExportAsync(result, output, CancellationToken.None));
            Assert.False(File.Exists(output));
        }
        finally { WindowsFixture.RemoveJunction(workspace, source); }
    }

    [Fact]
    public async Task MissingRootIdentity_RejectsExportBeforeCreatingFile()
    {
        using var workspace = new TemporaryWorkspace();
        var result = await Result(workspace);
        result = result with { SourceScan = result.SourceScan with { RootIdentity = new("", ""), IsComplete = false } };
        var output = Path.Combine(workspace.RootPath, "report.json");
        await Assert.ThrowsAsync<IOException>(() => new PlanReportExporter().ExportAsync(result, output, CancellationToken.None));
        Assert.False(File.Exists(output));
    }

    private static async Task<PlanningResult> Result(TemporaryWorkspace workspace)
    {
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await PlanningServiceTests.Write(a, "Bài tập.pdf", "abc");
        return await new PlanningService().BuildAsync(new(a, b, BackupMode.Backup, []), CancellationToken.None);
    }
}
