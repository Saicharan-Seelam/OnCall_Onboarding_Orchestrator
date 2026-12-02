$ErrorActionPreference = "Stop"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK is required. Install it from https://dotnet.microsoft.com/download/dotnet/8.0"
}
Set-Location $PSScriptRoot
dotnet restore
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed." }
Write-Host "Starting OnCall Onboarding Orchestrator at http://127.0.0.1:5080" -ForegroundColor Green
dotnet run
