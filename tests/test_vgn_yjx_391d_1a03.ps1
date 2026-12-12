# ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
# VGN 蜻蜓 3 Pro (391D:1A03) 易捷讯 Yjx 通道回归测试。
#
# 回归的 BUG：v2.2.0 之后的新版本仅扫描 CompX 0x3554 通道，391D:1A03 的
# FF01/0010 65 字节易捷讯端点不再进入设备列表，导致蜻蜓 3 Pro 整机失联。
# 修复：VgnDeviceHelper 恢复 Yjx 扫描与 VGN:391D:xxxx DeviceId，
#       并由 BuiltInDrivers.VgnYjxMouseDriver 精确接管 (VID 0x391D / PID 0x1A03)。
#
# 零实机 I/O：全部为离线回放断言（私有报文构造 + 反射契约 + 驱动仲裁）。

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
. (Join-Path $PSScriptRoot "..\tools\TestHarness.ps1")

$asm = Load-FerrisPulseAssembly
$BF = [System.Reflection.BindingFlags]"Public,NonPublic,Static"

Invoke-TestCase "VgnYjx.IdentityAndModelMapping" {
    $tHelper = $asm.GetType("RazerBatteryTray.VgnDeviceHelper", $true)
    $isYjx = $tHelper.GetMethod("IsYjxDevice", $BF)
    Assert-True ([bool]$isYjx.Invoke($null, @("VGN:391D:1A03"))) "VGN:391D:1A03 is Yjx"
    Assert-True ([bool]$isYjx.Invoke($null, @("HID:391D:1A03"))) "HID:391D:1A03 is Yjx"
    Assert-True (-not [bool]$isYjx.Invoke($null, @("VGN:3554:FB3E"))) "CompX 0x3554 is not Yjx"
    Assert-True (-not [bool]$isYjx.Invoke($null, @($null))) "null is not Yjx"

    $getName = $tHelper.GetMethod("GetModelName", $BF)
    Assert-Equal "VGN Dragonfly 3 Pro" ([string]$getName.Invoke($null, @([int]0x1A03, $null, [int]0, [int]0))) "PID 0x1A03 model name"

    $getRates = $tHelper.GetMethod("GetSupportedPollingRatesForModel", $BF)
    $rates = [int[]]$getRates.Invoke($null, @([int]0x1A03, "VGN Dragonfly 3 Pro"))
    Assert-Equal 7 $rates.Length "0x1A03 7 polling rates"
    Assert-Equal "125,250,500,1000,2000,4000,8000" ($rates -join ",") "0x1A03 includes 8000Hz"
}

Invoke-TestCase "VgnYjx.RateCodeAndProfileFrame" {
    $tHelper = $asm.GetType("RazerBatteryTray.VgnDeviceHelper", $true)
    $codeToHz = $tHelper.GetMethod("YjxRateCodeToHz", $BF)
    $hzToCode = $tHelper.GetMethod("YjxHzToRateCode", $BF)

    Assert-Equal 125 ([int]$codeToHz.Invoke($null, @([int]1))) "code 1 -> 125"
    Assert-Equal 1000 ([int]$codeToHz.Invoke($null, @([int]4))) "code 4 -> 1000"
    Assert-Equal 2000 ([int]$codeToHz.Invoke($null, @([int]5))) "code 5 -> 2000"
    Assert-Equal 8000 ([int]$codeToHz.Invoke($null, @([int]7))) "code 7 -> 8000"
    Assert-Equal 1000 ([int]$codeToHz.Invoke($null, @([int]0))) "unknown code -> 1000"

    Assert-Equal 1 ([int]$hzToCode.Invoke($null, @([int]125))) "125 -> code 1"
    Assert-Equal 7 ([int]$hzToCode.Invoke($null, @([int]8000))) "8000 -> code 7"
    Assert-Equal 0 ([int]$hzToCode.Invoke($null, @([int]750))) "unsupported 750 -> 0"

    $build = $tHelper.GetMethod("BuildYjxSetProfile", $BF)
    [byte[]]$profile = New-Object byte[] 46
    $profile[2] = 7      # 回报率 8000Hz
    $profile[4] = 3      # 激活档位 3
    $profile[5] = 0x40   # 1600 DPI 低字节
    $profile[6] = 0x06
    $buildArgs = New-Object object[] 1
    $buildArgs[0] = $profile
    $frame = [byte[]]$build.Invoke($null, $buildArgs)
    Assert-Equal 65 $frame.Length "frame length 65"
    Assert-Equal 0 ([int]$frame[0]) "report id 0"
    Assert-Equal 0x55 ([int]$frame[1]) "header 0x55"
    Assert-Equal 0x0F ([int]$frame[2]) "cmd SetPerformance 0x0F"
    Assert-Equal 0x2E ([int]$frame[5]) "profile length 46"
    Assert-Equal 7 ([int]$frame[11]) "rate code at profile[2]"
    Assert-Equal 3 ([int]$frame[13]) "active stage at profile[4]"
    Assert-Equal 0x40 ([int]$frame[14]) "stage1 dpi low at profile[5]"
}

Invoke-TestCase "VgnYjx.DriverArbitration" {
    $tBuiltIn = $asm.GetType("RazerBatteryTray.BuiltInDrivers", $true)
    $tBuiltIn.GetMethod("EnsureRegistered").Invoke($null, @()) | Out-Null
    $tReg = $asm.GetType("RazerBatteryTray.HardwareDriverRegistry", $true)
    $tInfo = $asm.GetType("RazerBatteryTray.MouseBatteryInfo", $true)
    $tCat = $asm.GetType("RazerBatteryTray.DeviceCategory", $true)

    $dev = [Activator]::CreateInstance($tInfo)
    $dev.DeviceId = "VGN:391D:1A03"
    $dev.HardwareFingerprint = "HID:391D:1A03"
    $dev.Brand = "VGN"
    $dev.Category = [Enum]::Parse($tCat, "Mouse")
    $res = $tReg.GetMethod("ResolveDriver").Invoke($null, @($dev))
    Assert-True ($null -ne $res) "Yjx driver resolved"
    Assert-Equal "BuiltIn:VgnYjx" $res.DriverId "391D:1A03 -> BuiltIn:VgnYjx"

    $tReg.GetMethod("EnsureCapabilitiesInitialized").Invoke($null, @($dev)) | Out-Null
    Assert-True $dev.Capabilities.SupportsBattery "SupportsBattery"
    Assert-True $dev.Capabilities.SupportsDpi "SupportsDpi"
    Assert-True $dev.Capabilities.SupportsDpiStages "SupportsDpiStages"
    Assert-True $dev.Capabilities.SupportsPollingRate "SupportsPollingRate"
    Assert-True ($dev.Capabilities.SupportedPollingRates -contains 8000) "capabilities include 8000Hz"

    # 同 VID 的 V108 键盘 (391D:2A02) 绝不能被鼠标 Yjx 驱动抢单
    $kb = [Activator]::CreateInstance($tInfo)
    $kb.DeviceId = "VGN:391D:2A02"
    $kb.HardwareFingerprint = "HID:391D:2A02"
    $kb.Brand = "VGN"
    $kb.Category = [Enum]::Parse($tCat, "Keyboard")
    $kbRes = $tReg.GetMethod("ResolveDriver").Invoke($null, @($kb))
    $kbDriverId = if ($null -ne $kbRes) { [string]$kbRes.DriverId } else { "" }
    Assert-True ($kbDriverId -ne "BuiltIn:VgnYjx") "V108 keyboard not claimed by Yjx mouse driver"
}
