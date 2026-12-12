#Requires -Version 7.0
<#
.SYNOPSIS
    Benchmarks .NET JIT/runtime settings on real Imperator: Rome -> CK3 conversions.

.DESCRIPTION
    Runs whole conversions with different DOTNET_* runtime settings and, optionally,
    compares a normal single-file publish with a ReadyToRun publish.

    By default the script builds a Release copy of the converter with an asInvoker
    manifest into an ignored TestResults folder, so it can run from a non-elevated
    shell. The production Release build keeps its requireAdministrator manifest.
    Pass -UseReleaseBuild from an elevated shell to benchmark that build instead.

    Results (raw runs, logs, summaries) are written under TestResults/jit-benchmark.

.PARAMETER Mode
    Preflight - verify one small and one medium save and sanity-check one knob.
    Screen    - 3 saves x all runtime variants x 2 reps; ranks variants.
    Full      - stratified saves x finalist variants x 3 reps.
    Publish   - compares published single-file default vs ReadyToRun.

.PARAMETER SaveFiles
    Optional explicit save paths (absolute or relative to the repository root).
    When omitted, the mode selects saves automatically.

.PARAMETER MaxSaveMB
    Excludes saves larger than this from automatic selection. Default 120 MB.
    Set 0 for no limit.

.EXAMPLE
    ./tools/jit-benchmark.ps1 -Mode Preflight

.EXAMPLE
    ./tools/jit-benchmark.ps1 -Mode Screen -Reps 2

.EXAMPLE
    ./tools/jit-benchmark.ps1 -Mode Full -Reps 3 -Variants baseline,pgo_off,quickjit_off

.EXAMPLE
    ./tools/jit-benchmark.ps1 -Mode Publish -WinnerVariant pgo_off

.NOTES
    Whole conversion is output-heavy: on the development machine a 4 MB save produced
    ~210 MB / ~2,400 files, mostly coat-of-arms images. Disabling TieredPGO, QuickJit,
    or tiered compilation made conversions 19-41% slower across 4-103 MB saves; the
    save-parse stage barely changed, while the output stage regressed. Keep the default
    runtime settings. A single-file ReadyToRun publish was ~26-30% faster than a
    non-R2R single-file publish, so the Windows publish profile enables ReadyToRun.
