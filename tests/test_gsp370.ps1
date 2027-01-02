# ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
# GSP 370：纯回放，不访问设备，不写入生产缓存。
$ErrorActionPreference = 'Stop'
$env:FERRISPULSE_TEST_MODE = '1'
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '..\FerrisPulse.exe')))
function Assert($condition, $message) { if (-not $condition) { throw $message } }
$driver = New-Object RazerBatteryTray.Gsp370Driver
function Check-Reply([byte[]]$frame, [int]$expected) {
    $actual = [RazerBatteryTray.Gsp370Driver]::ParseBattery($frame, $frame.Length)
    Assert ($actual -eq $expected) "Expected $expected, got $actual"
}
foreach ($pidHex in '009A','00ab') {
    Assert ([RazerBatteryTray.Gsp370Driver]::IsReceiver("USB\VID_1395&PID_$pidHex&MI_04\8&123&0&0004")) $pidHex
}
foreach ($bad in 'USB\VID_1395&PID_00AB&MI_03\1','USB\VID_1395&PID_00AC&MI_04\1','USB\VID_1396&PID_009A&MI_04\1','USB\VID_1395&PID_009A&MI_040\1','HID\VID_1395&PID_009A&MI_04\1') {
    Assert (-not [RazerBatteryTray.Gsp370Driver]::IsReceiver($bad)) $bad
}
$ok = [byte[]](4,14,5,1,156,252,0,87)
Check-Reply $ok 87
Check-Reply (4,14,5,1,156,252,0,255) -1
Check-Reply (4,14,6,1,156,252,0,88,1) -1
Check-Reply (4,14,5,1,156,252,12,0) -2
$query = $driver.GetType().GetField('Query',[Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
Assert ([BitConverter]::ToString($query) -eq '01-9C-FC-00') 'battery request'
Check-Reply (4,233,0,4,232,0 + $ok) 87
Check-Reply (4,14,5,1,156,252,0,0) 0
Check-Reply (4,14,5,1,156,252,0,100) 100
Check-Reply (4,14,4,1,156,252,12) -2
Check-Reply (4,14,5,1,156,252,0,101) -1
Check-Reply (4,14,5,1,156,252,1,50) -1
Check-Reply (4,14,5,1,160,252,0,50) -1
Check-Reply (4,14,4,1,156,252,0,50) -1
Check-Reply (4,14,255,1,156,252,0 + $ok) 87
for ($i=0; $i -lt 8; $i++) {
    Assert ([RazerBatteryTray.Gsp370Driver]::ParseBattery($ok,$i) -eq -1) "partial $i"
}
[RazerBatteryTray.BuiltInDrivers]::EnsureRegistered()
$dev = New-Object RazerBatteryTray.MouseBatteryInfo
$dev.Category = 'Headset'
$dev.Brand = 'EPOS'
Assert (-not $driver.CanHandle($dev)) 'Do not claim all EPOS headsets'
$dev.DriverId = $driver.DriverId
Assert ([RazerBatteryTray.HardwareDriverRegistry]::ResolveDriver($dev).DriverId -eq $driver.DriverId) 'registration'
$driver.PopulateCapabilities($dev)
Assert ($dev.Capabilities.SupportsBattery -and !$dev.Capabilities.SupportsDpi -and !$dev.Capabilities.SupportsPollingRate) 'battery only'
Assert ($driver.QueryDevices().Count -eq 0) 'sandbox'
$probe=[RazerBatteryTray.HardwareCommandBus].GetMethod('ProbeHeadsetBattery',[Reflection.BindingFlags]'NonPublic,Static')
Assert ($probe.Invoke($null,@($dev.PSObject.BaseObject)) -eq -4) 'diagnostic does not access serial ports in test mode'
# Verify settings without opening a physical port.
$portFactory = $driver.GetType().GetMethod('CreatePort', [Reflection.BindingFlags]'NonPublic,Static')
$port = $portFactory.Invoke($null, @('COM99'))
try {
    Assert (!$port.IsOpen -and $port.DtrEnable -and $port.RtsEnable) 'CDC control lines'
    Assert ($port.BaudRate -eq 921600 -and $port.DataBits -eq 8 -and $port.StopBits -eq 'One' -and $port.Parity -eq 'None' -and $port.Handshake -eq 'None') 'serial settings'
} finally { $port.Dispose() }
# Windows EPOS 1395:00AB live capture: 04 0E 05 01 9C FC 00 58.
Check-Reply (4,14,5,1,156,252,0,88) 88
$factory = $driver.GetType().GetMethod('CreateDevice', [Reflection.BindingFlags]'NonPublic,Instance')
$instance = 'USB\VID_1395&PID_00AB&MI_04\8&123&0&0004'
$stamp = [datetime]'2026-11-01'
$live = $factory.Invoke($driver, @($instance,88,$false,$stamp))
$cached = $factory.Invoke($driver, @($instance,88,$true,$stamp))
Assert ($live.IsConnected -and !$live.IsSleeping -and $live.BatteryPercent -eq 88 -and $live.IsChargingUnknown) 'live state'
Assert ($cached.IsSleeping -and !$cached.IsConnected -and $cached.IsDonglePresent -and $cached.LastUpdated -eq $stamp) 'offline state'
Assert ($cached.DeviceId -eq $live.DeviceId -and !$live.DeviceId.Contains('\')) 'stable ID'
Assert ($driver.CanHandle($live) -and $live.Category -eq 'Headset' -and !$live.SupportsDpiWrite) 'headset only'
Assert ([RazerBatteryTray.HardwareDriverRegistry]::ResolveDriver($live).DriverId -eq $driver.DriverId) 'driver resolution'
function Test-ChargeHint($id,[int]$level,[int]$minute,[bool]$expected,[bool]$sleeping=$false) {
    $sample=$factory.Invoke($driver,@($id,$level,$sleeping,$stamp.AddMinutes($minute)))
    $hint=$sample.GetType().GetProperty('ChargingEstimated',[Reflection.BindingFlags]'NonPublic,Instance').GetValue($sample,$null)
    Assert ($hint -eq $expected -and !$sample.IsCharging -and $sample.IsChargingUnknown) "trend $level at $minute"
}
Test-ChargeHint $instance 87 1 $false
Test-ChargeHint $instance 88 2 $false
Test-ChargeHint $instance 88 3 $false
Test-ChargeHint $instance 89 4 $true
Test-ChargeHint ($instance+'B') 90 5 $false
Test-ChargeHint $instance 89 6 $true
Test-ChargeHint $instance 88 7 $false
Test-ChargeHint $instance 89 8 $false
Test-ChargeHint $instance 90 9 $true
Test-ChargeHint $instance 90 16 $true
Test-ChargeHint $instance 90 20 $false
Test-ChargeHint $instance 91 21 $false
Test-ChargeHint $instance 92 22 $true
Test-ChargeHint $instance 92 23 $false $true
Test-ChargeHint $instance 93 24 $false
Test-ChargeHint $instance 94 25 $false
Test-ChargeHint $instance 95 26 $true
Test-ChargeHint $instance 100 27 $false
Write-Host 'PASS GSP 370'
