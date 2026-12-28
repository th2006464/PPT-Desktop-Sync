$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
dotnet run --project tests/PPTDesktopSync.Tests/PPTDesktopSync.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
dotnet build src/PPTDesktopSync/PPTDesktopSync.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
New-Item -ItemType Directory -Force dist | Out-Null
$exe = 'dist/PPT-Desktop-Sync.exe'
Copy-Item 'src/PPTDesktopSync/bin/Release/net472/PPT-Desktop-Sync.exe' $exe -Force
if ((Get-Item $exe).Length -gt 5MB) { throw 'Artifact exceeds 5 MiB' }
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
Set-Content -Encoding ASCII "dist/PPT-Desktop-Sync.exe.sha256" "$hash  PPT-Desktop-Sync.exe"
Write-Host "Built $((Get-Item $exe).Length) bytes"
