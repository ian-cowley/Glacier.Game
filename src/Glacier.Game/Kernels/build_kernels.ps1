param(
    [string]$HipccHost = $env:GLACIER_HIPCC_HOST,
    [string]$ConfigPath = ""
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($HipccHost)) {
    $cfgCandidates = @()
    if (-not [string]::IsNullOrWhiteSpace($ConfigPath)) { $cfgCandidates += $ConfigPath }
    $cfgCandidates += Join-Path $scriptDir "build_kernels.local.json"
    $cfgCandidates += Join-Path $HOME ".glacier\build_kernels.local.json"
    foreach ($cand in $cfgCandidates) {
        if (Test-Path $cand) {
            $cfgObj = Get-Content $cand -Raw | ConvertFrom-Json
            if (-not [string]::IsNullOrWhiteSpace($cfgObj.HipccHost)) {
                $HipccHost = [string]$cfgObj.HipccHost
                break
            }
        }
    }
}
if ([string]::IsNullOrWhiteSpace($HipccHost)) {
    throw "Could not resolve hipcc SSH host. Copy build_kernels.example.json to build_kernels.local.json (gitignored), pass -HipccHost <user@host>, or set GLACIER_HIPCC_HOST."
}
$outDir = Join-Path $scriptDir "Compiled"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$nvccCandidates = @(
    "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.5\bin\nvcc.exe",
    "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.4\bin\nvcc.exe",
    "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\bin\nvcc.exe",
    "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v12.9\bin\nvcc.exe"
)
$nvcc = $nvccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $nvcc) { $nvcc = "nvcc" }

$cl = Get-ChildItem "C:\Program Files\Microsoft Visual Studio" -Recurse -Filter "cl.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match 'Hostx64\\x64\\cl\.exe$' } |
    Sort-Object FullName | Select-Object -First 1 -ExpandProperty FullName

$cuSrc = Join-Path $scriptDir "glacier_game_kernels.cu"
$ptxOut = Join-Path $outDir "glacier_game_kernels.ptx"
$nvccArgs = @("-ptx", "-O3", "--gpu-architecture=compute_75", "-allow-unsupported-compiler")
if ($cl) { $nvccArgs += @("-ccbin", (Split-Path -Parent $cl)) }
$nvccArgs += @("-o", $ptxOut, $cuSrc)
Write-Host "Compiling PTX via $nvcc..."
& $nvcc @nvccArgs
if ($LASTEXITCODE -ne 0) { throw "nvcc failed ($LASTEXITCODE)" }

Write-Host "Compiling COv5 HSACO via hipcc on $HipccHost..."
$remoteDir = "/tmp/glacier_game_kernels_build"
ssh -o BatchMode=yes $HipccHost "mkdir -p $remoteDir"
scp -q "$scriptDir\hip_compat.cuh" "$cuSrc" "${HipccHost}:$remoteDir/"
ssh -o BatchMode=yes $HipccHost "/usr/bin/hipcc --genco -O3 -mcode-object-version=5 -D__HIP_PLATFORM_AMD__ -x hip --offload-arch=gfx1100 --offload-arch=gfx1150 --offload-arch=gfx1200 --offload-arch=gfx1201 --offload-arch=gfx90a --offload-arch=gfx942 --offload-arch=gfx950 $remoteDir/glacier_game_kernels.cu -o $remoteDir/glacier_game_kernels.hsaco"
if ($LASTEXITCODE -ne 0) { throw "hipcc failed ($LASTEXITCODE)" }
scp -q "${HipccHost}:$remoteDir/glacier_game_kernels.hsaco" "$outDir\glacier_game_kernels.hsaco"
ssh -o BatchMode=yes $HipccHost "rm -rf $remoteDir"
