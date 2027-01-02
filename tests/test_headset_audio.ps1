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
$profile.NoiseMode=0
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
Assert (!$base.Contains('Device: all') -and !$base.Contains('HP Fc')) 'isolated endpoint'
$diag = [RazerBatteryTray.HeadsetProfile].Assembly.GetType('RazerBatteryTray.ApoDiagnostics')
$packCheck=$diag.GetMethod('IsVoiceClarity',[Reflection.BindingFlags]'NonPublic,Static')
Assert ($packCheck.Invoke($null,@('SWD\DRIVERENUM\{fixture}#VocaEffectPack&1&0'))) 'detect Voice Clarity override'
Assert (-not $packCheck.Invoke($null,@(''))) 'default device effects'
Assert (-not $packCheck.Invoke($null,@('SWD\DRIVERENUM\{fixture}#OtherEffectPack&1&0'))) 'unrelated effect pack'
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
    $previewType=$audio.Assembly.GetType('RazerBatteryTray.MicPreviewFilter')
    $process=$previewType.GetMethod('Process')
    function Measure-LocalTone($curve,[int]$mode,[int]$hz){
        $filter=[Activator]::CreateInstance($previewType,@($curve,$mode))
        $tone=[int16[]]::new(9600)
        for($j=0;$j -lt $tone.Length;$j++){ $tone[$j]=4000*[Math]::Sin(2*[Math]::PI*$hz*$j/48000) }
        $null=$process.Invoke($filter,@($tone,$tone.Length))
        $sum=0.0
        for($j=4800;$j -lt $tone.Length;$j++){ $sum+=[double]$tone[$j]*$tone[$j] }
        return [Math]::Sqrt($sum/4800)
    }
    $flat=[RazerBatteryTray.AudioCurve]::Preset(0)
    $rms=Measure-LocalTone $flat 0 80
    Assert ([Math]::Abs($rms-2828) -lt 2) 'flat local preview is unity'
    $clear=[RazerBatteryTray.AudioCurve]::VoicePreset()
    Assert ((Measure-LocalTone $clear 0 4000) -gt 3*(Measure-LocalTone $clear 0 125)) 'clear voice changes the local spectrum'
    $failure=$monitor.GetMethod('Failure',[Reflection.BindingFlags]'NonPublic,Static')
    $unregistered=$failure.Invoke($null,@('麦克风',[int]0x80040154))
    Assert ($unregistered -match '麦克风.*80040154.*未注册' -and $unregistered -notmatch '独占') 'registration failure is distinct from exclusive access'
    Assert ($failure.Invoke($null,@('耳机',[int]0x8889000A)) -match '耳机.*占用') 'report busy playback endpoint'
    $window=$monitor.GetNestedType('LevelWindow',[Reflection.BindingFlags]'NonPublic')
    $level=[Activator]::CreateInstance($window,$true)
    $privateInstance=[Reflection.BindingFlags]'NonPublic,Instance'
    $add=$window.GetMethod('Add',$privateInstance)
    $db=$window.GetField('TenthsDb',$privateInstance)
    $samples=[int16[]](@(10000,-10000)*14400)
    $add.Invoke($level,@($samples,28800,$false))
    $before=$db.GetValue($level)
    $samples=[int16[]](@(631,-631)*14400)
    $add.Invoke($level,@($samples,28800,$false))
    Assert ([Math]::Abs(($db.GetValue($level)-$before)+240) -le 1) 'monitor measures 24 dB input drop'
    $add.Invoke($level,@($samples,28800,$true))
    Assert ($db.GetValue($level) -eq -1200) 'silent packets never reuse old samples'
    $retry=$audio.Assembly.GetType('RazerBatteryTray.HeadsetAudioForm').GetMethod('NeedsCaptureRetry',[Reflection.BindingFlags]'NonPublic,Static')
    Assert ($retry.Invoke($null,@([double]0.2,$false))) 'near-zero change triggers reopen'
    Assert (-not $retry.Invoke($null,@([double]0,$true))) 'only one reopen per measurement'
    Assert (-not $retry.Invoke($null,@([double]-24,$false))) 'expected attenuation needs no reopen'
    $sessionStub=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($monitor)
    $field=$monitor.GetField('InputLevel',$privateInstance)
    $field.SetValue($sessionStub,$level)
    $monitor.GetMethod('RefreshCapture',$privateInstance).Invoke($sessionStub,@())
    $fresh=$field.GetValue($sessionStub)
    $add.Invoke($level,@($samples,28800,$false))
    Assert ($window.GetField('Completed',$privateInstance).GetValue($fresh) -eq 0) 'old stream cannot populate retry measurement'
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
    $compareMic = $voice.GetType().GetMethod('MicComparison',$flags)
    $dry = $compareMic.Invoke($voice,@($false))
    $quiet = $compareMic.Invoke($voice,@($true))
    Assert ($dry.Preamp -eq -5 -and ($dry.Gains | Where-Object {$_ -ne 0}).Count -eq 0) 'mic bypass keeps headroom'
    Assert ($quiet.Preamp -eq -29 -and ($quiet.Gains -join ',') -eq ($voice.Gains -join ',')) 'mic test attenuates without changing curve'
    $listen.Invoke($session,@($profile.Output,$null,$profile.Input,$quiet,0,$false))
    $attenuated = [IO.File]::ReadAllText($owned)
    Assert ($attenuated.Contains("Preamp: -29 dB") -and !$attenuated.Contains("HP Fc")) "mic test without old filters"
    Assert (($attenuated -split 'Device: ')[1] -eq ($base -split 'Device: ')[1]) 'mic test leaves output unchanged'
    $listen.Invoke($session,@($profile.Output,$null,$profile.Input,$dry,0,$false))
    Assert (![IO.File]::ReadAllText($owned).Contains('HP Fc')) 'mic bypass removes noise filter'
    $listen.Invoke($session,@($profile.Output,$null,$profile.Input,$voice,0,$false))
    $micDraft = [IO.File]::ReadAllText($owned)
    Assert ($micDraft.Contains($voice.Render())) 'voice preset'
    Assert (($micDraft -split 'Device: ')[1] -eq ($base -split 'Device: ')[1]) 'mic preview preserves playback'
    Assert (!$micDraft.Contains('HP Fc')) 'mic highpass toggle'
    $preset=[RazerBatteryTray.AudioCurve].GetMethod('MicrophonePreset',[Reflection.BindingFlags]'NonPublic,Static')
    $voices=foreach ($i in 0..2){$preset.Invoke($null,@($i)).Render()}
    Assert (($voices | Sort-Object -Unique).Count -eq 3) 'distinct voices'
    $trial=$serializer.Deserialize([IO.StringReader]::new($buffer.ToString().Replace('<NoiseMode>0</NoiseMode>','<HighPass>true</HighPass>')))
    Assert ($trial.NoiseMode -eq 0) 'legacy switch safely disabled'
    foreach ($legacyMode in 1..6) {
        $oldXml=$buffer.ToString().Replace('<NoiseMode>0</NoiseMode>',"<NoiseMode>$legacyMode</NoiseMode>")
        Assert ($serializer.Deserialize([IO.StringReader]::new($oldXml)).NoiseMode -eq 0) 'retired filters never select AI'
    }
    $trial.Playback=$eq
    $trial.Recording=$voice
    $off=$trial.Render(-1)
    Assert ($off -ceq $micDraft) 'disabled noise leaves voice EQ intact'
    $trial.Recording=$dry
    $bypassed=$trial.Render(-1)
    $trial.Recording=$voice
    $trial.NoiseMode=7
    $xml=[IO.StringWriter]::new()
    $serializer.Serialize($xml,$trial)
    Assert ($serializer.Deserialize([IO.StringReader]::new($xml.ToString())).NoiseMode -eq 7) 'AI mode keeps old ids reserved'
    $rn=$audio.Assembly.GetType('RazerBatteryTray.RnNoise')
    $installer=$audio.Assembly.GetType('RazerBatteryTray.RnNoiseInstaller')
    $extract=$installer.GetMethod('Extract',$static)
    $writeNew=$installer.GetMethod('WriteNew',$static)
    Reject { $extract.Invoke($null,(,[byte[]]@(1,2,3))) }
    $staged=Join-Path $dir 'rn-install-test.tmp'
    Reject { $writeNew.Invoke($null,@($staged.ToString(),[byte[]]@(0,1,2))) }
    Assert (!(Test-Path $staged)) 'invalid DLL cannot be staged'
    if ($env:FERRISPULSE_TEST_RNZIP) {
        $archive=[IO.File]::ReadAllBytes($env:FERRISPULSE_TEST_RNZIP)
        $plugin=$extract.Invoke($null,(,$archive))
        $writeNew.Invoke($null,@($staged.ToString(),$plugin))
        Assert ((Get-FileHash $staged).Hash -eq '02A4717D1D1B5140A7B1ED4D64D2FBED4AF8838249F6777DB5DF183511928CB6') 'pinned mono VST2'
        Reject { $writeNew.Invoke($null,@($staged.ToString(),$plugin)) }
        $archive[100]=$archive[100] -bxor 1
        Reject { $extract.Invoke($null,(,$archive)) }
        'PASS RNNoise installer'
    }
    $available=$rn.GetMethod('Available',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@())
    if($available) {
        $ai=$trial.Render(-1)
        Assert (($ai -split 'Device: ')[1] -ceq ($off -split 'Device: ')[1]) 'RNNoise never on playback'
        Assert (($ai -split 'Device: ')[2].Contains('VSTPlugin: Library FerrisPulse_RNNoise_mono_1_22.dll')) 'fixed microphone VST'
        Assert (!$ai.Contains('HP Fc')) 'AI excludes static wind filters'
        $listen.Invoke($session,@($profile.Output,$null,$profile.Input,$voice,7,$false))
        Assert ([IO.File]::ReadAllText($owned) -ceq $ai) 'live matches saved AI'
        $listen.Invoke($session,@($profile.Output,$null,$profile.Input,$voice,0,$false))
        Assert (![IO.File]::ReadAllText($owned).Contains('VSTPlugin:')) 'bypass removes plugin'
        if ($env:FERRISPULSE_TEST_RNNOISE -eq '1') {
            $hostType=$audio.Assembly.GetType('RazerBatteryTray.RnNoisePreview')
            $runPlugin=$hostType.GetMethod('Process',$privateInstance)
            foreach ($size in 480,720) {
                $fx=[Activator]::CreateInstance($hostType,$true)
                try {
                    $random=[Random]::new(42)
                    $noiseEnergy=0.0
                    $sweepEnergy=0.0
                    for ($packet=1;$packet -le 320;$packet++) {
                        $samples=[int16[]]::new($size)
                        for ($i=0;$i -lt $size;$i++) {
                            if ($packet -le 150) { $samples[$i]=$random.Next(-3000,3001) }
                            else {
                                $time=(($packet-151)*$size+$i)/48000.0
                                $samples[$i]=26000*[Math]::Sin([Math]::PI*10000*$time*$time)
                            }
                        }
                        $null=$runPlugin.Invoke($fx,@($samples,$size))
                        if ($packet -gt 150) { foreach ($v in $samples) { $sweepEnergy+=[double]$v*$v } }
                        elseif ($packet -gt 100) { foreach ($v in $samples) { $noiseEnergy+=[double]$v*$v } }
                    }
                    Assert ($noiseEnergy -lt 5e9 -and $sweepEnergy -gt 1e8) 'RNNoise attenuates noise without muting all synthetic input'
                } finally { $fx.Dispose() }
            }
            'PASS RNNoise native preview'
        }
    } else { Reject { $trial.Render(-1) } }
    $restore.Invoke($session,@())
    Assert ([IO.File]::ReadAllText($owned) -ceq $base) 'close restores original'
    Assert ((Get-FileHash $main).Hash -eq $mainHash) 'never change main config'
    # A shared reader can block replacement without blocking a read.
    Add-Type -TypeDefinition @'