#>
[CmdletBinding()]
param(
    [ValidateSet('Preflight', 'Screen', 'Full', 'Publish')]
    [string]$Mode = 'Preflight',

    [string]$ResultRoot = 'TestResults/jit-benchmark',

    [string[]]$SaveFiles = @(),

    [int]$SaveCount = 8,

    [int]$Reps = 0,

    [int]$SmallSaveReps = 0,

    [string[]]$Variants = @(),

    [string]$WinnerVariant = '',

    [string]$PhaseLabel = '',

    [double]$MaxSaveMB = 120,

    [switch]$UseReleaseBuild,

    [switch]$SkipBuild,

    [switch]$NoPriorityBoost
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:RepoRoot = Split-Path -Parent $PSScriptRoot
$script:ResultRoot = if ([IO.Path]::IsPathRooted($ResultRoot)) { $ResultRoot } else { Join-Path $script:RepoRoot $ResultRoot }
$script:SavesRoot = Join-Path $script:RepoRoot 'Saves'
$script:Utf8NoBom = [Text.UTF8Encoding]::new($false)
$script:AllRuns = [Collections.Generic.List[object]]::new()
$script:OriginalConfigs = @{}
$script:IsAdmin = ([Security.Principal.WindowsPrincipal]::new(
    [Security.Principal.WindowsIdentity]::GetCurrent()
)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

$script:KnownKnobs = @(
    'DOTNET_TieredCompilation',
    'DOTNET_TieredPGO',
    'DOTNET_TC_QuickJit',
    'DOTNET_TC_QuickJitForLoops',
    'DOTNET_ReadyToRun',
    'COMPlus_TieredCompilation',
    'COMPlus_TieredPGO',
    'COMPlus_TC_QuickJit',
    'COMPlus_TC_QuickJitForLoops',
    'COMPlus_ReadyToRun'
)
$script:EnvSnapshot = @{}
foreach ($knob in $script:KnownKnobs) {
    $script:EnvSnapshot[$knob] = [Environment]::GetEnvironmentVariable($knob, 'Process')
}

$script:VariantDefinitions = [ordered]@{
    baseline           = [pscustomobject]@{ Name = 'baseline'; Label = 'default'; Env = @{} }
    pgo_off            = [pscustomobject]@{ Name = 'pgo_off'; Label = 'TieredPGO=0'; Env = @{ DOTNET_TieredPGO = '0' } }
    quickjit_off       = [pscustomobject]@{ Name = 'quickjit_off'; Label = 'QuickJit=0'; Env = @{ DOTNET_TC_QuickJit = '0' } }
    tiering_off        = [pscustomobject]@{ Name = 'tiering_off'; Label = 'TieredCompilation=0'; Env = @{ DOTNET_TieredCompilation = '0' } }
    pgo_quickjit_off   = [pscustomobject]@{ Name = 'pgo_quickjit_off'; Label = 'TieredPGO=0 + QuickJit=0'; Env = @{ DOTNET_TieredPGO = '0'; DOTNET_TC_QuickJit = '0' } }
}

#region Logging and small helpers

function Write-Section([string]$Text) {
    Write-Host ''
    Write-Host "=== $Text ===" -ForegroundColor Cyan
}

function Write-Info([string]$Text) {
    Write-Host $Text
}

function Write-Warn([string]$Text) {
    Write-Host $Text -ForegroundColor Yellow
}

function Ensure-Directory([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) {
        New-Item -ItemType Directory -Force -Path $Path | Out-Null
    }
}

function Get-Median {
    param([double[]]$Values)
    if ($null -eq $Values -or $Values.Count -eq 0) { return $null }
    $sorted = @($Values | Sort-Object)
    $mid = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 0) {
        return ($sorted[$mid - 1] + $sorted[$mid]) / 2.0
    }
    return $sorted[$mid]
}

function Get-GeometricMean {
    param([double[]]$Values)
    $positive = @($Values | Where-Object { $_ -gt 0 })
    if ($positive.Count -eq 0) { return $null }
    $sumLogs = 0.0
    foreach ($v in $positive) { $sumLogs += [Math]::Log($v) }
    return [Math]::Exp($sumLogs / $positive.Count)
}

function Get-SaveKey {
    param([IO.FileInfo]$Save)
    return ($Save.FullName.Substring($script:SavesRoot.Length + 1) -replace '\\', '/')
}

function Write-JsonFile {
    param(
        [Parameter(Mandatory)] $Value,
        [Parameter(Mandatory)][string]$Path
    )
    $json = $Value | ConvertTo-Json -Depth 10
    [IO.File]::WriteAllText($Path, $json, $script:Utf8NoBom)
}

#endregion

#region Build and publish

function New-AsInvokerManifest {
    $manifestPath = Join-Path $script:ResultRoot 'asInvoker.manifest'
    Ensure-Directory $script:ResultRoot
    $manifest = @'
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2">
    <security>
      <requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
        <requestedExecutionLevel level="asInvoker" uiAccess="false" />
      </requestedPrivileges>
    </security>
  </trustInfo>
</assembly>
'@
    [IO.File]::WriteAllText($manifestPath, $manifest, $script:Utf8NoBom)
    return $manifestPath
}

function Install-BenchmarkSourcePatch {
    # CK3 1.21 writes `disable_regnal_numbers = never`. The converter supports
    # CK3 <= 1.20, where this value does not occur. Patch it only while the
    # benchmark build/publish is running, then restore the original file.
    $titlePath = Join-Path $script:RepoRoot 'ImperatorToCK3/CK3/Titles/Title.cs'
    $originalLine = 'parser.RegisterKeyword("disable_regnal_numbers", reader => DisableRegnalNumbers = reader.GetBool());'
    $patchedLine = 'parser.RegisterKeyword("disable_regnal_numbers", reader => { var value = reader.GetString(); DisableRegnalNumbers = value == "yes" ? true : value == "no" ? false : null; }); // benchmark patch: CK3 1.21 writes "never"'

    $text = [IO.File]::ReadAllText($titlePath)
    if ($text.Contains('// benchmark patch: CK3 1.21 writes "never"')) {
        $script:SourcePatchInstalled = $false
        return
    }
    if (-not $text.Contains($originalLine)) {
        throw "Could not find the disable_regnal_numbers parser line in $titlePath; update the benchmark source patch."
    }

    $backupDir = Join-Path $script:ResultRoot 'source-backup'
    Ensure-Directory $backupDir
    $backupPath = Join-Path $backupDir 'Title.cs.original'
    [IO.File]::WriteAllText($backupPath, $text, $script:Utf8NoBom)
    $script:SourcePatchBackupPath = $backupPath
    $script:SourcePatchPath = $titlePath
    [IO.File]::WriteAllText($titlePath, $text.Replace($originalLine, $patchedLine), $script:Utf8NoBom)
    $script:SourcePatchInstalled = $true
    Write-Warn 'Applied benchmark-only CK3 1.21 source patch (disable_regnal_numbers); it will be restored automatically.'
}

function Uninstall-BenchmarkSourcePatch {
    if (-not $script:SourcePatchInstalled) { return }
    if ($script:SourcePatchBackupPath -and (Test-Path -LiteralPath $script:SourcePatchBackupPath)) {
        $original = [IO.File]::ReadAllText($script:SourcePatchBackupPath)
        [IO.File]::WriteAllText($script:SourcePatchPath, $original, $script:Utf8NoBom)
        Remove-Item -LiteralPath $script:SourcePatchBackupPath -Force
        Write-Info 'Restored the original Title.cs after the benchmark build.'
    }
    $script:SourcePatchInstalled = $false
}

function Assert-ConverterLayout {
    param([Parameter(Mandatory)][string]$ConverterDir)
    $required = @(
        'ImperatorToCK3Converter.exe',
        'configurables/version.txt',
        'blankMod/output',
        'Resources/rakaly'
    )
    foreach ($relative in $required) {
        $path = Join-Path $ConverterDir $relative
        if (-not (Test-Path -LiteralPath $path)) {
            throw "Converter layout is incomplete: missing $path"
        }
    }
}

function Update-BenchmarkVersionFile {
    param([Parameter(Mandatory)][string]$ConverterDir)
    $versionPath = Join-Path $ConverterDir 'configurables/version.txt'
    $text = [IO.File]::ReadAllText($versionPath)
    $updated = [regex]::Replace($text, '(?m)^\s*maxTarget\s*=.*$', 'maxTarget = "1.99"')
    if ($updated -ne $text) {
        [IO.File]::WriteAllText($versionPath, $updated, $script:Utf8NoBom)
        Write-Warn "Patched benchmark-only version cap: $versionPath -> maxTarget 1.99"
    }
}

function Build-AsInvokerConverter {
    $buildDir = Join-Path $script:ResultRoot 'build'
    if (-not $SkipBuild) {
        Write-Section 'Building asInvoker Release converter'
        if (Test-Path -LiteralPath $buildDir) {
            Remove-Item -LiteralPath $buildDir -Recurse -Force
        }
        Ensure-Directory $buildDir
        $manifestPath = New-AsInvokerManifest
        $project = Join-Path $script:RepoRoot 'ImperatorToCK3/ImperatorToCK3.csproj'
        $outPath = $buildDir -replace '\\', '/'
        $buildLogPath = Join-Path $script:ResultRoot 'build.log'
        & dotnet build $project -c Release `
            -p:ApplicationManifest="$manifestPath" `
            -p:OutputPath="$outPath/" `
            -v:m *> $buildLogPath
        if ($LASTEXITCODE -ne 0) {
            Get-Content -LiteralPath $buildLogPath -Tail 60 | Write-Host
            throw "dotnet build failed with exit code $LASTEXITCODE; see $buildLogPath"
        }
        Write-Info "Build log: $buildLogPath"
    }
    Assert-ConverterLayout $buildDir
    Update-BenchmarkVersionFile $buildDir
    return $buildDir
}

function Publish-Converter {
    param(
        [Parameter(Mandatory)][string]$OutputDirectory,
        [switch]$ReadyToRun
    )
    Write-Section ("Publishing converter ({0})" -f ($(if ($ReadyToRun) { 'ReadyToRun' } else { 'default' })))
    if (Test-Path -LiteralPath $OutputDirectory) {
        Remove-Item -LiteralPath $OutputDirectory -Recurse -Force
    }
    Ensure-Directory $OutputDirectory
    $manifestPath = New-AsInvokerManifest
    $project = Join-Path $script:RepoRoot 'ImperatorToCK3/ImperatorToCK3.csproj'
    $logPath = Join-Path $script:ResultRoot ("publish-{0}.log" -f ($(if ($ReadyToRun) { 'r2r' } else { 'default' })))
    $arguments = @(
        'publish', $project,
        '-p:PublishProfile=win-x64',
        '-c', 'Release',
        "-p:ApplicationManifest=$manifestPath",
        '--output', $OutputDirectory,
        '-v:n'
    )
    if ($ReadyToRun) {
        $arguments += '-p:PublishReadyToRun=true'
    } else {
        # The publish profiles default to ReadyToRun; force it off for the A/B baseline.
        $arguments += '-p:PublishReadyToRun=false'
    }
    & dotnet @arguments *> $logPath
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE; see $logPath"
    }
    Assert-ConverterLayout $OutputDirectory
    Update-BenchmarkVersionFile $OutputDirectory
    $publishLog = Get-Content -LiteralPath $logPath -Raw
    $r2rObserved = $publishLog -match 'Crossgen2|crossgen2|Crossgen|crossgen'
    return [pscustomobject]@{
        Directory = $OutputDirectory
        LogPath = $logPath
        ReadyToRunRequested = [bool]$ReadyToRun
        ReadyToRunObserved = [bool]$r2rObserved
        ExeBytes = (Get-Item -LiteralPath (Join-Path $OutputDirectory 'ImperatorToCK3Converter.exe')).Length
    }
}

#endregion

#region Saves and configuration

function Get-SaveCandidates {
    if (-not (Test-Path -LiteralPath $script:SavesRoot)) {
        throw "Saves directory not found: $($script:SavesRoot)"
    }
    $maxBytes = if ($MaxSaveMB -gt 0) { [long]($MaxSaveMB * 1MB) } else { [long]::MaxValue }
    $items = Get-ChildItem -LiteralPath $script:SavesRoot -File -Recurse -Filter *.rome |
        Where-Object {
            $_.Length -ge 65536 -and
            $_.Name -ne '.rome' -and
            $_.Name -notlike 'melted_save*' -and
            $_.Length -le $maxBytes
        } |
        Sort-Object Length
    if ($items.Count -eq 0) {
        throw "No usable .rome saves found under $($script:SavesRoot) (MaxSaveMB=$MaxSaveMB)."
    }
    return @($items)
}

function Resolve-SaveInputs {
    param([string[]]$Inputs)
    $resolved = foreach ($inputPath in $Inputs) {
        $path = if ([IO.Path]::IsPathRooted($inputPath)) { $inputPath } else { Join-Path $script:RepoRoot $inputPath }
        $item = Get-Item -LiteralPath $path -ErrorAction Stop
        if ($item.Length -lt 65536) {
            throw "Save is too small to convert: $path"
        }
        $item
    }
    return @($resolved)
}

function Select-ScreenSaves {
    param([object[]]$Candidates)
    if ($Candidates.Count -lt 3) {
        throw "Need at least 3 candidate saves for screening."
    }
    $middle = [int][Math]::Floor(($Candidates.Count - 1) / 2)
    return @($Candidates[0], $Candidates[$middle], $Candidates[$Candidates.Count - 1])
}

function Select-StratifiedSaves {
    param(
        [object[]]$Candidates,
        [int]$Count
    )
    if ($Candidates.Count -le $Count) {
        return @($Candidates)
    }
    $indices = [Collections.Generic.List[int]]::new()
    for ($i = 0; $i -lt $Count; $i++) {
        $ratio = if ($Count -eq 1) { 0 } else { $i / ($Count - 1.0) }
        $index = [int][Math]::Round(($Candidates.Count - 1) * $ratio)
        if (-not $indices.Contains($index)) {
            $indices.Add($index)
        }
    }
    $selected = @($indices | ForEach-Object { $Candidates[$_] })

    # Keep at least one Invictus save when it is within the size cap.
    $hasInvictus = $selected | Where-Object { $_.Name -match 'invictus' }
    if (-not $hasInvictus) {
        $invictus = $Candidates | Where-Object { $_.Name -match 'invictus' } | Sort-Object Length -Descending | Select-Object -First 1
        if ($null -ne $invictus -and $selected.Count -ge 3) {
            $replaceIndex = $selected.Count - 2
            if ($selected[$replaceIndex].FullName -ne $invictus.FullName) {
                Write-Info ("Adding Invictus save to matrix: {0} ({1:N1} MB)" -f $invictus.Name, ($invictus.Length / 1MB))
                $selected[$replaceIndex] = $invictus
            }
        }
    }
    return @($selected | Sort-Object Length)
}

function Get-GamePathsFromTemplate {
    $result = [ordered]@{
        ImperatorDirectory    = 'C:/Program Files (x86)/Steam/steamapps/common/ImperatorRome'
        ImperatorDocDirectory = 'C:/Users/Seweryn/OneDrive/Dokumenty/Paradox Interactive/Imperator'
        CK3directory          = 'C:/Program Files (x86)/Steam/steamapps/common/Crusader Kings III'
    }
    $templatePath = Join-Path $script:RepoRoot 'Release/ImperatorToCK3/configuration.txt'
    if (Test-Path -LiteralPath $templatePath) {
        $text = [IO.File]::ReadAllText($templatePath)
        foreach ($key in @($result.Keys)) {
            $match = [regex]::Match($text, ('(?m)^\s*' + [regex]::Escape($key) + '\s*=\s*"([^"]+)"'))
            if ($match.Success) {
                $result[$key] = $match.Groups[1].Value
            }
        }
    }
    return $result
}

function New-BenchmarkConfiguration {
    param([Parameter(Mandatory)][string]$ConverterDir)
    $gamePaths = Get-GamePathsFromTemplate
    foreach ($key in $gamePaths.Keys) {
        $value = $gamePaths[$key]
        if (-not [IO.Directory]::Exists($value)) {
            throw "Configured path for $key does not exist: $value"
        }
    }

    $modsPath = Join-Path $script:ResultRoot 'ck3mods/Paradox Interactive/Crusader Kings III/mod'
    Ensure-Directory $modsPath
    $modsPathConfig = $modsPath -replace '\\', '/'

    $configPath = Join-Path $ConverterDir 'configuration.txt'
    if (-not $script:OriginalConfigs.ContainsKey($ConverterDir)) {
        $script:OriginalConfigs[$ConverterDir] = [pscustomobject]@{
            Path = $configPath
            Exists = Test-Path -LiteralPath $configPath
            Text = if (Test-Path -LiteralPath $configPath) { [IO.File]::ReadAllText($configPath) } else { $null }
        }
    }

    $content = @(
        ('ImperatorDirectory = "{0}"' -f $gamePaths.ImperatorDirectory)
        ('ImperatorDocDirectory = "{0}"' -f $gamePaths.ImperatorDocDirectory)
        ('CK3directory = "{0}"' -f $gamePaths.CK3directory)
        ('targetGameModPath = "{0}"' -f $modsPathConfig)
        'SaveGame = ""'
        'SkipDynamicCoAExtraction = yes'
        'output_name = "jit_benchmark"'
    ) -join "`r`n"
    [IO.File]::WriteAllText($configPath, $content + "`r`n", $script:Utf8NoBom)
    return $configPath
}

function Set-ConfigSaveGame {
    param(
        [Parameter(Mandatory)][string]$ConfigPath,
        [Parameter(Mandatory)][string]$SavePath
    )
    $text = [IO.File]::ReadAllText($ConfigPath)
    $savePathConfig = $SavePath -replace '\\', '/'
    $updated = [regex]::Replace(
        $text,
        '(?m)^\s*SaveGame\s*=.*$',
        ('SaveGame = "' + $savePathConfig.Replace('$', '$$') + '"'),
        1
    )
    if ($updated -eq $text -and -not $text.Contains($savePathConfig)) {
        throw "Failed to update SaveGame in $ConfigPath"
    }
    [IO.File]::WriteAllText($ConfigPath, $updated, $script:Utf8NoBom)
}

function Restore-OriginalConfigurations {
    foreach ($entry in $script:OriginalConfigs.Values) {
        try {
            if ($entry.Exists) {
                [IO.File]::WriteAllText($entry.Path, $entry.Text, $script:Utf8NoBom)
            } elseif (Test-Path -LiteralPath $entry.Path) {
                Remove-Item -LiteralPath $entry.Path -Force
            }
        } catch {
            Write-Warn "Failed to restore $($entry.Path): $($_.Exception.Message)"
        }
    }
    $script:OriginalConfigs = @{}
}

#endregion

#region Run execution

function Set-VariantEnvironment {
    param([hashtable]$Environment)
    foreach ($knob in $script:KnownKnobs) {
        [Environment]::SetEnvironmentVariable($knob, $null, 'Process')
    }
    foreach ($key in $Environment.Keys) {
        [Environment]::SetEnvironmentVariable($key, [string]$Environment[$key], 'Process')
    }
}

function Restore-EnvironmentSnapshot {
    foreach ($knob in $script:KnownKnobs) {
        [Environment]::SetEnvironmentVariable($knob, $script:EnvSnapshot[$knob], 'Process')
    }
}

function Get-StageTimings {
    param([string]$LogPath)
    if (-not (Test-Path -LiteralPath $LogPath)) { return $null }
    $markers = [ordered]@{
        verify = 'Verifying Imperator save...'
        parse = 'Importing regular Imperator save.'
        parseDebug = 'Importing debug_mode Imperator save.'
        buildWorld = '*** Building World ***'
        ck3 = '*** Hello CK3'
        blankMod = 'Copying blankMod files to output...'
        complete = '* Conversion complete! *'
    }
    $found = @{}
    $lines = Get-Content -LiteralPath $LogPath -ErrorAction SilentlyContinue
    foreach ($line in $lines) {
        $clean = $line -replace "`e\[[0-9;]*m", ''
        $match = [regex]::Match($clean, '^(?<ts>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})')
        if (-not $match.Success) { continue }
        $timestamp = [DateTime]::ParseExact($match.Groups['ts'].Value, 'yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
        foreach ($key in $markers.Keys) {
            if (-not $found.ContainsKey($key) -and $clean.Contains($markers[$key], [StringComparison]::Ordinal)) {
                $found[$key] = $timestamp
            }
        }
    }
    if ($found.Count -eq 0) { return $null }
    $parseKey = if ($found.ContainsKey('parse')) { 'parse' } elseif ($found.ContainsKey('parseDebug')) { 'parseDebug' } else { $null }
    $result = [ordered]@{}
    if ($found.ContainsKey('verify') -and $parseKey) {
        $result.saveVerifySeconds = ($found[$parseKey] - $found['verify']).TotalSeconds
    }
    if ($parseKey -and $found.ContainsKey('buildWorld')) {
        $result.saveParseAndMeltSeconds = ($found['buildWorld'] - $found[$parseKey]).TotalSeconds
    }
    if ($found.ContainsKey('buildWorld') -and $found.ContainsKey('ck3')) {
        $result.worldLinkSeconds = ($found['ck3'] - $found['buildWorld']).TotalSeconds
    }
    if ($found.ContainsKey('ck3') -and $found.ContainsKey('blankMod')) {
        $result.ck3BuildSeconds = ($found['blankMod'] - $found['ck3']).TotalSeconds
    }
    if ($found.ContainsKey('blankMod') -and $found.ContainsKey('complete')) {
        $result.outputSeconds = ($found['complete'] - $found['blankMod']).TotalSeconds
    }
    return [pscustomobject]$result
}

function Invoke-ConverterRun {
    param(
        [Parameter(Mandatory)] $Save,
        [Parameter(Mandatory)][string]$SaveKey,
        [Parameter(Mandatory)] $Variant,
        [Parameter(Mandatory)][int]$Rep,
        [Parameter(Mandatory)][string]$Phase,
        [Parameter(Mandatory)][string]$LogDir,
        [switch]$IsWarmup,
        [switch]$IsDriftCheck
    )

    $converterDir = $Variant.ConverterDir
    $exe = Join-Path $converterDir 'ImperatorToCK3Converter.exe'
    $configPath = Join-Path $converterDir 'configuration.txt'
    Set-ConfigSaveGame -ConfigPath $configPath -SavePath $Save.FullName

    $conversionLog = Join-Path $converterDir 'conversion.log'
    if (Test-Path -LiteralPath $conversionLog) {
        Remove-Item -LiteralPath $conversionLog -Force -ErrorAction SilentlyContinue
    }

    Ensure-Directory $LogDir
    $suffix = if ($IsWarmup) { 'warmup' } elseif ($IsDriftCheck) { 'drift' } else { "r$Rep" }
    $baseName = '{0}__{1}__{2}' -f (($SaveKey -replace '[^A-Za-z0-9._-]', '_')), $Variant.Name, $suffix
    $stdoutPath = Join-Path $LogDir "$baseName.out.log"
    $stderrPath = Join-Path $LogDir "$baseName.err.log"

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $process = $null
    $exitCode = -1
    $peakWorkingSet = 0
    $durationSeconds = $null
    $cpuSeconds = $null
    $launchError = $null

    try {
        Set-VariantEnvironment -Environment $Variant.Env
        $process = Start-Process -FilePath $exe `
            -WorkingDirectory $converterDir `
            -NoNewWindow `
            -PassThru `
            -RedirectStandardOutput $stdoutPath `
            -RedirectStandardError $stderrPath
        if (-not $NoPriorityBoost) {
            try { $process.PriorityClass = [Diagnostics.ProcessPriorityClass]::High } catch { }
        }
        while (-not $process.HasExited) {
            try {
                if ($process.WorkingSet64 -gt $peakWorkingSet) {
                    $peakWorkingSet = $process.WorkingSet64
                }
            } catch { }
            Start-Sleep -Milliseconds 150
        }
        $sw.Stop()
        $process.WaitForExit()
        $exitCode = $process.ExitCode
        try {
            $durationSeconds = ($process.ExitTime - $process.StartTime).TotalSeconds
        } catch {
            $durationSeconds = $sw.Elapsed.TotalSeconds
        }
        try {
            if ($process.PeakWorkingSet64 -gt $peakWorkingSet) {
                $peakWorkingSet = $process.PeakWorkingSet64
            }
        } catch { }
        try {
            $process.Refresh()
            $cpuSeconds = $process.TotalProcessorTime.TotalSeconds
        } catch { }
    } catch {
        $sw.Stop()
        $launchError = $_.Exception.Message
        $durationSeconds = $sw.Elapsed.TotalSeconds
    } finally {
        Restore-EnvironmentSnapshot
    }

    $stdout = if (Test-Path -LiteralPath $stdoutPath) { Get-Content -LiteralPath $stdoutPath -Raw -ErrorAction SilentlyContinue } else { '' }
    $stderr = if (Test-Path -LiteralPath $stderrPath) { Get-Content -LiteralPath $stderrPath -Raw -ErrorAction SilentlyContinue } else { '' }
    $completed = $stdout -and $stdout.Contains('Conversion complete!', [StringComparison]::Ordinal)

    $outputDir = Join-Path $converterDir 'output/jit_benchmark'
    $outputFiles = 0
    $outputBytes = 0L
    $markersOk = $false
    if (Test-Path -LiteralPath $outputDir) {
        $outputItems = @(Get-ChildItem -LiteralPath $outputDir -Recurse -File -ErrorAction SilentlyContinue)
        $outputFiles = $outputItems.Count
        $outputBytes = ($outputItems | Measure-Object -Property Length -Sum).Sum
        $markersOk = (Test-Path -LiteralPath (Join-Path $outputDir 'descriptor.mod')) -and
                     (Test-Path -LiteralPath (Join-Path $outputDir 'common/landed_titles')) -and
                     (Test-Path -LiteralPath (Join-Path $outputDir 'history/characters')) -and
                     (Test-Path -LiteralPath (Join-Path $outputDir 'localization'))
    }

    $passed = ($null -eq $launchError) -and ($exitCode -eq 0) -and $completed -and $markersOk
    $errorSnippet = ''
    if (-not $passed) {
        $combined = (($stdout + "`n" + $stderr).Trim())
        if ($launchError) {
            $errorSnippet = "Launch error: $launchError"
        } elseif ($combined.Length -gt 0) {
            $errorSnippet = $combined.Substring(0, [Math]::Min(1200, $combined.Length))
        } else {
            $errorSnippet = "exit=$exitCode completed=$completed markers=$markersOk"
        }
    }

    $stage = Get-StageTimings -LogPath $stdoutPath
    $record = [pscustomobject]@{
        Phase = $Phase
        SaveKey = $SaveKey
        SaveFile = $Save.Name
        SaveRelativePath = $Save.FullName.Substring($script:RepoRoot.Length + 1)
        SaveBytes = $Save.Length
        SaveMB = [Math]::Round($Save.Length / 1MB, 2)
        Variant = $Variant.Name
        VariantLabel = $Variant.Label
        BuildKind = $Variant.BuildKind
        Rep = $Rep
        IsWarmup = [bool]$IsWarmup
        IsDriftCheck = [bool]$IsDriftCheck
        Passed = $passed
        ExitCode = $exitCode
        DurationSeconds = if ($null -ne $durationSeconds) { [Math]::Round([double]$durationSeconds, 3) } else { $null }
        CpuSeconds = if ($null -ne $cpuSeconds) { [Math]::Round([double]$cpuSeconds, 3) } else { $null }
        CpuRatio = if ($null -ne $cpuSeconds -and $durationSeconds -gt 0) { [Math]::Round([double]$cpuSeconds / [double]$durationSeconds, 3) } else { $null }
        PeakWorkingSetMB = [Math]::Round($peakWorkingSet / 1MB, 1)
        OutputFiles = $outputFiles
        OutputMB = [Math]::Round($outputBytes / 1MB, 2)
        Stage = $stage
        StdOutLog = $stdoutPath
        StdErrLog = $stderrPath
        ErrorSnippet = $errorSnippet
        Timestamp = (Get-Date).ToString('o')
    }
    return $record
}

function Save-RunRecords {
    param([Parameter(Mandatory)][string]$Phase)
    Ensure-Directory $script:ResultRoot
    $path = Join-Path $script:ResultRoot "runs-$Phase.json"
    Write-JsonFile -Value @($script:AllRuns) -Path $path
}

function Add-RunRecord {
    param(
        [Parameter(Mandatory)] $Record,
        [Parameter(Mandatory)][string]$Phase
    )
    $script:AllRuns.Add($Record)
    Save-RunRecords -Phase $Phase
}

#endregion

#region Matrix execution

function Verify-SaveWithWarmup {
    param(
        [Parameter(Mandatory)] $Save,
        [Parameter(Mandatory)] $Variant,
        [Parameter(Mandatory)][string]$Phase,
        [Parameter(Mandatory)][string]$LogDir
    )
    $saveKey = Get-SaveKey $Save
    $record = Invoke-ConverterRun `
        -Save $Save `
        -SaveKey $saveKey `
        -Variant $Variant `
        -Rep 0 `
        -Phase $Phase `
        -LogDir $LogDir `
        -IsWarmup
    Add-RunRecord -Record $record -Phase $Phase
    if ($record.Passed) {
        Write-Info ("  warmup PASS {0} ({1:N1} MB) in {2:N1}s ({3} files)" -f $saveKey, $record.SaveMB, $record.DurationSeconds, $record.OutputFiles)
    } else {
        Write-Warn ("  warmup FAIL {0}: {1}" -f $saveKey, ($record.ErrorSnippet -split "`n")[0])
    }
    return $record
}

function Resolve-UsableSaves {
    param(
        [object[]]$DesiredSaves,
        [object[]]$CandidatePool,
        [Parameter(Mandatory)] $WarmupVariant,
        [Parameter(Mandatory)][string]$Phase,
        [Parameter(Mandatory)][string]$LogDir
    )
    $used = [Collections.Generic.HashSet[string]]::new()
    $verified = [Collections.Generic.Dictionary[string, object]]::new()
    $result = [Collections.Generic.List[object]]::new()

    foreach ($desired in $DesiredSaves) {
        $desiredIndex = -1
        for ($i = 0; $i -lt $CandidatePool.Count; $i++) {
            if ([string]::Equals($CandidatePool[$i].FullName, $desired.FullName, [StringComparison]::OrdinalIgnoreCase)) {
                $desiredIndex = $i
                break
            }
        }
        if ($desiredIndex -lt 0) {
            # Explicit save outside the candidate pool (for example, above MaxSaveMB):
            # verify it directly rather than substituting a different save.
            if (-not $verified.ContainsKey($desired.FullName)) {
                $record = Verify-SaveWithWarmup -Save $desired -Variant $WarmupVariant -Phase $Phase -LogDir $LogDir
                $verified[$desired.FullName] = $record.Passed
            }
            if ($verified[$desired.FullName]) {
                $result.Add($desired)
                $used.Add($desired.FullName) | Out-Null
            } else {
                Write-Warn "Explicit save failed warmup and will be skipped: $($desired.FullName)"
            }
            continue
        }
        $candidate = $null
        for ($distance = 0; $distance -lt $CandidatePool.Count; $distance++) {
            foreach ($offset in @($distance, -$distance)) {
                if ($distance -eq 0 -and $offset -lt 0) { continue }
                $index = $desiredIndex + $offset
                if ($index -lt 0 -or $index -ge $CandidatePool.Count) { continue }
                $probe = $CandidatePool[$index]
                if ($used.Contains($probe.FullName)) { continue }
                if (-not $verified.ContainsKey($probe.FullName)) {
                    $record = Verify-SaveWithWarmup -Save $probe -Variant $WarmupVariant -Phase $Phase -LogDir $LogDir
                    $verified[$probe.FullName] = $record.Passed
                }
                if ($verified[$probe.FullName]) {
                    $candidate = $probe
                    break
                }
                $used.Add($probe.FullName) | Out-Null
            }
            if ($null -ne $candidate) { break }
        }
        if ($null -eq $candidate) {
            Write-Warn "Could not find a usable save near $($desired.Name); skipping this slot."
            continue
        }
        $used.Add($candidate.FullName) | Out-Null
        $result.Add($candidate)
    }
    return @($result)
}

function Invoke-Matrix {
    param(
        [Parameter(Mandatory)][object[]]$Saves,
        [Parameter(Mandatory)][object[]]$Variants,
        [Parameter(Mandatory)][int]$DefaultReps,
        [Parameter(Mandatory)][string]$Phase,
        [int]$SmallSaveRepsEffective = 0,
        [string]$ReferenceVariantName = 'baseline',
        [switch]$WarmupAlreadyDone
    )
    $logDir = Join-Path $script:ResultRoot "logs/$Phase"
    Ensure-Directory $logDir
    $baseline = $Variants | Where-Object { $_.Name -eq $ReferenceVariantName } | Select-Object -First 1
    if ($null -eq $baseline) {
        throw "Variant list must contain the reference variant '$ReferenceVariantName'."
    }

    for ($saveIndex = 0; $saveIndex -lt $Saves.Count; $saveIndex++) {
        $save = $Saves[$saveIndex]
        $saveKey = Get-SaveKey $save
        $effectiveReps = $DefaultReps
        if ($SmallSaveRepsEffective -gt 0 -and $save.Length -lt 15MB) {
            $effectiveReps = [Math]::Max($DefaultReps, $SmallSaveRepsEffective)
        }
        Write-Section ("{0}: {1} ({2:N1} MB, {3} reps)" -f $Phase, $saveKey, ($save.Length / 1MB), $effectiveReps)

        if (-not $WarmupAlreadyDone) {
            $warmup = Verify-SaveWithWarmup -Save $save -Variant $baseline -Phase $Phase -LogDir $logDir
            if (-not $warmup.Passed) {
                Write-Warn "Skipping $saveKey because the warmup failed."
                continue
            }
        }

        for ($rep = 1; $rep -le $effectiveReps; $rep++) {
            $offset = ($saveIndex + $rep) % $Variants.Count
            $order = @(
                for ($i = 0; $i -lt $Variants.Count; $i++) {
                    $Variants[($offset + $i) % $Variants.Count]
                }
            )
            foreach ($variant in $order) {
                $record = Invoke-ConverterRun `
                    -Save $save `
                    -SaveKey $saveKey `
                    -Variant $variant `
                    -Rep $rep `
                    -Phase $Phase `
                    -LogDir $logDir
                Add-RunRecord -Record $record -Phase $Phase
                $status = if ($record.Passed) { 'PASS' } else { 'FAIL' }
                $color = if ($record.Passed) { 'Green' } else { 'Red' }
                Write-Host ("  rep {0} {1,-18} {2} {3,8:N2}s" -f $rep, $variant.Name, $status, $record.DurationSeconds) -ForegroundColor $color
                if (-not $record.Passed) {
                    Write-Warn ("    {0}" -f ($record.ErrorSnippet -split "`n")[0])
                }
            }
        }
    }

    # Drift check on the smallest and largest save.
    if ($Saves.Count -gt 0) {
        foreach ($save in @($Saves[0], $Saves[$Saves.Count - 1]) | Select-Object -Unique) {
            $record = Invoke-ConverterRun `
                -Save $save `
                -SaveKey (Get-SaveKey $save) `
                -Variant $baseline `
                -Rep 99 `
                -Phase $Phase `
                -LogDir $logDir `
                -IsDriftCheck
            Add-RunRecord -Record $record -Phase $Phase
            if ($record.Passed) {
                Write-Info ("  drift check {0}: {1:N2}s" -f $record.SaveKey, $record.DurationSeconds)
            } else {
                Write-Warn ("  drift check FAIL {0}" -f $record.SaveKey)
            }
        }
    }
}

#endregion

#region Summaries

function Get-RunGroups {
    param(
        [Parameter(Mandatory)][string]$Phase,
        [switch]$IncludeDrift
    )
    $records = $script:AllRuns | Where-Object {
        $_.Phase -eq $Phase -and $_.Passed -and -not $_.IsWarmup -and ($IncludeDrift -or -not $_.IsDriftCheck)
    }
    return @($records)
}

function New-PhaseSummary {
    param(
        [Parameter(Mandatory)][string]$Phase,
        [string]$BaselineVariant = 'baseline'
    )
    $records = @(Get-RunGroups -Phase $Phase)
    if ($records.Count -eq 0) {
        Write-Warn "No successful runs found for phase $Phase."
        return $null
    }

    $saves = @($records | Group-Object SaveKey | ForEach-Object { $_.Group[0] } | Sort-Object SaveBytes)
    $variants = @($records | Select-Object -ExpandProperty Variant -Unique)
    $rows = [Collections.Generic.List[object]]::new()

    foreach ($save in $saves) {
        foreach ($variant in $variants) {
            $matching = @($records | Where-Object { $_.SaveKey -eq $save.SaveKey -and $_.Variant -eq $variant })
            if ($matching.Count -eq 0) { continue }
            $values = [double[]]@($matching | ForEach-Object { [double]$_.DurationSeconds })
            $median = Get-Median $values
            $rows.Add([pscustomobject]@{
                Phase = $Phase
                SaveKey = $save.SaveKey
                SaveMB = $save.SaveMB
                Variant = $variant
                N = $values.Count
                MedianSeconds = [Math]::Round($median, 3)
                MinSeconds = [Math]::Round(($values | Measure-Object -Minimum).Minimum, 3)
                MaxSeconds = [Math]::Round(($values | Measure-Object -Maximum).Maximum, 3)
            })
        }
    }

    $aggregate = [Collections.Generic.List[object]]::new()
    foreach ($variant in $variants) {
        $ratios = [Collections.Generic.List[double]]::new()
        $totalVariant = 0.0
        $totalBaseline = 0.0
        $wins = 0
        $losses = 0
        $ties = 0
        foreach ($save in $saves) {
            $baseRow = $rows | Where-Object { $_.SaveKey -eq $save.SaveKey -and $_.Variant -eq $BaselineVariant } | Select-Object -First 1
            $row = $rows | Where-Object { $_.SaveKey -eq $save.SaveKey -and $_.Variant -eq $variant } | Select-Object -First 1
            if ($null -eq $baseRow -or $null -eq $row -or $baseRow.MedianSeconds -le 0) { continue }
            $ratio = $row.MedianSeconds / $baseRow.MedianSeconds
            $ratios.Add($ratio)
            $totalVariant += $row.MedianSeconds
            $totalBaseline += $baseRow.MedianSeconds
            if ($ratio -lt 0.99) { $wins++ } elseif ($ratio -gt 1.01) { $losses++ } else { $ties++ }
        }
        if ($ratios.Count -eq 0) { continue }
        $geomean = Get-GeometricMean $ratios.ToArray()
        $aggregate.Add([pscustomobject]@{
            Phase = $Phase
            Variant = $variant
            Saves = $ratios.Count
            GeomeanRatio = [Math]::Round($geomean, 4)
            GeomeanDeltaPercent = [Math]::Round(($geomean - 1.0) * 100.0, 2)
            TotalTimeRatio = if ($totalBaseline -gt 0) { [Math]::Round($totalVariant / $totalBaseline, 4) } else { $null }
            TotalTimeDeltaPercent = if ($totalBaseline -gt 0) { [Math]::Round((($totalVariant / $totalBaseline) - 1.0) * 100.0, 2) } else { $null }
            Wins = $wins
            Losses = $losses
            Ties = $ties
        })
    }

    $drift = @()
    $driftRecords = @($script:AllRuns | Where-Object { $_.Phase -eq $Phase -and $_.Passed -and $_.IsDriftCheck })
    foreach ($driftRecord in $driftRecords) {
        $baseRow = $rows | Where-Object { $_.SaveKey -eq $driftRecord.SaveKey -and $_.Variant -eq $BaselineVariant } | Select-Object -First 1
        if ($null -ne $baseRow -and $baseRow.MedianSeconds -gt 0) {
            $drift += [pscustomobject]@{
                SaveKey = $driftRecord.SaveKey
                BaselineMedianSeconds = $baseRow.MedianSeconds
                DriftCheckSeconds = $driftRecord.DurationSeconds
                DriftPercent = [Math]::Round((($driftRecord.DurationSeconds / $baseRow.MedianSeconds) - 1.0) * 100.0, 2)
            }
        }
    }

    $summary = [pscustomobject]@{
        Phase = $Phase
        GeneratedAt = (Get-Date).ToString('o')
        BaselineVariant = $BaselineVariant
        Rows = $rows
        Aggregate = $aggregate
        DriftChecks = $drift
    }
    Ensure-Directory $script:ResultRoot
    Write-JsonFile -Value $summary -Path (Join-Path $script:ResultRoot "summary-$Phase.json")
    $csvPath = Join-Path $script:ResultRoot "summary-$Phase.csv"
    $rows | Export-Csv -LiteralPath $csvPath -Encoding utf8NoBOM

    Write-Section "Summary: $Phase"
    Write-Host ("{0,-30} {1,8} {2,-18} {3,10} {4,10}" -f 'Save', 'MB', 'Variant', 'Median(s)', 'Delta%')
    foreach ($save in $saves) {
        $baseRow = $rows | Where-Object { $_.SaveKey -eq $save.SaveKey -and $_.Variant -eq $BaselineVariant } | Select-Object -First 1
        foreach ($variant in $variants) {
            $row = $rows | Where-Object { $_.SaveKey -eq $save.SaveKey -and $_.Variant -eq $variant } | Select-Object -First 1
            if ($null -eq $row) { continue }
            $delta = if ($null -ne $baseRow -and $baseRow.MedianSeconds -gt 0) {
                [Math]::Round((($row.MedianSeconds / $baseRow.MedianSeconds) - 1.0) * 100.0, 2)
            } else { $null }
            Write-Host ("{0,-30} {1,8:N1} {2,-18} {3,10:N2} {4,10}" -f $save.SaveKey, $save.SaveMB, $variant, $row.MedianSeconds, $delta)
        }
    }
    Write-Host ''
    Write-Host 'Aggregate:'
    $aggregate | Format-Table -AutoSize | Out-String -Width 240 | Write-Host
    if ($drift.Count -gt 0) {
        Write-Host 'Drift checks:'
        $drift | Format-Table -AutoSize | Out-String -Width 240 | Write-Host
    }
    return $summary
}

function Get-BestVariantsFromSummary {
    param(
        [Parameter(Mandatory)] $Summary,
        [int]$Top = 2,
        [string]$BaselineVariant = 'baseline'
    )
    $candidates = @($Summary.Aggregate |
        Where-Object { $_.Variant -ne $BaselineVariant } |
        Sort-Object GeomeanRatio |
        Select-Object -First $Top)
    return @($candidates | ForEach-Object { $_.Variant })
}

#endregion

#region Variant selection

function Get-PrimaryVariants {
    param(
        [Parameter(Mandatory)][string]$ConverterDir,
        [Parameter(Mandatory)][string[]]$Names
    )
    $result = [Collections.Generic.List[object]]::new()
    foreach ($name in $Names) {
        if (-not $script:VariantDefinitions.Contains($name)) {
            throw "Unknown variant '$name'. Known: $($script:VariantDefinitions.Keys -join ', ')"
        }
        $definition = $script:VariantDefinitions[$name]
        $result.Add([pscustomobject]@{
            Name = $definition.Name
            Label = $definition.Label
            Env = $definition.Env
            ConverterDir = $ConverterDir
            BuildKind = 'build'
        })
    }
    if (-not ($result | Where-Object { $_.Name -eq 'baseline' })) {
        throw "The variant list must include 'baseline'."
    }
    return @($result)
}

function Get-PublishedVariants {
    param(
        [Parameter(Mandatory)][string]$DefaultDir,
        [Parameter(Mandatory)][string]$R2rDir,
        [Parameter(Mandatory)][string]$WinnerName,
        [Parameter(Mandatory)][hashtable]$WinnerEnv
    )
    $result = [Collections.Generic.List[object]]::new()
    $result.Add([pscustomobject]@{
        Name = 'published_default'; Label = 'published default'; Env = @{}; ConverterDir = $DefaultDir; BuildKind = 'publish-default'
    })
    $result.Add([pscustomobject]@{
        Name = 'published_r2r'; Label = 'published ReadyToRun'; Env = @{}; ConverterDir = $R2rDir; BuildKind = 'publish-r2r'
    })
    if ($WinnerName -and $WinnerName -ne 'baseline') {
        $result.Add([pscustomobject]@{
            Name = 'published_default_winner'; Label = "published default + $WinnerName"; Env = $WinnerEnv; ConverterDir = $DefaultDir; BuildKind = 'publish-default'
        })
        $result.Add([pscustomobject]@{
            Name = 'published_r2r_winner'; Label = "published R2R + $WinnerName"; Env = $WinnerEnv; ConverterDir = $R2rDir; BuildKind = 'publish-r2r'
        })
    }
    return @($result)
}

#endregion

#region Modes

function Invoke-Preflight {
    $converterDir = Build-AsInvokerConverter
    New-BenchmarkConfiguration -ConverterDir $converterDir | Out-Null
    $candidates = @(Get-SaveCandidates)

    if ($SaveFiles.Count -gt 0) {
        $saves = @(Resolve-SaveInputs -Inputs $SaveFiles)
    } else {
        $small = $candidates[0]
        $medium = $candidates | Where-Object { $_.Length -ge 30MB } | Select-Object -First 1
        if ($null -eq $medium) {
            $medium = $candidates[[int][Math]::Floor(($candidates.Count - 1) / 2)]
        }
        $saves = @(@($small, $medium) | Select-Object -Unique)
    }

    $variants = Get-PrimaryVariants -ConverterDir $converterDir -Names @('baseline', 'tiering_off')
    $logDir = Join-Path $script:ResultRoot 'logs/Preflight'
    Ensure-Directory $logDir

    $warmups = @{}
    foreach ($save in $saves) {
        $saveKey = Get-SaveKey $save
        Write-Section "Preflight: $saveKey ($([Math]::Round($save.Length / 1MB, 1)) MB)"
        $warmup = Invoke-ConverterRun -Save $save -SaveKey $saveKey -Variant $variants[0] -Rep 0 -Phase 'Preflight' -LogDir $logDir -IsWarmup
        Add-RunRecord -Record $warmup -Phase 'Preflight'
        $warmups[$save.FullName] = $warmup.Passed
        if (-not $warmup.Passed) {
            Write-Warn "Warmup failed: $($warmup.ErrorSnippet)"
            continue
        }
        Write-Info ("  baseline warmup: {0:N2}s, {1} output files, {2} MB" -f $warmup.DurationSeconds, $warmup.OutputFiles, $warmup.OutputMB)
        foreach ($variant in $variants) {
            $record = Invoke-ConverterRun -Save $save -SaveKey $saveKey -Variant $variant -Rep 1 -Phase 'Preflight' -LogDir $logDir
            Add-RunRecord -Record $record -Phase 'Preflight'
            $status = if ($record.Passed) { 'PASS' } else { 'FAIL' }
            Write-Host ("  {0,-14} {1} {2:N2}s" -f $variant.Name, $status, $record.DurationSeconds)
            if (-not $record.Passed) { Write-Warn "    $($record.ErrorSnippet)" }
        }
    }

    $summary = New-PhaseSummary -Phase 'Preflight'
    if ($null -eq $summary) { throw "Preflight produced no successful runs." }

    $failed = @($script:AllRuns | Where-Object { $_.Phase -eq 'Preflight' -and -not $_.Passed -and -not $_.IsWarmup })
    if ($failed.Count -gt 0) {
        Write-Warn "Preflight had $($failed.Count) failed run(s); inspect the logs before running the matrix."
    }

    # Compare baseline and tiering_off on the largest successfully warmed save.
    $largest = $saves | Sort-Object Length -Descending | Select-Object -First 1
    $baselineRun = $script:AllRuns | Where-Object { $_.Phase -eq 'Preflight' -and $_.SaveKey -eq (Get-SaveKey $largest) -and $_.Variant -eq 'baseline' -and -not $_.IsWarmup } | Select-Object -First 1
    $tieringRun = $script:AllRuns | Where-Object { $_.Phase -eq 'Preflight' -and $_.SaveKey -eq (Get-SaveKey $largest) -and $_.Variant -eq 'tiering_off' -and -not $_.IsWarmup } | Select-Object -First 1
    if ($null -ne $baselineRun -and $null -ne $tieringRun -and $baselineRun.Passed -and $tieringRun.Passed) {
        $delta = (($tieringRun.DurationSeconds / $baselineRun.DurationSeconds) - 1.0) * 100.0
        Write-Section 'Knob propagation sanity check'
        Write-Info ("baseline={0:N2}s tiering_off={1:N2}s delta={2:N1}%" -f $baselineRun.DurationSeconds, $tieringRun.DurationSeconds, $delta)
        if ([Math]::Abs($delta) -lt 0.5) {
            Write-Warn 'The knob produced less than 0.5% difference. Verify DOTNET_* propagation before trusting the matrix.'
        }
    }
}

function Invoke-Screen {
    $converterDir = Build-AsInvokerConverter
    New-BenchmarkConfiguration -ConverterDir $converterDir | Out-Null
    $candidates = @(Get-SaveCandidates)
    $desired = @(if ($SaveFiles.Count -gt 0) { Resolve-SaveInputs -Inputs $SaveFiles } else { Select-ScreenSaves -Candidates $candidates })
    $variantNames = if ($Variants.Count -gt 0) { $Variants } else { @($script:VariantDefinitions.Keys) }
    $variants = @(Get-PrimaryVariants -ConverterDir $converterDir -Names $variantNames)
    $effectiveReps = if ($Reps -gt 0) { $Reps } else { 2 }

    $logDir = Join-Path $script:ResultRoot 'logs/Screen'
    Ensure-Directory $logDir
    $saves = @(Resolve-UsableSaves -DesiredSaves $desired -CandidatePool $candidates -WarmupVariant ($variants | Where-Object Name -eq 'baseline') -Phase 'Screen' -LogDir $logDir)
    if ($saves.Count -eq 0) { throw "No usable saves for screening." }

    Invoke-Matrix -Saves $saves -Variants $variants -DefaultReps $effectiveReps -Phase 'Screen' -WarmupAlreadyDone
    $summary = New-PhaseSummary -Phase 'Screen'
    if ($null -ne $summary) {
        $best = Get-BestVariantsFromSummary -Summary $summary -Top 2
        Write-Section 'Screen finalists'
        Write-Info ("Top variants: {0}" -f ($best -join ', '))
    }
}

function Invoke-Full {
    $phase = if ($script:PhaseLabel) { $script:PhaseLabel } else { 'Full' }
    $converterDir = Build-AsInvokerConverter
    New-BenchmarkConfiguration -ConverterDir $converterDir | Out-Null
    $candidates = @(Get-SaveCandidates)
    $desired = @(if ($SaveFiles.Count -gt 0) { Resolve-SaveInputs -Inputs $SaveFiles } else { Select-StratifiedSaves -Candidates $candidates -Count $SaveCount })

    $variantNames = @()
    if ($Variants.Count -gt 0) {
        $variantNames = @($Variants)
    } else {
        $screenSummaryPath = Join-Path $script:ResultRoot 'summary-Screen.json'
        if (Test-Path -LiteralPath $screenSummaryPath) {
            $screen = Get-Content -LiteralPath $screenSummaryPath -Raw | ConvertFrom-Json
            $variantNames = @('baseline') + @(Get-BestVariantsFromSummary -Summary $screen -Top 2)
        } else {
            $variantNames = @('baseline', 'pgo_off', 'tiering_off')
        }
    }
    $variantNames = @($variantNames | Select-Object -Unique)
    if (-not ($variantNames -contains 'baseline')) { $variantNames = @('baseline') + $variantNames }

    $variants = @(Get-PrimaryVariants -ConverterDir $converterDir -Names $variantNames)
    $effectiveReps = if ($Reps -gt 0) { $Reps } else { 3 }
    $effectiveSmallReps = if ($SmallSaveReps -gt 0) { $SmallSaveReps } else { [Math]::Max($effectiveReps, 5) }

    $logDir = Join-Path $script:ResultRoot "logs/$phase"
    Ensure-Directory $logDir
    $saves = @(Resolve-UsableSaves -DesiredSaves $desired -CandidatePool $candidates -WarmupVariant ($variants | Where-Object Name -eq 'baseline') -Phase $phase -LogDir $logDir)
    if ($saves.Count -eq 0) { throw "No usable saves for the full matrix." }

    Invoke-Matrix -Saves $saves -Variants $variants -DefaultReps $effectiveReps -SmallSaveRepsEffective $effectiveSmallReps -Phase $phase -WarmupAlreadyDone
    New-PhaseSummary -Phase $phase | Out-Null
}

function Invoke-PublishMode {
    $defaultDir = Join-Path $script:ResultRoot 'publish/default'
    $r2rDir = Join-Path $script:ResultRoot 'publish/r2r'
    $defaultPublish = Publish-Converter -OutputDirectory $defaultDir
    $r2rPublish = Publish-Converter -OutputDirectory $r2rDir -ReadyToRun

    Write-Section 'Publish metadata'
    Write-Info ("default: {0:N0} bytes (R2R observed: {1}, log: {2})" -f $defaultPublish.ExeBytes, $defaultPublish.ReadyToRunObserved, $defaultPublish.LogPath)
    Write-Info ("r2r:     {0:N0} bytes (R2R observed: {1}, log: {2})" -f $r2rPublish.ExeBytes, $r2rPublish.ReadyToRunObserved, $r2rPublish.LogPath)
    if ($r2rPublish.ExeBytes -le $defaultPublish.ExeBytes) {
        Write-Warn 'R2R executable is not larger than the default one; verify that PublishReadyToRun was applied.'
    }

    New-BenchmarkConfiguration -ConverterDir $defaultDir | Out-Null
    New-BenchmarkConfiguration -ConverterDir $r2rDir | Out-Null

    $winnerName = $WinnerVariant
    $winnerEnv = @{}
    if (-not $winnerName) {
        $winnerName = 'baseline'
        $fullSummaryPath = Join-Path $script:ResultRoot 'summary-Full.json'
        if (Test-Path -LiteralPath $fullSummaryPath) {
            $full = Get-Content -LiteralPath $fullSummaryPath -Raw | ConvertFrom-Json
            $bestCandidate = Get-BestVariantsFromSummary -Summary $full -Top 1 | Select-Object -First 1
            if ($bestCandidate) {
                $bestAggregate = @($full.Aggregate) | Where-Object { $_.Variant -eq $bestCandidate } | Select-Object -First 1
                if ($null -ne $bestAggregate -and $bestAggregate.GeomeanRatio -lt 0.99) {
                    $winnerName = $bestCandidate
                }
            }
        }
    }
    if ($winnerName -ne 'baseline') {
        if (-not $script:VariantDefinitions.Contains($winnerName)) {
            throw "Unknown WinnerVariant '$winnerName'."
        }
        $winnerEnv = $script:VariantDefinitions[$winnerName].Env
    }

    $variants = @(Get-PublishedVariants -DefaultDir $defaultDir -R2rDir $r2rDir -WinnerName $winnerName -WinnerEnv $winnerEnv)
    $candidates = @(Get-SaveCandidates)
    $desired = @(if ($SaveFiles.Count -gt 0) {
        Resolve-SaveInputs -Inputs $SaveFiles
    } else {
        $middle = $candidates[[int][Math]::Floor(($candidates.Count - 1) / 2)]
        @($candidates[0], $middle, $candidates[$candidates.Count - 1]) | Select-Object -Unique
    })

    # Verify each save on the published default first, with a warmup per converter dir.
    $logDir = Join-Path $script:ResultRoot 'logs/Publish'
    Ensure-Directory $logDir
    $baselineDefault = $variants | Where-Object { $_.Name -eq 'published_default' } | Select-Object -First 1
    $baselineR2r = $variants | Where-Object { $_.Name -eq 'published_r2r' } | Select-Object -First 1
    $usable = [Collections.Generic.List[object]]::new()
    foreach ($save in $desired) {
        $saveKey = Get-SaveKey $save
        Write-Section "Publish preflight: $saveKey"
        $ok = $true
        foreach ($warmupVariant in @($baselineDefault, $baselineR2r)) {
            $record = Invoke-ConverterRun -Save $save -SaveKey $saveKey -Variant $warmupVariant -Rep 0 -Phase 'Publish' -LogDir $logDir -IsWarmup
            Add-RunRecord -Record $record -Phase 'Publish'
            if (-not $record.Passed) {
                Write-Warn "  $($warmupVariant.Name) warmup failed: $($record.ErrorSnippet)"
                $ok = $false
            } else {
                Write-Info ("  {0} warmup: {1:N2}s" -f $warmupVariant.Name, $record.DurationSeconds)
            }
        }
        if ($ok) { $usable.Add($save) }
    }
    if ($usable.Count -eq 0) { throw "No save converted successfully with the published builds." }

    $effectiveReps = if ($Reps -gt 0) { $Reps } else { 3 }
    Invoke-Matrix -Saves $usable.ToArray() -Variants $variants -DefaultReps $effectiveReps -Phase 'Publish' -ReferenceVariantName 'published_default' -WarmupAlreadyDone
    New-PhaseSummary -Phase 'Publish' -BaselineVariant 'published_default' | Out-Null
}

#endregion

#region Main

try {
    Ensure-Directory $script:ResultRoot
    $script:SourcePatchInstalled = $false
    $script:SourcePatchBackupPath = $null
    $script:SourcePatchPath = $null
    $script:PhaseLabel = $PhaseLabel
    Install-BenchmarkSourcePatch

    $modeLabel = $Mode
    Write-Section "JIT benchmark: $modeLabel"
    Write-Info "Repo: $($script:RepoRoot)"
    Write-Info "Result root: $($script:ResultRoot)"
    Write-Info "Elevated: $($script:IsAdmin); UseReleaseBuild: $($UseReleaseBuild.IsPresent); MaxSaveMB: $MaxSaveMB"

    if ($UseReleaseBuild) {
        if (-not $script:IsAdmin) {
            throw "UseReleaseBuild requires an elevated shell because ImperatorToCK3Converter.exe has a requireAdministrator manifest. Omit -UseReleaseBuild to benchmark an asInvoker Release copy."
        }
        $releaseDir = Join-Path $script:RepoRoot 'Release/ImperatorToCK3'
        Assert-ConverterLayout $releaseDir
        New-BenchmarkConfiguration -ConverterDir $releaseDir | Out-Null
    }

    switch ($Mode) {
        'Preflight' { Invoke-Preflight }
        'Screen' { Invoke-Screen }
        'Full' { Invoke-Full }
        'Publish' { Invoke-PublishMode }
    }
} finally {
    Restore-EnvironmentSnapshot
    Restore-OriginalConfigurations
    Uninstall-BenchmarkSourcePatch
}

#endregion
