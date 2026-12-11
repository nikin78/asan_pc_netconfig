# ============================================================================
# Asan_PC_NetConfig Native Single-File WinExe (.NET Framework 4.8) Builder
#
# Usage:
#   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1 -EmbedDb
#   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1 -SiteConfig
# ============================================================================
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification='Build summary messages belong on the host stream.')]
[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$ProjectRoot = '',
    [string]$OutputPath = '',
    [string]$AssetDbPath = '',
    [ValidateNotNullOrEmpty()][byte[]]$AssetDbBytes,
    [switch]$SiteConfig,
    [Parameter(Position = 0)][string]$SiteConfigPath = '',
    [switch]$EmbedDb,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

if ($PSBoundParameters.ContainsKey('AssetDbBytes') -and (-not $EmbedDb -or $AssetDbPath)) {
    throw 'AssetDbBytes requires -EmbedDb and cannot be combined with -AssetDbPath.'
}

if ([string]::IsNullOrWhiteSpace($ProjectRoot)) {
    $ProjectRoot = Split-Path -Parent $PSScriptRoot
}

$csprojPath = Join-Path $ProjectRoot 'src\AsanPcNetConfig\AsanPcNetConfig.csproj'
$dataCsv = if ($AssetDbPath) { $AssetDbPath } else { Join-Path $ProjectRoot 'data\Asan_AssetDB.csv' }
$versionPath = Join-Path $ProjectRoot 'VERSION'

if (-not (Test-Path -LiteralPath $csprojPath -PathType Leaf)) {
    throw "C# project file not found: $csprojPath"
}
if (-not [IO.File]::Exists($versionPath)) {
    throw "Required VERSION file not found: $versionPath"
}

$versionRaw = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($versionPath))
if ($versionRaw -cnotmatch '\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\r?\n)?\z') {
    throw 'VERSION must contain an ASCII SemVer version.'
}

$cleanVersion = $versionRaw.Trim()
$appVersion = 'v' + $cleanVersion
$numericCore = ($cleanVersion -split '[-+]')[0]
$assemblyFourPart = "$numericCore.0"

$defaultOutput = [string]::IsNullOrWhiteSpace($OutputPath)
if ($defaultOutput) {
    $OutputPath = Join-Path $ProjectRoot ("dist\Asan_PC_NetConfig_$appVersion.exe")
}
$OutputPath = [IO.Path]::GetFullPath($OutputPath)

function Test-BuildIPv4 {
    param([string]$Address)
    if ([string]::IsNullOrWhiteSpace($Address)) { return $false }
    $trimmed = $Address.Trim()
    if ($trimmed -eq '0.0.0.0' -or $trimmed -notmatch '^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$') { return $false }
    foreach ($octet in @($matches[1], $matches[2], $matches[3], $matches[4])) {
        $num = [int]$octet
        if ($num -lt 0 -or $num -gt 255) { return $false }
    }
    return $true
}

