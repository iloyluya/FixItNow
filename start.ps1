param(
    [int]$Port = 5084,
    [switch]$PublishOnly
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Push-Location (Join-Path $root 'frontend')
try {
    npm.cmd ci --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
    npm.cmd run build
    if ($LASTEXITCODE -ne 0) { throw 'Frontend build failed.' }
}
finally { Pop-Location }

$publish = Join-Path $root 'publish'
dotnet publish (Join-Path $root 'backend/FixItNow.Api.csproj') -c Release -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Backend publish failed.' }
$web = Join-Path $publish 'wwwroot'
New-Item -ItemType Directory -Path $web -Force | Out-Null
Copy-Item -Path (Join-Path $root 'frontend/dist/*') -Destination $web -Recurse -Force
if ($PublishOnly) { return }

Push-Location $publish
try {
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    Write-Host "FixItNow: http://localhost:$Port"
    dotnet .\FixItNow.Api.dll --urls "http://localhost:$Port"
    if ($LASTEXITCODE -ne 0) { throw 'FixItNow exited with an error.' }
}
finally { Pop-Location }