using System.IO;
using System.Threading;
public static class TemporaryEqReader {
    public static void Hold(string path) {
        FileStream file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(30); file.Dispose(); });
    }
}
'@
    $micArgs=@($profile.Output,$null,$profile.Input,$voice,0,$false)
    [TemporaryEqReader]::Hold($owned)
    $listen.Invoke($session,$micArgs)
    Assert ([IO.File]::ReadAllText($owned) -ceq $off) 'recover after short read lock'
    $held=[IO.File]::Open($owned,'Open','Read','Read')
    try {
        $micArgs[3]=$dry
        $busy=$false
        try { $listen.Invoke($session,$micArgs) } catch {
            $busy=$_.Exception.InnerException.GetType().Name -eq 'BusyConfig'
        }
        Assert $busy 'persistent sharing violation reported separately'
        Assert ([IO.File]::ReadAllText($owned) -ceq $off) 'retain prior preview during contention'
    } finally { $held.Dispose() }
    $listen.Invoke($session,$micArgs)
    Assert ([IO.File]::ReadAllText($owned) -ceq $bypassed) 'resume after lock'
    [TemporaryEqReader]::Hold($owned)
    $restore.Invoke($session,@())
    Assert ([IO.File]::ReadAllText($owned) -ceq $base) 'restore after transient lock'
    $lf=$base.Replace("`r`n","`n")
    [IO.File]::WriteAllText($owned,$lf)
    $other=$sessionType.GetConstructors($flags)[0].Invoke(@($dir.ToString()))
    $listen.Invoke($other,$micArgs)
    $restore.Invoke($other,@())
    Assert ([IO.File]::ReadAllText($owned) -ceq $lf) 'preserve LF when closing'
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
