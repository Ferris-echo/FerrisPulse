# ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
# 无设备、无 UI、无音频写入。所有配置测试均在临时目录进行。
$ErrorActionPreference = 'Stop'
$env:FERRISPULSE_TEST_MODE = '1'
$null = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '..\FerrisPulse.exe')))
function Assert($ok,$message) { if (!$ok) {throw $message} }
function Reject([scriptblock]$action) {
    try { & $action } catch { return }
    throw "Unexpected acceptance: $action"
}
foreach ($pair in @(@(0,0),@(10,6),@(50,10),@(100,16))) {
    $frames = [RazerBatteryTray.Gsp370Driver]::SidetoneFrames($pair[0])
    Assert ($frames[0][1] -eq $(if($pair[0]){160}else{161})) 'prepare'
    Assert ($frames[1][1] -eq 162 -and $frames[1][4] -eq $pair[1]) 'level'
}
Reject { [RazerBatteryTray.Gsp370Driver]::SidetoneFrames(101) }
$ack = [byte[]](4,233,0,4,14,4,1,162,252,0)
Assert ([RazerBatteryTray.Gsp370Driver]::Ack($ack,10,162) -eq 1) 'ACK'
Assert ([RazerBatteryTray.Gsp370Driver]::Ack($ack,9,162) -eq 0) 'partial'
Assert ([RazerBatteryTray.Gsp370Driver]::Ack($ack,10,161) -eq 0) 'wrong opcode'
$ack[9]=12
Assert ([RazerBatteryTray.Gsp370Driver]::Ack($ack,10,162) -eq -1) 'offline'
$eq = [RazerBatteryTray.AudioCurve]::Parse('GraphicEQ: 20 3; 1000 0; 20000 -4')
Assert ($eq.Gains.Length -eq 10 -and $eq.Gains[5] -eq 0) 'graphic import'
$peq=[RazerBatteryTray.AudioCurve]::Parse("Preamp: -3.0 dB" + [Environment]::NewLine + 'Filter 1: ON PK Fc 150 Hz Gain 5.5 dB Q 1.20')
Assert ($peq.Render().Contains('Preamp: -5.5 dB')) 'headroom'
Reject { [RazerBatteryTray.AudioCurve]::Parse('Include: other.txt') }
Reject { [RazerBatteryTray.AudioCurve]::Parse('Filter 1: ON PK Fc 100 Hz Gain 55 dB Q 1') }
Reject { [RazerBatteryTray.AudioCurve]::Parse('GraphicEQ: 50 1; 20 4') }
$receiver='USB\VID_1395&PID_00AB&MI_04\8&ABC&0&0004'
$endpoint='{1}.USB\VID_1395&PID_00AB&MI_00\8&ABC&0&0000'
Assert ([RazerBatteryTray.HeadsetEndpoint]::SameReceiver($receiver,$endpoint)) 'match USB siblings'
Assert (![RazerBatteryTray.HeadsetEndpoint]::SameReceiver($receiver,$endpoint.Replace('ABC','DEF'))) 'different dongle'
Assert (![RazerBatteryTray.HeadsetEndpoint]::SameReceiver($receiver,$endpoint.Replace('00AB','009A'))) 'different PID'
$profile=New-Object RazerBatteryTray.HeadsetProfile
$profile.Enabled=$true
Reject { $profile.Render(-1) }
$profile.Output=[Guid]::NewGuid()
$profile.Input=[Guid]::NewGuid()
$profile.HighPass=$true
$profile.Playback=$eq
$profile.Recording=$peq
$profile.Rules="cs2.exe = FPS" + [Environment]::NewLine + "Player = 音乐"
$running=New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
[void]$running.Add('PLAYER')
Assert ($profile.SelectPreset($running) -eq 1) 'case insensitive'
[void]$running.Add('cs2')
Assert ($profile.SelectPreset($running) -eq 3) 'game priority'
$running.Clear()
Assert ($profile.SelectPreset($running) -eq -1) 'restore'
$base=$profile.Render(-1)
$game=$profile.Render(3)
Assert ($base.Contains($profile.Output.ToString()) -and $base.Contains($profile.Input.ToString())) 'route GUIDs'
Assert (!$base.Contains('Device: all') -and $base.Contains('HP Fc 80 Hz')) 'isolated endpoint'
Assert ($base -ne $game -and ($base -split 'Device: ')[2] -eq ($game -split 'Device: ')[2]) 'game preserves microphone'
$profile.Enabled=$false
Assert (!$profile.Render(0).Contains('Preamp')) 'bypass'
$profile.Rules='cs2.exe = Unknown'
Reject { $profile.SelectPreset($null) }
$back=[RazerBatteryTray.AudioCurve]::Parse($peq.Render())
Assert ($back.Render() -eq $peq.Render()) 'parametric round trip'
$side=New-Object RazerBatteryTray.Gsp370Driver
Assert (!$side.ExecuteCustomAction($null,'sidetone',20)) 'sandbox'
$dir=Join-Path ([IO.Path]::GetTempPath()) ('FP-test-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $dir
$main=Join-Path $dir 'config.txt'
$owned=Join-Path $dir 'FerrisPulse.txt'
$audio=[RazerBatteryTray.HeadsetAudio]
$link=$audio.GetMethod('Link',[Reflection.BindingFlags]'NonPublic,Static')
$write=$audio.GetMethod('WriteManaged',[Reflection.BindingFlags]'NonPublic,Static')
try {
    [IO.File]::WriteAllText($main,'# original',[Text.Encoding]::UTF8)
    $hash=(Get-FileHash $main).Hash
    $link.Invoke($null,@($dir.ToString()))
    $link.Invoke($null,@($dir.ToString()))
    Assert ($audio::IsLinked($dir)) 'link once'
    $bak=@(Get-ChildItem $dir -Filter '*.bak')
    Assert ($bak.Count -eq 1 -and (Get-FileHash $bak[0].FullName).Hash -eq $hash) 'exact backup'
    Assert ([IO.File]::ReadAllText($main).EndsWith('# original')) 'preserve original'
    $write.Invoke($null,@($dir.ToString(),$base.ToString()))
    Assert ([IO.File]::ReadAllText($owned) -eq $base) 'apply'
    [IO.File]::WriteAllText($owned,'unrelated config')
    Reject { $write.Invoke($null,@($dir.ToString(),$game.ToString())) }
    Assert ([IO.File]::ReadAllText($owned) -eq 'unrelated config') 'collision'
} finally {
    foreach ($item in Get-ChildItem -LiteralPath $dir -File) { Remove-Item -LiteralPath $item.FullName }
    Remove-Item -LiteralPath $dir
}
Write-Host 'PASS headset audio'
