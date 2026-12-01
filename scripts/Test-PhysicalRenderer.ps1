param([string]$PrototypeRoot = (Join-Path $env:LOCALAPPDATA 'SEVRPrototype'),[switch]$CockpitsOnly,[string]$Cockpit,[switch]$InterfaceOnly,[switch]$CameraHudOnly,[switch]$NativeSignals,[switch]$NativeLead,[switch]$NativeBlockInfo,[switch]$MenusOnly,[switch]$GuideOnly,[switch]$SetupOnly,[switch]$ActionsOnly,[switch]$PerformanceOnly,[switch]$DlssProbe,[int]$DlssSize = 0)
$ErrorActionPreference = 'Stop'
if (Get-Process Legacy,Interim,SpaceEngineers -ErrorAction SilentlyContinue) {
    throw 'A game is already running. Physical renderer test did not launch or stop anything.'
}
$started = Get-Date
$previousScope = $env:SEVR_PHYSICAL_COCKPITS_ONLY
$previousCockpit = $env:SEVR_PHYSICAL_COCKPIT
$previousInterface = $env:SEVR_PHYSICAL_INTERFACE_ONLY
$previousCamera = $env:SEVR_PHYSICAL_CAMERA_HUD_ONLY
$previousSignals = $env:SEVR_NATIVE_SIGNALS
$previousLead = $env:SEVR_NATIVE_LEAD
$previousBlockInfo = $env:SEVR_NATIVE_BLOCK_INFO
$previousMenus = $env:SEVR_PHYSICAL_MENUS_ONLY
$previousDlss = $env:SEVR_DLSS_PROBE
$previousDlssSize = $env:SEVR_DLSS_PROBE_SIZE
try {
    $env:SEVR_PHYSICAL_COCKPITS_ONLY = if ($CockpitsOnly -or $Cockpit) { '1' } else { $null }
    $env:SEVR_PHYSICAL_COCKPIT = $Cockpit
    $env:SEVR_PHYSICAL_INTERFACE_ONLY = if ($InterfaceOnly) { '1' } else { $null }
    $env:SEVR_PHYSICAL_CAMERA_HUD_ONLY = if ($CameraHudOnly) { '1' } else { $null }
    $env:SEVR_NATIVE_SIGNALS = if ($NativeSignals -or $NativeLead -or $NativeBlockInfo) { '1' } else { $null }
    $env:SEVR_NATIVE_LEAD = if ($NativeLead) { '1' } else { $null }
    $env:SEVR_NATIVE_BLOCK_INFO = if ($NativeBlockInfo) { '1' } else { $null }
    $env:SEVR_PHYSICAL_MENUS_ONLY = if ($GuideOnly) { 'guide' } elseif ($ActionsOnly) { 'actions' } elseif ($PerformanceOnly) { 'performance' } elseif ($SetupOnly -or $DlssProbe) { 'setup' } elseif ($MenusOnly) { '1' } else { $null }
    $env:SEVR_DLSS_PROBE = if ($DlssProbe) { '1' } else { $null }
    $env:SEVR_DLSS_PROBE_SIZE = if ($DlssProbe -and $DlssSize -gt 0) { "$DlssSize" } else { $null }
    $process = & (Join-Path $PSScriptRoot 'Launch.ps1') -PhysicalRenderTest -PassThru -PrototypeRoot $PrototypeRoot
} finally {
    $env:SEVR_PHYSICAL_COCKPITS_ONLY = $previousScope
    $env:SEVR_PHYSICAL_COCKPIT = $previousCockpit
    $env:SEVR_PHYSICAL_INTERFACE_ONLY = $previousInterface
    $env:SEVR_PHYSICAL_CAMERA_HUD_ONLY = $previousCamera
    $env:SEVR_NATIVE_SIGNALS = $previousSignals
    $env:SEVR_NATIVE_LEAD = $previousLead
    $env:SEVR_NATIVE_BLOCK_INFO = $previousBlockInfo
    $env:SEVR_PHYSICAL_MENUS_ONLY = $previousMenus
    $env:SEVR_DLSS_PROBE = $previousDlss
    $env:SEVR_DLSS_PROBE_SIZE = $previousDlssSize
}
$passed = $false
$logPath = $null
try {
    $deadline = $started.AddSeconds(550)
    while ((Get-Date) -lt $deadline -and !$process.HasExited) {
        $log = Get-ChildItem -LiteralPath (Join-Path $PrototypeRoot 'GameData') -Filter 'SpaceEngineersVR_*.log' -File |
            Where-Object { $_.CreationTime -ge $started } | Sort-Object CreationTime -Descending | Select-Object -First 1
        if ($log) {
            $logPath = $log.FullName
            if (Select-String -Path $logPath -Pattern 'PHYSICAL RENDER SMOKE PASSED' -Quiet) { $passed = $true; break }
            if (Select-String -Path $logPath -Pattern 'PHYSICAL RENDER SMOKE FAILED' -Quiet) { break }
        }
        Start-Sleep -Milliseconds 500
        $process.Refresh()
    }
} finally {
    # Close only the process returned by this test's own launch; never terminate an existing game.
    $closeDeadline = (Get-Date).AddSeconds(30)
    while (!$process.HasExited -and $process.MainWindowHandle -eq 0 -and (Get-Date) -lt $closeDeadline) {
        Start-Sleep -Milliseconds 500
        $process.Refresh()
    }
    if (!$process.HasExited) {
        $null = $process.CloseMainWindow()
        if (!$process.WaitForExit(15000)) { Write-Warning "Test process $($process.Id) remains open; it was not killed." }
    }
}
if (!$passed) { throw "Physical renderer probe failed or timed out. Log: $logPath" }
if ($DlssProbe -and !(Select-String -Path $logPath -Pattern 'PASS DLSS NGX' -Quiet)) { throw "DLSS NGX probe did not pass. Log: $logPath" }
Write-Host "PASS: native renderer probe. InterfaceOnly=$InterfaceOnly CameraHudOnly=$CameraHudOnly NativeSignals=$NativeSignals. No world or VR session was loaded. Log: $logPath"
