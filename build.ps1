# Needs the .NET 10 SDK (https://dotnet.microsoft.com/download). The finished exe runs without .NET installed.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
dotnet publish (Join-Path $root 'TarkovOverlay.csproj') -c Release -o (Join-Path $root 'bin\publish')
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }
Copy-Item (Join-Path $root 'bin\publish\TarkovOverlay.exe') $root -Force
Write-Host "Build succeeded: $(Join-Path $root 'TarkovOverlay.exe')"
