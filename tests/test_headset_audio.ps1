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
foreach ($id in @($profile.Output,$profile.Input)) {
    $route = 'Device: ' + $id.ToString('B') + '; ' + $id.ToString('D')
    Assert (($base -split [Environment]::NewLine) -contains $route) 'match whole endpoint tokens with or without braces'
    Assert (($game -split [Environment]::NewLine) -contains $route) 'game endpoint token'
}
Assert (!$base.Contains('Device: all') -and $base.Contains('HP Fc 80 Hz')) 'isolated endpoint'
$diag = [RazerBatteryTray.HeadsetProfile].Assembly.GetType('RazerBatteryTray.ApoDiagnostics')
$check = $diag.GetMethod('Matches',[Reflection.BindingFlags]'NonPublic,Static')
$lines = [string[]]($base -split [Environment]::NewLine)
Assert ($check.Invoke($null,@($lines,$profile.Output,$profile.Input))) 'matching endpoint pair'
Assert (!$check.Invoke($null,@($lines,$profile.Input,$profile.Output))) 'swapped endpoints'
$legacy = [string[]](($base -replace 'Device: \{[^}]+\}; ','Device: ') -split [Environment]::NewLine)
Assert (!$check.Invoke($null,@($legacy,$profile.Output,$profile.Input))) 'reject legacy endpoint syntax'
$static=[Reflection.BindingFlags]'NonPublic,Static'
$countLinks=$diag.GetMethod('IncludeCount',$static)
$effects=$diag.GetMethod('ExtraEffects',$static)
$curveState=$diag.GetMethod('CurveState',$static)
$mainLines=[string[]]@('# Include: FerrisPulse.txt','Include: FerrisPulse.txt','include : FerrisPulse.txt','Include: example.txt','Preamp: -6 dB')
Assert ($countLinks.Invoke($null,(,$mainLines)) -eq 2) 'ignore disabled links and count duplicates'
Assert ($effects.Invoke($null,(,$mainLines)) -match 'example.txt.*-6 dB') 'warn of layered effects'
Assert ($effects.Invoke($null,(,[string[]]@('# Include: example.txt','Include: FerrisPulse.txt'))) -eq '') 'no false overlap'
function Check-CurveState([string]$text,[string]$expected) {
    $lines=[string[]]($text.TrimEnd() -split [Environment]::NewLine)
    Assert ($curveState.Invoke($null,@($lines,$profile.Output,$profile.Input)) -eq $expected) "curve diagnostic $expected"
}
Check-CurveState $base '已匹配'
Check-CurveState ($base.Replace($profile.Input.ToString(),'old')) '设备不匹配'
Check-CurveState ($base.Replace('GraphicEQ:','Missing:')) '曲线缺失'
Check-CurveState ($base.Replace('GraphicEQ:','GraphicEQ: bad ')) '曲线格式错误'
Check-CurveState ($base.Split([char]13)[0]) '已旁路'
Check-CurveState '# user content' '来源不明'
$profile.Input,$originalInput = [Guid]::Empty,$profile.Input
$single = [string[]]($profile.Render(-1) -split [Environment]::NewLine)
Assert ($check.Invoke($null,@($single,$profile.Output,[Guid]::Empty))) 'playback only'
$profile.Input = $originalInput
Assert ($base -ne $game -and ($base -split 'Device: ')[2] -eq ($game -split 'Device: ')[2]) 'game preserves microphone'
$profile.Enabled=$false
Assert (!$profile.Render(0).Contains('Preamp')) 'bypass'
$profile.Rules='cs2.exe = Unknown'
Reject { $profile.SelectPreset($null) }
$profile.Rules='player = 自定义'
Reject { $profile.SelectPreset($null) }
$profile.CustomPlayback=$peq
$profile.CustomRecording=$eq
$profile.CustomPlayback2=$eq
$profile.CustomRecording2=$peq
$profile.Enabled=$true
[void]$running.Add('player')
Assert ($profile.SelectPreset($running) -eq 8) 'custom game rule'
$serializer=New-Object System.Xml.Serialization.XmlSerializer([RazerBatteryTray.HeadsetProfile])
$buffer=New-Object IO.StringWriter
$serializer.Serialize($buffer,$profile)
$again=$serializer.Deserialize([IO.StringReader]::new($buffer.ToString()))
Assert ($again.CustomPlayback.Render() -eq $peq.Render() -and $again.CustomRecording.Render() -eq $eq.Render()) 'two independent saved slots'
Assert ($again.Render(8).Contains($peq.Render())) 'custom playback render'
$again.Rules='player = 自定义 2'
Assert ($again.SelectPreset($running) -eq 14 -and $again.Render(14).Contains($eq.Render())) 'second slot rule'
Assert ($again.CustomRecording2.Render() -eq $peq.Render()) 'second microphone slot'
$curves = foreach($style in [RazerBatteryTray.HeadsetProfile]::Styles[0..7]) {
    $again.Rules='player = '+$style
    $again.Render($again.SelectPreset($running))
}
Assert (@($curves | Sort-Object -Unique).Count -eq 8) 'eight different presets'
$again.Rules='player = 电竞'
Assert ($again.SelectPreset($running) -eq 12 -and $again.Render(12).Contains('31 -6; 63 -6')) 'esports rule'
$again.Rules='player = FPS'
Assert ($again.SelectPreset($running) -eq 3) 'legacy FPS alias'
$profile.Enabled=$false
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
    $epos = $audio.Assembly.GetType('RazerBatteryTray.EposPresets')
    $loadPresets = $epos.GetMethod('Load',[Reflection.BindingFlags]'NonPublic,Static')
    $builtins = $loadPresets.Invoke($null,@($false))
    Assert ($builtins.Count -eq 4) 'EPOS builtin count'
    Assert ($loadPresets.Invoke($null,@($true)).Count -eq 0) 'no invented mic presets'
    $field = $epos.GetField('Curve',[Reflection.BindingFlags]'NonPublic,Instance')
    $music = $field.GetValue($builtins[1])
    $movie = $field.GetValue($builtins[2])
    $sport = $field.GetValue($builtins[3])
    Assert ($music.EposKey -eq 'MUSIC' -and $music.Gains[5] -eq -1.04 -and $music.Gains[9] -eq 6) 'EPOS music'
    Assert ($movie.Gains[3] -eq 0.52 -and $sport.Gains[1] -eq -6 -and $sport.Gains[7] -eq 6) 'EPOS movie and esports'
    $bass=[RazerBatteryTray.AudioCurve]::Preset(7)
    $cut=$bass.GetType().GetMethod('BassCheck',[Reflection.BindingFlags]'NonPublic,Instance').Invoke($bass,@())
    Assert ($cut.Gains[1] -eq -15 -and $bass.Gains[1] -eq 5 -and $cut.Gains[6] -eq $bass.Gains[6]) 'temporary bass cut'
    Assert ($cut.Render().StartsWith('Preamp: -5 dB')) 'hold retains preamp'
    $monitor=$audio.Assembly.GetType('RazerBatteryTray.HeadsetEndpoint+MonitorSession')
    $stereo=$monitor.GetMethod('Stereo',[Reflection.BindingFlags]'NonPublic,Static')
    $mono=[Int16[]]@(-32768,0,32767)
    $lr=[Int16[]]@(0,0,0,0,0,0)
    $stereo.Invoke($null,@($mono,$lr,3,100))
    Assert (($lr -join ',') -eq '-32768,-32768,0,0,32767,32767') 'unity gain at 100 percent'
    $stereo.Invoke($null,@($mono,$lr,3,120))
    Assert (($lr -join ',') -eq '-32768,-32768,0,0,32767,32767') 'no amplification'
    $stereo.Invoke($null,@($mono,$lr,3,50))
    Assert (($lr -join ',') -eq '-16384,-16384,0,0,16383,16383') 'monitor halves level and duplicates channels'
    $stereo.Invoke($null,@($mono,$lr,3,0))
    Assert (($lr -join ',') -eq '0,0,0,0,0,0') 'monitor mute'
    $ctor=$monitor.GetConstructors([Reflection.BindingFlags]'NonPublic,Instance')[0]
    Reject { $ctor.Invoke(@($profile.Input,$profile.Output,5,100,$null)) }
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
    $sessionType = $audio.GetNestedType('PreviewSession',[Reflection.BindingFlags]'NonPublic')
    $flags = [Reflection.BindingFlags]'NonPublic,Instance'
    $session = $sessionType.GetConstructors($flags)[0].Invoke(@($dir.ToString()))
    $listen = $sessionType.GetMethod('Write',$flags)
    $restore = $sessionType.GetMethod('Restore',$flags)
    $mainHash = (Get-FileHash $main).Hash
    foreach ($i in 5..7) {
        $curve = [RazerBatteryTray.AudioCurve]::Preset($i)
        $profile.Rules = 'Player = ' + [RazerBatteryTray.HeadsetProfile]::Presets[$i]
        [void]$running.Add('PLAYER')
        Assert ($profile.SelectPreset($running) -eq $i) 'new game preset'
        $argsLive = @($profile.Output,$curve,$profile.Input,$null,0,$false)
        $listen.Invoke($session,$argsLive)
        $draft = [IO.File]::ReadAllText($owned)
        Assert ($draft.Contains($curve.Render())) 'listen to draft'
        Assert (($draft -split 'Device: ')[2] -eq ($base -split 'Device: ')[2]) 'unchanged microphone'
        $argsLive[5] = $true
        $listen.Invoke($session,$argsLive)
        $flat = [IO.File]::ReadAllText($owned)
        Assert (!(($flat -split 'Device: ')[1].Contains('GraphicEQ'))) 'hold bypass'
        Assert ($flat.Contains($curve.Render().Split([char]13)[0])) 'keep preamp'
        $argsLive[5] = $false
        $listen.Invoke($session,$argsLive)
        Assert ([IO.File]::ReadAllText($owned) -eq $draft) 'release restores draft'
    }
    $voice = [RazerBatteryTray.AudioCurve]::VoicePreset()
    $listen.Invoke($session,@($profile.Output,$null,$profile.Input,$voice,0,$false))
    $micDraft = [IO.File]::ReadAllText($owned)
    Assert ($micDraft.Contains($voice.Render())) 'voice preset'
    Assert (($micDraft -split 'Device: ')[1] -eq ($base -split 'Device: ')[1]) 'mic preview preserves playback'
    Assert (!$micDraft.Contains('HP Fc')) 'mic highpass toggle'
    $preset=[RazerBatteryTray.AudioCurve].GetMethod('MicrophonePreset',[Reflection.BindingFlags]'NonPublic,Static')
    $voices=foreach ($i in 0..2){$preset.Invoke($null,@($i)).Render()}
    Assert (($voices | Sort-Object -Unique).Count -eq 3) 'distinct voices'
    $trial=$serializer.Deserialize([IO.StringReader]::new($buffer.ToString().Replace('<NoiseMode>1</NoiseMode>','<HighPass>true</HighPass>')))
    Assert ($trial.NoiseMode -eq 1) 'legacy high pass'
    $trial.Enabled=$true
    $trial.Playback=$eq
    $trial.Recording=$voice
    $variants=foreach ($mode in 0..3) {
        $trial.NoiseMode=$mode
        [void]$listen.Invoke($session,@($profile.Output,$null,$profile.Input,$voice,$mode,$false))
        $preview=[IO.File]::ReadAllText($owned)
        Assert ($preview -ceq $trial.Render(-1)) "preview matches saved filters $mode"
        $xml=[IO.StringWriter]::new()
        $serializer.Serialize($xml,$trial)
        Assert ($serializer.Deserialize([IO.StringReader]::new($xml.ToString())).NoiseMode -eq $mode) 'noise roundtrip'
        $preview
    }
    Assert ($variants.Count -eq 4 -and ($variants | Sort-Object -Unique).Count -eq 4) 'distinct filters'
    Assert ($variants[1].Contains('HP Fc 80 Hz') -and $variants[1].Contains('HS Fc 8000 Hz Gain -2 dB')) 'light'
    Assert ($variants[2].Contains('HP Fc 125 Hz') -and $variants[2].Contains('HS Fc 6000 Hz Gain -6 dB')) 'medium'
    Assert ($variants[3].Contains('HP Fc 180 Hz') -and $variants[3].Contains('HS Fc 4200 Hz Gain -12 dB')) 'strong'
    $trial.NoiseMode=4
    Reject { $trial.Render(-1) }
    $restore.Invoke($session,@())
    Assert ([IO.File]::ReadAllText($owned) -ceq $base) 'close restores original'
    Assert ((Get-FileHash $main).Hash -eq $mainHash) 'never change main config'
    [IO.File]::WriteAllText($owned,'unrelated config')
    Reject { $restore.Invoke($session,@()) }
    Reject { $write.Invoke($null,@($dir.ToString(),$game.ToString())) }
    Assert ([IO.File]::ReadAllText($owned) -eq 'unrelated config') 'collision'
    # Build the launch command without executing the elevated device selector.
    $selector = [RazerBatteryTray.HeadsetAudioForm].GetMethod('SelectorStartInfo',[Reflection.BindingFlags]'NonPublic,Static')
    $install = Join-Path $dir 'Custom APO'
    $plugins = Join-Path $install 'qt\platforms'
    $exe = Join-Path $install 'DeviceSelector.exe'
    $dll = Join-Path $plugins 'qwindows.dll'
    $null = [IO.Directory]::CreateDirectory($plugins)
    try {
        Reject { $selector.Invoke($null,@($install.ToString())) }
        [IO.File]::WriteAllText($exe,'')
        Reject { $selector.Invoke($null,@($install.ToString())) }
        [IO.File]::WriteAllText($dll,'')
        $start = $selector.Invoke($null,@($install.ToString()))
        Assert ($start.FileName -eq $exe -and $start.WorkingDirectory -eq $install) 'selector working directory'
        Assert ($start.UseShellExecute -and $start.Arguments -eq ('-platformpluginpath "'+$plugins+'"')) 'Qt plugin path'
    } finally {
        [IO.File]::Delete($dll)
        [IO.File]::Delete($exe)
        [IO.Directory]::Delete($plugins)
        [IO.Directory]::Delete((Join-Path $install 'qt'))
        [IO.Directory]::Delete($install)
    }
} finally {
    foreach ($item in Get-ChildItem -LiteralPath $dir -File) { Remove-Item -LiteralPath $item.FullName }
    Remove-Item -LiteralPath $dir
}
Write-Host 'PASS headset audio'
