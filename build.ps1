# build.ps1 - Compile GP-Split-VPN.exe (AnyCPU portable Windows GUI, .NET Framework 4.8)
param(
    [string]$OutExe = ''
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Src = Join-Path $Root 'src'
if ([string]::IsNullOrWhiteSpace($OutExe)) {
    $OutExe = Join-Path $Root 'GP-Split-VPN.exe'
}

$Csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $Csc)) {
    throw "csc.exe tidak ditemukan di $Csc"
}

$FwDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$Refs = @(
    'System.dll',
    'System.Core.dll',
    'System.Drawing.dll',
    'System.Windows.Forms.dll',
    'System.Net.Http.dll',
    'System.Security.dll',
    'System.Web.Extensions.dll'
) | ForEach-Object { "/r:$FwDir\$_" }

$Sources = @(
    (Join-Path $Src 'Models.cs'),
    (Join-Path $Src 'SamlAuth.cs'),
    (Join-Path $Src 'NetworkManager.cs'),
    (Join-Path $Src 'VpnController.cs'),
    (Join-Path $Src 'MainForm.cs'),
    (Join-Path $Src 'Program.cs')
)

$Manifest = Join-Path $Src 'app.manifest'
$IconFile = Join-Path $Src 'vpn.ico'

$ArgsList = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    "/win32manifest:$Manifest",
    "/win32icon:$IconFile",
    "/out:$OutExe"
) + $Refs + $Sources

Write-Host "Compiling $OutExe..."
& $Csc @ArgsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $OutExe
Write-Host ("BUILD OK: {0} ({1:N1} KB)" -f $fi.FullName, ($fi.Length / 1KB))
