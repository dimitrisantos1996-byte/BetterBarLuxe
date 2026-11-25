# Sample BBL + DWM working set, private bytes, and WDDM per-process GPU memory.
# Run with BBL idle and Settings closed. No continuous service, no working set trimming.
param(
    [ValidateRange(1,3600)][int]$Seconds = 30,
    [ValidateRange(1,60)][int]$Interval = 2,
    [string]$OutputPath = (Join-Path (Get-Location) "bbl-resources.csv")
)
$ErrorActionPreference = 'Stop'
$rows = [System.Collections.Generic.List[object]]::new()
$end = (Get-Date).AddSeconds($Seconds)
do {
    $processes = @(Get-Process -Name BetterBarApp,dwm -ErrorAction SilentlyContinue)
    $gpu = @()
    try {
        $gpu = @((Get-Counter '\GPU Process Memory(*)\Dedicated Usage','\GPU Process Memory(*)\Shared Usage' -ErrorAction Stop).CounterSamples)
    } catch { Write-Verbose "GPU counters unavailable: $_" }
    foreach ($p in $processes) {
        $matching = @($gpu | Where-Object { $_.InstanceName -match "^pid_$($p.Id)_" })
        $ded = @($matching | Where-Object { $_.Path -like '*\dedicated usage' })
        $shared = @($matching | Where-Object { $_.Path -like '*\shared usage' })
        $rows.Add([pscustomobject]@{
            Time = (Get-Date).ToString('o')
            Process = $p.ProcessName
            PID = $p.Id
            WorkingSetMiB = [math]::Round($p.WorkingSet64 / 1MB, 2)
            PrivateMiB = [math]::Round($p.PrivateMemorySize64 / 1MB, 2)
            DedicatedGpuMiB = if ($ded.Count) { [math]::Round(($ded | Measure-Object CookedValue -Sum).Sum / 1MB, 2) } else { $null }
            SharedGpuMiB = if ($shared.Count) { [math]::Round(($shared | Measure-Object CookedValue -Sum).Sum / 1MB, 2) } else { $null }
        })
    }
    if ((Get-Date) -lt $end) { Start-Sleep -Seconds $Interval }
} while ((Get-Date) -lt $end)
$rows | Export-Csv -LiteralPath $OutputPath -NoTypeInformation
$rows | Group-Object Process,PID | ForEach-Object {
    $g = $_.Group
    [pscustomobject]@{
        Process = $_.Name
        Samples = $g.Count
        AvgWorkingSetMiB = [math]::Round(($g | Measure-Object WorkingSetMiB -Average).Average, 2)
        AvgPrivateMiB = [math]::Round(($g | Measure-Object PrivateMiB -Average).Average, 2)
        AvgDedicatedGpuMiB = if (@($g | Where-Object { $null -ne $_.DedicatedGpuMiB }).Count) { [math]::Round(($g | Where-Object { $null -ne $_.DedicatedGpuMiB } | Measure-Object DedicatedGpuMiB -Average).Average, 2) } else { $null }
    }
} | Format-Table -AutoSize
Write-Host "Samples saved to $OutputPath"
