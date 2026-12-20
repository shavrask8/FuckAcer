# Builds the app, then the installer that carries it: dist\Fuck Acer Setup.exe
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet publish FuckAcer.csproj -c Release -o publish | Out-Host
if ($LASTEXITCODE) { throw 'app build failed' }
dotnet publish Installer\FuckAcerSetup.csproj -c Release -o dist | Out-Host
if ($LASTEXITCODE) { throw 'installer build failed' }
Remove-Item publish\*.pdb, dist\*.pdb -ErrorAction SilentlyContinue
Get-Item 'dist\Fuck Acer Setup.exe'