function ConvertTo-ValidatedSiteConfigJson {
    param([string]$Path)
    $utf8Strict = New-Object System.Text.UTF8Encoding -ArgumentList $false, $true
    $rawJson = [IO.File]::ReadAllText($Path, $utf8Strict)
    $parsed = $rawJson | ConvertFrom-Json
    if (-not $parsed) {
        throw "Site config JSON is empty or invalid: $Path"
    }

    $aliases = [ordered]@{
        ASAN_DNS_PRIMARY       = @('ASAN_DNS_PRIMARY', 'DnsPrimary')
        ASAN_DNS_SECONDARY     = @('ASAN_DNS_SECONDARY', 'DnsSecondary')
        ASAN_WIFI_SSID         = @('ASAN_WIFI_SSID', 'WifiSsid', 'TargetWifiSSID')
        ASAN_BACKUP_SERVER     = @('ASAN_BACKUP_SERVER', 'BackupServer', 'BackupServerIp')
        ASAN_SUPPORT_EXTENSION = @('ASAN_SUPPORT_EXTENSION', 'SupportExtension', 'SupportExt')
    }

    $clean = [ordered]@{}
    foreach ($key in $aliases.Keys) {
        $val = ''
        foreach ($candidateName in $aliases[$key]) {
            $prop = $parsed.PSObject.Properties[$candidateName]
            if ($prop -and $null -ne $prop.Value) {
                $trimmed = ([string]$prop.Value).Trim()
                if ($trimmed) {
                    $val = $trimmed
                    break
                }
            }
        }

        $valid = switch ($key) {
            'ASAN_DNS_PRIMARY'       { Test-BuildIPv4 -Address $val }
            'ASAN_DNS_SECONDARY'     { Test-BuildIPv4 -Address $val }
            'ASAN_BACKUP_SERVER'     { Test-BuildIPv4 -Address $val }
            'ASAN_WIFI_SSID'         { $val -match '\A[^"\p{Cc}]+\z' }
            'ASAN_SUPPORT_EXTENSION' { $val -match '\A[0-9]{1,8}\z' }
        }
        if (-not $valid) {
            throw "Invalid or missing site config field '$key' in: $Path"
        }
        $clean[$key] = $val
    }

    return ($clean | ConvertTo-Json -Compress)
}

function Resolve-BuildTool {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
        $vsMsbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if ($vsMsbuild -and (Test-Path -LiteralPath $vsMsbuild -PathType Leaf)) {
            return [PSCustomObject]@{ Kind = 'MSBuild'; Path = $vsMsbuild }
        }
    }

    $cmdMsbuild = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($cmdMsbuild -and $cmdMsbuild.Source -and (Test-Path -LiteralPath $cmdMsbuild.Source -PathType Leaf)) {
        return [PSCustomObject]@{ Kind = 'MSBuild'; Path = $cmdMsbuild.Source }
    }

    $fx64Msbuild = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe'
    if (Test-Path -LiteralPath $fx64Msbuild -PathType Leaf) {
        return [PSCustomObject]@{ Kind = 'MSBuild'; Path = $fx64Msbuild }
    }

    $dotnetCmd = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($dotnetCmd -and $dotnetCmd.Source -and (Test-Path -LiteralPath $dotnetCmd.Source -PathType Leaf)) {
        return [PSCustomObject]@{ Kind = 'DotNet'; Path = $dotnetCmd.Source }
    }

    $fx64Csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (Test-Path -LiteralPath $fx64Csc -PathType Leaf) {
        return [PSCustomObject]@{ Kind = 'Csc'; Path = $fx64Csc }
    }

    throw 'No .NET 4.8 build toolchain found (MSBuild.exe, dotnet.exe, or Framework64 csc.exe).'
}

$projectDir = Split-Path -Parent $csprojPath
$stagingParent = [IO.Path]::GetFullPath((Join-Path $projectDir 'obj'))
$stagingRoot = [IO.Path]::GetFullPath((Join-Path $stagingParent ('build-stage-' + [guid]::NewGuid().ToString('N'))))
$buildOutDir = Join-Path $stagingRoot 'out'
[void][IO.Directory]::CreateDirectory($buildOutDir)

$siteConfigFile = ''
$embedSiteTempPath = ''
$embedDbGzTempPath = ''
$dbRecordCount = 0
$dbGzBytesLen = 0

