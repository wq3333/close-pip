[CmdletBinding()]
param(
    [string]$ProxyUrl = 'http://localhost:7890',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src\ClosePip\ClosePip.csproj'
$testsProject = Join-Path $root 'tests\ClosePip.Tests\ClosePip.Tests.csproj'
$dist = Join-Path $root 'dist'
$stage = Join-Path $root '.publish\win-x64'

function Invoke-RestoreWithProxyFallback {
    param([string[]]$Arguments)

    & dotnet restore @Arguments --nologo
    if ($LASTEXITCODE -eq 0) { return }

    if ([string]::IsNullOrWhiteSpace($ProxyUrl)) {
        throw "dotnet restore failed (exit $LASTEXITCODE) and no proxy was provided."
    }

    Write-Host "Restore failed; retrying once through $ProxyUrl ..."
    $oldHttp = $env:HTTP_PROXY
    $oldHttps = $env:HTTPS_PROXY
    try {
        $env:HTTP_PROXY = $ProxyUrl
        $env:HTTPS_PROXY = $ProxyUrl
        & dotnet restore @Arguments --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet restore failed through the proxy (exit $LASTEXITCODE)."
        }
    }
    finally {
        $env:HTTP_PROXY = $oldHttp
        $env:HTTPS_PROXY = $oldHttps
    }
}

Write-Host 'Restoring test project...'
Invoke-RestoreWithProxyFallback -Arguments @($testsProject)

Write-Host 'Restoring self-contained publish runtime...'
Invoke-RestoreWithProxyFallback -Arguments @($project, '-r', 'win-x64', '-p:SelfContained=true')

if (-not $SkipTests) {
    Write-Host 'Running unit tests...'
    & dotnet run --project $testsProject -c Release --no-restore --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed (exit $LASTEXITCODE)."
    }
}

if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}

Write-Host 'Publishing single-file win-x64 executable...'
& dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore --nologo `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $stage
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed (exit $LASTEXITCODE)."
}

$publishedFiles = @(Get-ChildItem -LiteralPath $stage -File)
if ($publishedFiles.Count -ne 1 -or $publishedFiles[0].Name -ne 'ClosePip.exe') {
    $names = ($publishedFiles | Select-Object -ExpandProperty Name) -join ', '
    throw "Publish output must contain only ClosePip.exe, but found: $names"
}

if (Test-Path -LiteralPath $dist) {
    Remove-Item -LiteralPath $dist -Recurse -Force
}
New-Item -ItemType Directory -Path $dist | Out-Null
$finalExe = Join-Path $dist 'ClosePip.exe'
Copy-Item -LiteralPath $publishedFiles[0].FullName -Destination $finalExe

$publishRoot = Join-Path $root '.publish'
if (Test-Path -LiteralPath $publishRoot) {
    Remove-Item -LiteralPath $publishRoot -Recurse -Force
}

$file = Get-Item -LiteralPath $finalExe
$hash = (Get-FileHash -LiteralPath $finalExe -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ''
Write-Host "Built: $finalExe"
Write-Host ("Size: {0:N0} bytes ({1:N1} MiB)" -f $file.Length, ($file.Length / 1MB))
Write-Host "SHA256: $hash"
Write-Host "Files in dist: $((Get-ChildItem -LiteralPath $dist -File | Select-Object -ExpandProperty Name) -join ', ')"
