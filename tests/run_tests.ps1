# ============================================================================
# AsanPcNetConfig C# Core Engine Unit Test & Build Verification Runner
# ============================================================================
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification='Test runner reports colored pass/fail summaries.')]
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$projectRoot = Split-Path -Parent $PSScriptRoot
$testCsproj = Join-Path $PSScriptRoot 'AsanPcNetConfig.Tests\AsanPcNetConfig.Tests.csproj'
$buildScript = Join-Path $projectRoot 'scripts\build.ps1'

function Resolve-TestMsBuild {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
        $found = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if ($found -and (Test-Path -LiteralPath $found -PathType Leaf)) { return $found }
    }
    $cmd = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source) { return $cmd.Source }
    $fx64 = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe'
    if (Test-Path -LiteralPath $fx64 -PathType Leaf) { return $fx64 }
    throw 'MSBuild.exe not found.'
}

$msbuild = Resolve-TestMsBuild
$testStage = Join-Path $PSScriptRoot ('AsanPcNetConfig.Tests\obj\test-run-' + [guid]::NewGuid().ToString('N'))
$testOutDir = Join-Path $testStage 'out\'
$sampleEmbedExe = Join-Path $projectRoot 'dist\Asan_PC_NetConfig.test-embedded.exe'

try {
    & $msbuild $testCsproj '/nologo' '/verbosity:minimal' '/t:Rebuild' '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:OutputPath=$testOutDir"
    if ($LASTEXITCODE -ne 0) {
        throw "Test suite compilation failed (ExitCode=$LASTEXITCODE)."
    }

    $testExe = Join-Path $testOutDir 'AsanPcNetConfig.Tests.exe'
    & $testExe
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed (ExitCode=$LASTEXITCODE)."
    }

    # Verify default standalone WinExe build
    & $buildScript
    # Verify -EmbedDb standalone WinExe build using sample tracked fixtures
    & $buildScript -EmbedDb `
        -AssetDbPath (Join-Path $projectRoot 'data\Asan_AssetDB.sample.csv') `
        -SiteConfigPath (Join-Path $projectRoot 'config\site.sample.json') `
        -OutputPath $sampleEmbedExe

    if (-not (Test-Path -LiteralPath $sampleEmbedExe -PathType Leaf)) {
        throw 'Embedded WinExe verification artifact was not created.'
    }

    # Verify manifest resources inside compiled -EmbedDb WinExe
    $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($sampleEmbedExe))
    $resNames = @($asm.GetManifestResourceNames())
    if ($resNames -notcontains 'AsanPcNetConfig.Embedded.site.local.json' -or
        $resNames -notcontains 'AsanPcNetConfig.Embedded.Asan_AssetDB.csv.gz') {
        throw "Embedded manifest resources missing from -EmbedDb WinExe: $($resNames -join ', ')"
    }
    Write-Host "[PASS] Embedded WinExe manifest resources verified ($($resNames -join ', '))" -ForegroundColor Cyan

    # Verify --verify-core and --smoke-exit return 0 with zero console window.
    # If running non-elevated, build an asInvoker copy in $testStage so UAC does not block automated smoke checks.
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    $isElevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $smokeTargetExe = $sampleEmbedExe
    if (-not $isElevated) {
        $smokeOutDir = Join-Path $testStage 'smoke-asinvoker\'
        [void][IO.Directory]::CreateDirectory($smokeOutDir)
        $appCsproj = Join-Path $projectRoot 'src\AsanPcNetConfig\AsanPcNetConfig.csproj'
        & $msbuild $appCsproj '/nologo' '/verbosity:minimal' '/t:Rebuild' '/p:Configuration=Release' '/p:Platform=AnyCPU' '/p:NoWin32Manifest=true' "/p:OutputPath=$smokeOutDir" "/p:BaseIntermediateOutputPath=$($testStage)\smoke-obj\"
        if ($LASTEXITCODE -ne 0) {
            throw "Non-elevated smoke twin compilation failed (ExitCode=$LASTEXITCODE)."
        }
        $smokeTargetExe = Join-Path $smokeOutDir 'AsanPcNetConfig.exe'
    }

    $verifyProc = Start-Process -FilePath $smokeTargetExe -ArgumentList '--verify-core' -Wait -PassThru
    if ($verifyProc.ExitCode -ne 0) {
        throw "WinExe --verify-core returned non-zero exit code: $($verifyProc.ExitCode)"
    }
    $verifyProc.Dispose()
    Write-Host '[PASS] WinExe --verify-core smoke check exited 0' -ForegroundColor Cyan

    $smokeProc = Start-Process -FilePath $smokeTargetExe -ArgumentList '--smoke-exit' -Wait -PassThru
    if ($smokeProc.ExitCode -ne 0) {
        throw "WinExe --smoke-exit returned non-zero exit code: $($smokeProc.ExitCode)"
    }
    $smokeProc.Dispose()
    Write-Host '[PASS] WinExe --smoke-exit GUI smoke check exited 0' -ForegroundColor Cyan

    Write-Host '[ALL CHECKS PASSED] Core unit tests + standalone/EmbedDb WinExe builds succeeded.' -ForegroundColor Green
} finally {
    if (Test-Path -LiteralPath $sampleEmbedExe) {
        Remove-Item -LiteralPath $sampleEmbedExe -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $testStage) {
        Remove-Item -LiteralPath $testStage -Recurse -Force -ErrorAction SilentlyContinue
    }
}