try {
    $utf8NoBom = New-Object System.Text.UTF8Encoding -ArgumentList $false

    $generatedVersionPath = Join-Path $stagingRoot 'VersionInfo.g.cs'
    $versionCs = @(
        'using System.Reflection;'
        ("[assembly: AssemblyVersion(`"{0}`")]" -f $assemblyFourPart)
        ("[assembly: AssemblyFileVersion(`"{0}`")]" -f $assemblyFourPart)
        ("[assembly: AssemblyInformationalVersion(`"{0}`")]" -f $appVersion)
    ) -join "`r`n"
    [IO.File]::WriteAllText($generatedVersionPath, ($versionCs + "`r`n"), $utf8NoBom)

    if ($SiteConfig -or $EmbedDb -or $PSBoundParameters.ContainsKey('SiteConfigPath')) {
        $siteConfigFile = if ($PSBoundParameters.ContainsKey('SiteConfigPath') -and $SiteConfigPath) {
            $SiteConfigPath
        } else {
            Join-Path $ProjectRoot 'config\site.local.json'
        }
        if (-not (Test-Path -LiteralPath $siteConfigFile -PathType Leaf)) {
            throw "Site configuration file not found. Set up config\site.local.json or pass -SiteConfigPath: $siteConfigFile"
        }
        $siteConfigFile = (Get-Item -LiteralPath $siteConfigFile).FullName
        $compactSiteJson = ConvertTo-ValidatedSiteConfigJson -Path $siteConfigFile
        $embedSiteTempPath = Join-Path $stagingRoot 'site.local.json'
        [IO.File]::WriteAllText($embedSiteTempPath, $compactSiteJson, $utf8NoBom)
    }

    if ($EmbedDb) {
        if (-not $AssetDbBytes -and -not (Test-Path -LiteralPath $dataCsv -PathType Leaf)) {
            throw "-EmbedDb specified, but DB file was not found: $dataCsv"
        }

        Add-Type -AssemblyName Microsoft.VisualBasic
        $csvStream = if ($AssetDbBytes) {
            [IO.MemoryStream]::new($AssetDbBytes, $false)
        } else {
            [IO.File]::OpenRead($dataCsv)
        }
        $ms = New-Object System.IO.MemoryStream
        try {
            if ($csvStream.ReadByte() -ne 0xEF -or $csvStream.ReadByte() -ne 0xBB -or $csvStream.ReadByte() -ne 0xBF) {
                $csvStream.Position = 0
            }
            $utf8Strict = New-Object System.Text.UTF8Encoding -ArgumentList $false, $true
            $csv = New-Object Microsoft.VisualBasic.FileIO.TextFieldParser -ArgumentList $csvStream, $utf8Strict, $false, $true
            try {
                $csv.SetDelimiters(',')
                $expected = 'OldID,NewID,ReissuedFlag,WorkType,Shift,Dept,Location,DB_IP'
                $header = $csv.ReadFields()
                if ($header.Count -ne 8 -or ($header -join ',') -cne $expected) {
                    throw 'Embedded DB must use the canonical 8-column asset CSV header.'
                }
                while (-not $csv.EndOfData) {
                    $fields = $csv.ReadFields()
                    if ($fields.Count -ne 8 -or [string]::IsNullOrWhiteSpace($fields[0])) {
                        throw 'Embedded DB contains a row with an invalid column count or missing OldID.'
                    }
                    $dbRecordCount++
                }
                if ($dbRecordCount -le 0) {
                    throw 'Embedded DB contains no records.'
                }
            } catch [Microsoft.VisualBasic.FileIO.MalformedLineException] {
                throw ('Embedded DB CSV has invalid quoting on line {0}.' -f $csv.ErrorLineNumber)
            } catch [Text.DecoderFallbackException] {
                throw 'Embedded DB CSV must use UTF-8 encoding.'
            } finally {
                $csv.Dispose()
            }

            $csvStream.Position = 0
            $gz = New-Object System.IO.Compression.GZipStream -ArgumentList $ms, ([IO.Compression.CompressionLevel]::Optimal), $true
            try {
                $csvStream.CopyTo($gz)
            } finally {
                $gz.Dispose()
            }
            $gzBytes = $ms.ToArray()
            $dbGzBytesLen = $gzBytes.Length
            $embedDbGzTempPath = Join-Path $stagingRoot 'Asan_AssetDB.csv.gz'
            [IO.File]::WriteAllBytes($embedDbGzTempPath, $gzBytes)
        } finally {
            $csvStream.Dispose()
            $ms.Dispose()
        }
    }

    $tool = Resolve-BuildTool
    $outTrailing = $buildOutDir.TrimEnd('\') + '\'

    if ($tool.Kind -eq 'MSBuild') {
        $msbuildArgs = @(
            $csprojPath
            '/nologo'
            '/verbosity:minimal'
            '/t:Rebuild'
            "/p:Configuration=$Configuration"
            '/p:Platform=AnyCPU'
            "/p:OutputPath=$outTrailing"
            "/p:BaseIntermediateOutputPath=$($stagingRoot.TrimEnd('\'))\obj\"
            "/p:GeneratedVersionFile=$generatedVersionPath"
        )
        if ($embedDbGzTempPath) {
            $msbuildArgs += "/p:EmbedAssetDbGzPath=$embedDbGzTempPath"
        }
        if ($embedSiteTempPath) {
            $msbuildArgs += "/p:EmbedSiteConfigPath=$embedSiteTempPath"
        }

        & $tool.Path @msbuildArgs
        if ($LASTEXITCODE -ne 0) {
            throw "MSBuild compilation failed with exit code $LASTEXITCODE."
        }
    } elseif ($tool.Kind -eq 'DotNet') {
        $dotnetArgs = @(
            'build'
            $csprojPath
            '--nologo'
            '-c'
            $Configuration
            "-p:OutputPath=$outTrailing"
            "-p:GeneratedVersionFile=$generatedVersionPath"
        )
        if ($embedDbGzTempPath) {
            $dotnetArgs += "-p:EmbedAssetDbGzPath=$embedDbGzTempPath"
        }
        if ($embedSiteTempPath) {
            $dotnetArgs += "-p:EmbedSiteConfigPath=$embedSiteTempPath"
        }

        & $tool.Path @dotnetArgs
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build failed with exit code $LASTEXITCODE."
        }
    } else {
        $builtExe = Join-Path $buildOutDir 'AsanPcNetConfig.exe'
        $manifestPath = Join-Path $projectDir 'app.manifest'
        $csFiles = @(Get-ChildItem -LiteralPath $projectDir -Filter '*.cs' -Recurse -File |
            Where-Object {
                $_.FullName -notmatch '\\(bin|obj)\\'
            } | Select-Object -ExpandProperty FullName)
        $csFiles += $generatedVersionPath

        $cscArgs = @(
            '/nologo'
            '/target:winexe'
            '/platform:anycpu'
            '/define:GENERATED_VERSION'
            '/optimize+'
            '/warnaserror+'
            "/win32manifest:$manifestPath"
            "/out:$builtExe"
            '/r:System.dll'
            '/r:System.Core.dll'
            '/r:System.Drawing.dll'
            '/r:System.IO.Compression.dll'
            '/r:System.IO.Compression.FileSystem.dll'
            '/r:System.Management.dll'
            '/r:System.Runtime.Serialization.dll'
            '/r:System.Web.Extensions.dll'
            '/r:System.Windows.Forms.dll'
            '/r:System.Xml.dll'
        )
        if ($embedDbGzTempPath) {
            $cscArgs += "/resource:$embedDbGzTempPath,AsanPcNetConfig.Embedded.Asan_AssetDB.csv.gz"
        }
        if ($embedSiteTempPath) {
            $cscArgs += "/resource:$embedSiteTempPath,AsanPcNetConfig.Embedded.site.local.json"
        }
        $cscArgs += $csFiles

        & $tool.Path @cscArgs
        if ($LASTEXITCODE -ne 0) {
            throw "csc.exe compilation failed with exit code $LASTEXITCODE."
        }
    }

    $compiledExe = Join-Path $buildOutDir 'AsanPcNetConfig.exe'
    if (-not (Test-Path -LiteralPath $compiledExe -PathType Leaf)) {
        throw "Compiled executable was not produced: $compiledExe"
    }

    $extraDlls = @(Get-ChildItem -LiteralPath $buildOutDir -Filter '*.dll' -File -ErrorAction SilentlyContinue)
    if ($extraDlls.Count -gt 0) {
        $dllNames = ($extraDlls | Select-Object -ExpandProperty Name) -join ', '
        throw "Single-file WinExe constraint violated: external runtime DLL(s) detected in build output: $dllNames"
    }

    # Read only the DOS and PE header fields needed to verify WINDOWS_GUI (2).
    $pe = [IO.BinaryReader]::new([IO.File]::OpenRead($compiledExe))
    try {
        if ($pe.BaseStream.Length -lt 64 -or $pe.ReadUInt16() -ne 0x5A4D) {
            throw 'Post-build check failed: Output file has no valid DOS header.'
        }
        $pe.BaseStream.Position = 0x3C
        $peOffset = $pe.ReadUInt32()
        if ($peOffset -lt 64 -or ($peOffset + 94) -gt $pe.BaseStream.Length) {
            throw 'Post-build check failed: Invalid PE header offset.'
        }
        $pe.BaseStream.Position = $peOffset
        if ($pe.ReadUInt32() -ne 0x00004550) {
            throw 'Post-build check failed: Missing PE signature.'
        }
        $pe.BaseStream.Position = $peOffset + 92
        $subsystem = $pe.ReadUInt16()
    } finally {
        $pe.Dispose()
    }
    if ($subsystem -ne 2) {
        throw "Post-build check failed: Expected WinExe GUI subsystem (2), got $subsystem."
    }

    $outDir = Split-Path -Parent $OutputPath
    if ($outDir -and -not (Test-Path -LiteralPath $outDir)) {
        New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    }

    [IO.File]::Copy($compiledExe, $OutputPath, $true)
    $writtenLength = (Get-Item -LiteralPath $OutputPath).Length

    if ($defaultOutput) {
        $checksumPath = Join-Path $outDir 'SHA256SUMS.txt'
        $hash = (Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $checksumLine = '{0}  {1}' -f $hash, (Split-Path -Leaf $OutputPath)
        [IO.File]::WriteAllText($checksumPath, ($checksumLine + "`r`n"), [Text.Encoding]::ASCII)
    }

    Write-Host ''
    Write-Host "  [BUILD OK] Asan_PC_NetConfig $appVersion single-file WinExe built and verified." -ForegroundColor Green
    Write-Host "   * Toolchain       : $($tool.Kind) ($($tool.Path))" -ForegroundColor Gray
    Write-Host "   * Version         : $appVersion ($assemblyFourPart)" -ForegroundColor White
    Write-Host "   * Output File     : $OutputPath" -ForegroundColor White
    Write-Host "   * File Size       : $([Math]::Round($writtenLength / 1KB, 1)) KB ($writtenLength bytes)" -ForegroundColor Cyan
    Write-Host '   * Runtime DLLs    : 0 (Standalone .NET Framework 4.8 WinExe)' -ForegroundColor Green
    if ($siteConfigFile) {
        Write-Host "   * Site Config     : Embedded 5 validated settings ($(Split-Path -Leaf $siteConfigFile))" -ForegroundColor Yellow
    } else {
        Write-Host '   * Site Config     : Not embedded (Runtime env / site.local.json mode)' -ForegroundColor DarkGray
    }
    if ($EmbedDb) {
        Write-Host "   * Embedded DB     : $dbRecordCount records, $dbGzBytesLen GZip bytes" -ForegroundColor Yellow
    } else {
        Write-Host '   * Embedded DB     : Not embedded (External CSV mode; pass -EmbedDb to embed)' -ForegroundColor DarkGray
    }
    Write-Host ''
} finally {
    if ($stagingRoot.StartsWith($stagingParent + '\', [StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $stagingRoot)) {
        try {
            Remove-Item -LiteralPath $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue
        } catch {
            Write-Verbose $_.Exception.Message
        }
    }
}
