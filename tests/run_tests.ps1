# C# unit tests and standalone WinExe integration checks.
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification='Test runner reports colored pass/fail summaries.')]
[CmdletBinding()]
param([string]$EmbeddedExecutable = '')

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

function Invoke-SmokeProcess {
    param(
        [string]$Executable,
        [string]$Arguments,
        [string]$TempRoot,
        [switch]$WaitForGui
    )

    $startInfo = New-Object Diagnostics.ProcessStartInfo
    $startInfo.FileName = $Executable
    $startInfo.Arguments = $Arguments
    $startInfo.WorkingDirectory = Split-Path -Parent $Executable
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.EnvironmentVariables['TEMP'] = $TempRoot
    $startInfo.EnvironmentVariables['TMP'] = $TempRoot
    # Use the exact release binary with the runner's existing token and no UAC dialog.
    $startInfo.EnvironmentVariables['__COMPAT_LAYER'] = 'RunAsInvoker'

    $started = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        if ($WaitForGui) {
            $ready = $process.StandardOutput.ReadLineAsync()
            if (-not $ready.Wait(10000) -or $ready.Result -cne 'GUI_READY') {
                throw 'WinExe did not report the first GUI paint.'
            }
            $guiMilliseconds = $started.ElapsedMilliseconds
        }
        if (-not $process.WaitForExit(10000)) {
            throw "WinExe $Arguments timed out."
        }
        if ($process.ExitCode -ne 0) {
            throw "WinExe $Arguments returned non-zero exit code: $($process.ExitCode)."
        }
        if ($WaitForGui) { return $guiMilliseconds }
    } finally {
        if (-not $process.HasExited) {
            $process.Kill()
            [void]$process.WaitForExit(5000)
        }
        $process.Dispose()
    }
}

function Test-ReadOnlyGuiStartup {
    param([string]$Executable)

    $tempRoot = Join-Path $testStage 'temp'
    $launchFolder = Join-Path $tempRoot 'launch'
    [void][IO.Directory]::CreateDirectory($launchFolder)
    $copyPath = Join-Path $launchFolder '아산 PC 넷컨피그 (테스트).exe'
    Copy-Item -LiteralPath $Executable -Destination $copyPath
    $copy = Get-Item -LiteralPath $copyPath
    $copy.IsReadOnly = $true
    $hash = (Get-FileHash -LiteralPath $copyPath).Hash

    $watcher = New-Object IO.FileSystemWatcher($launchFolder)
    $watcher.IncludeSubdirectories = $true
    $watcher.NotifyFilter = 'FileName, DirectoryName, LastWrite, Size, Attributes, CreationTime'
    $signals = @('Created', 'Changed', 'Deleted', 'Renamed', 'Error')
    $watchId = [guid]::NewGuid().ToString('N')
    try {
        foreach ($signal in $signals) {
            Register-ObjectEvent -InputObject $watcher -EventName $signal -SourceIdentifier "$watchId.$signal" | Out-Null
        }
        $watcher.EnableRaisingEvents = $true
        Invoke-SmokeProcess -Executable $copyPath -Arguments '--verify-core' -TempRoot $tempRoot
        $guiMilliseconds = Invoke-SmokeProcess -Executable $copyPath -Arguments '--smoke-exit' -TempRoot $tempRoot -WaitForGui

        # Allow queued filesystem notifications to arrive after the process exits.
        Start-Sleep -Milliseconds 250
        foreach ($signal in $signals) {
            if (Get-Event -SourceIdentifier "$watchId.$signal" -ErrorAction SilentlyContinue) {
                throw "Execution folder emitted an unexpected filesystem event: $signal."
            }
        }
        $copy.Refresh()
        if (-not $copy.IsReadOnly -or
            @(Get-ChildItem -LiteralPath $launchFolder -Force).Count -ne 1 -or
            $hash -ne (Get-FileHash -LiteralPath $copyPath).Hash) {
            throw 'Execution folder was modified during the read-only WinExe smoke test.'
        }

        Write-Host "[PASS] WinExe --verify-core exited 0; --smoke-exit first GUI paint ${guiMilliseconds} ms, exit 0, Unicode read-only path, zero writes" -ForegroundColor Cyan
    } finally {
        $watcher.Dispose()
        foreach ($signal in $signals) {
            Unregister-Event -SourceIdentifier "$watchId.$signal" -ErrorAction SilentlyContinue
            Remove-Event -SourceIdentifier "$watchId.$signal" -ErrorAction SilentlyContinue
        }
        $copy.IsReadOnly = $false
    }
}

$msbuild = Resolve-TestMsBuild
$testStageParent = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'AsanPcNetConfig.Tests\obj'))
$testStage = [IO.Path]::GetFullPath((Join-Path $testStageParent ('test-run-' + [guid]::NewGuid().ToString('N'))))
$testOutDir = Join-Path $testStage 'out\'
$standaloneExe = Join-Path $testStage 'Asan_PC_NetConfig.test-standalone.exe'
$sampleEmbedExe = Join-Path $testStage 'Asan_PC_NetConfig.test-embedded.exe'
$version = (Get-Content -LiteralPath (Join-Path $projectRoot 'VERSION') -Raw).Trim()

try {
    & $msbuild $testCsproj '/nologo' '/verbosity:minimal' '/t:Rebuild' '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:OutputPath=$testOutDir"
    if ($LASTEXITCODE -ne 0) {
        throw "Test suite compilation failed (ExitCode=$LASTEXITCODE)."
    }

    $testExe = Join-Path $testOutDir 'AsanPcNetConfig.Tests.exe'
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed (ExitCode=$LASTEXITCODE)." }

    & $buildScript -OutputPath $standaloneExe
    & $buildScript -EmbedDb `
        -AssetDbPath (Join-Path $projectRoot 'data\Asan_AssetDB.sample.csv') `
        -SiteConfigPath (Join-Path $projectRoot 'config\site.sample.json') `
        -OutputPath $sampleEmbedExe

    & $testExe --verify-build $standaloneExe $version external
    if ($LASTEXITCODE -ne 0) { throw 'Standalone build verification failed.' }
    & $testExe --verify-build $sampleEmbedExe $version embedded
    if ($LASTEXITCODE -ne 0) { throw 'Sample embedded build verification failed.' }

    $smokeTargetExe = $sampleEmbedExe
    if ($EmbeddedExecutable) {
        $smokeTargetExe = (Resolve-Path -LiteralPath $EmbeddedExecutable).Path
        & $testExe --verify-build $smokeTargetExe $version embedded
        if ($LASTEXITCODE -ne 0) { throw 'Release embedded build verification failed.' }
    }
    Test-ReadOnlyGuiStartup -Executable $smokeTargetExe
    Write-Host '[ALL CHECKS PASSED] Core unit tests + standalone/EmbedDb WinExe builds succeeded.' -ForegroundColor Green
} finally {
    if ($testStage.StartsWith($testStageParent + '\', [StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $testStage)) {
        Remove-Item -LiteralPath $testStage -Recurse -Force -ErrorAction SilentlyContinue
    }
}
