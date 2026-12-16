# build-portable.ps1 - Build GP-Split-VPN Portable Folder & ZIP (x64 + ARM64)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$BinRoot = Join-Path $Root 'bin'
$X64Src = Join-Path $BinRoot 'x64'
$Arm64Src = Join-Path $BinRoot 'arm64'

if (-not (Test-Path (Join-Path $X64Src 'cli\gpclient.exe'))) {
    throw "Missing x64 bundle at $X64Src\cli\gpclient.exe"
}
if (-not (Test-Path (Join-Path $X64Src 'gpauth.exe'))) {
    throw "Missing x64 gpauth.exe at $X64Src\gpauth.exe"
}
if (-not (Test-Path (Join-Path $Arm64Src 'cli\gpclient.exe'))) {
    throw "Missing arm64 bundle at $Arm64Src\cli\gpclient.exe"
}
if (-not (Test-Path (Join-Path $Arm64Src 'gpauth.exe'))) {
    throw "Missing arm64 gpauth.exe at $Arm64Src\gpauth.exe"
}

$TempStageParent = Join-Path $env:TEMP ('gp_split_stage_' + [Guid]::NewGuid().ToString('N'))
$StageDir = Join-Path $TempStageParent 'GP-Split-VPN'
New-Item -ItemType Directory -Path $StageDir -Force | Out-Null

try {
    # 1. Compile GP-Split-VPN.exe directly into clean stage
    $StageExe = Join-Path $StageDir 'GP-Split-VPN.exe'
    & (Join-Path $Root 'build.ps1') -OutExe $StageExe

    # 2. Copy bin (x64, arm64, licenses) and README.txt (NEVER gp-split-vpn.json!)
    Copy-Item -Path $BinRoot -Destination (Join-Path $StageDir 'bin') -Recurse -Force
    Copy-Item -Path (Join-Path $Root 'README.txt') -Destination (Join-Path $StageDir 'README.txt') -Force

    # Sanity check: ensure no personal config or cookie leaked into portable stage
    $leaks = Get-ChildItem -Path $StageDir -Recurse -Include 'gp-split-vpn.json','cookie.bin' -ErrorAction SilentlyContinue
    if ($leaks) {
        throw ("Refusing to package personal/config files: " + (($leaks | Select-Object -ExpandProperty Name) -join ', '))
    }

    # 3. Create ZIP archive with root folder GP-Split-VPN/
    $ZipPath = Join-Path $Root 'GP-Split-VPN-Portable.zip'
    if (Test-Path $ZipPath) {
        Remove-Item -Path $ZipPath -Force
    }

    Write-Host "Creating $ZipPath..."
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $TempStageParent,
        $ZipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false
    )

    $zipInfo = Get-Item $ZipPath
    Write-Host ("PORTABLE ZIP OK: {0} ({1:N2} MB)" -f $zipInfo.FullName, ($zipInfo.Length / 1MB))

    # 4. Best-effort update portable\GP-Split-VPN and root GP-Split-VPN.exe if not locked by a running instance
    $LocalPortable = Join-Path $Root 'portable\GP-Split-VPN'
    try {
        if (Test-Path $LocalPortable) {
            Remove-Item -Path $LocalPortable -Recurse -Force
        }
        Copy-Item -Path $StageDir -Destination $LocalPortable -Recurse -Force
        Write-Host "UPDATED LOCAL PORTABLE FOLDER: $LocalPortable"
    } catch {
        Write-Host "NOTE: portable\GP-Split-VPN sedang dipakai proses aktif (tidak ditimpa); gunakan GP-Split-VPN-Portable.zip."
    }

    $RootExe = Join-Path $Root 'GP-Split-VPN.exe'
    try {
        Copy-Item -Path $StageExe -Destination $RootExe -Force
        Write-Host "UPDATED ROOT EXE: $RootExe"
    } catch {
        Write-Host "NOTE: Root GP-Split-VPN.exe sedang dipakai proses aktif (tidak ditimpa)."
    }
} finally {
    if (Test-Path $TempStageParent) {
        Remove-Item -Path $TempStageParent -Recurse -Force -ErrorAction SilentlyContinue
    }
}
