# ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
# 回放测试: AULA SC580PRO .fp-driver.cs 扩展包 (只读 0x30 GetDeviceInfo)
# 证据: CBMouse.exe v1.0.3 的 MS.ini + 2026-12-25 实机回包
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
[Environment]::CurrentDirectory = $repo

$exe = Join-Path $repo 'FerrisPulse.exe'
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
$loader = $asm.GetType('RazerBatteryTray.CsScriptDriverLoader', $true)
$srcPath = Join-Path $repo 'examples\adapters\aula_sc580pro.fp-driver.cs'
$src = [IO.File]::ReadAllText($srcPath, [Text.Encoding]::UTF8)

$errList = New-Object 'System.Collections.Generic.List[string]'
$cArgs = [object[]]@($src, 'aula_sc580pro.fp-driver.cs', $errList.PSObject.BaseObject)
$drvs = $loader.GetMethod('CompileDriversFromSource').Invoke($null, $cArgs)
if ($cArgs[2].Count -gt 0) { throw ('compile errors: ' + ($cArgs[2] -join '; ')) }
if ($drvs.Count -ne 1) { throw 'expected exactly one script driver' }

$d = $drvs[0]
if ($d.DriverId -ne 'script.aula.sc580pro') { throw 'DriverId mismatch' }
if ($d.Brand -ne 'AULA') { throw 'Brand mismatch' }
if ($d.Priority -ne 300 -or !$d.IsExternalPackage) { throw 'Priority/IsExternalPackage mismatch' }
if (!$d.MatchesVidPid(0x088D, 0x062E)) { throw 'wired VID:PID not matched' }
if (!$d.MatchesVidPid(0x089D, 0x062F)) { throw 'wireless VID:PID not matched' }
if ($d.MatchesVidPid(0x088D, 0x062F)) { throw 'cross VID:PID matched' }

$rxHex = '00 30 00 01 0B 4D 31 33 38 01 16 11 AA 02 64 01 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 22'
[byte[]]$rx = ($rxHex -split '\s+') | ForEach-Object { [Convert]::ToByte($_, 16) }
$pArgs = [object[]]@($rx, 0, 0, $false)
$ok = $d.GetType().GetMethod('TryParseDeviceInfo').Invoke($null, $pArgs)
if (!$ok -or $pArgs[1] -ne 100 -or $pArgs[2] -ne 2 -or !$pArgs[3]) { throw 'sample replay parse failed' }

[byte[]]$bad = $rx.Clone()
$bad[32] = 0x00
$bArgs = [object[]]@($bad, 0, 0, $false)
if ($d.GetType().GetMethod('TryParseDeviceInfo').Invoke($null, $bArgs)) { throw 'accepted bad checksum' }

Write-Host '[PASS] AULA SC580PRO fp-driver compile + real 0x30 sample replay.'
