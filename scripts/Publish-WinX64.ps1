param()
$ErrorActionPreference = 'Stop'
$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$packageName = (Get-Date -Format 'yyyyMMddTHHmmss') + '-' + [Guid]::NewGuid().ToString('N')
$outputPath = Join-Path $projectRoot "artifacts/publish/win-x64-$packageName"
if (Test-Path -LiteralPath $outputPath) { throw 'Thư mục gói đã tồn tại; từ chối ghi đè.' }
$projectPath = Join-Path $projectRoot 'src/SmartBackupMove.WinForms/SmartBackupMove.WinForms.csproj'
& dotnet publish $projectPath -c Release -r win-x64 --self-contained false -o $outputPath
$publishExit = $LASTEXITCODE
# Restore không RID trả lockfile về cấu hình build thường, kể cả khi publish lỗi.
& dotnet restore $projectPath
if ($LASTEXITCODE -ne 0) { throw 'Không trả được lockfile về cấu hình build thường sau publish.' }
if ($publishExit -ne 0) { throw "Publish thất bại: $publishExit" }
Write-Output "Đã tạo gói framework-dependent: $outputPath"
Write-Output 'Máy đích cần .NET Desktop Runtime 10 x64. Chuyển toàn bộ thư mục output.'
