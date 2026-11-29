# tests/test_panel_refresh_single_shot.ps1
# 验证：一次托盘双击只发起一次全量刷新（A: 在途闸门 + B: 双维节流）
# 断言口径：
#   1) ShouldStartPanelRefresh 是纯判定函数，三档闸门逐条可断言；
#   2) 双击的两次打开手势：第一次放行、第二次被在途闸门吞掉（不再置 pendingRescan → 不补跑）；
#   3) 双维节流：即使 refreshUiWaiting 被提前清掉，距上次"发起"仍不足 3s 时同样跳过；
#   4) 源文本契约：RequestVisibleRefresh 先记"发起时刻"再 BeginRefreshUiWait。
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "..\tools\TestHarness.ps1")

$asm = Load-FerrisPulseAssembly
$root = Get-FerrisPulseRoot
$BF = [System.Reflection.BindingFlags]"Public,NonPublic,Instance,Static"
$tMain = $asm.GetType("RazerBatteryTray.MainForm", $true)

function Read-Source([string]$rel) {
    return [System.IO.File]::ReadAllText((Join-Path $root $rel))
}

Invoke-TestCase "1. 闸门契约：字段与纯判定函数" {
    $fStarted = $tMain.GetField("lastPanelRefreshStartedUtc", $BF)
    Assert-True ($null -ne $fStarted) "lastPanelRefreshStartedUtc field exists"

    $mGate = $tMain.GetMethod("ShouldStartPanelRefresh", $BF)
    Assert-True ($null -ne $mGate) "ShouldStartPanelRefresh exists"
    Assert-Equal 0 ([int]$mGate.GetParameters().Count) "gate takes no arguments (pure predicate)"
    Assert-Equal "Boolean" $mGate.ReturnType.Name "gate returns bool"

    $form = New-SandboxMainForm -AutoStart $false
    try {
        Assert-Equal ([DateTime]::MinValue) ([DateTime]$fStarted.GetValue($form)) "started timestamp starts empty"
        # 纯函数：连续两次调用结果一致，不因读写外部状态而漂移
        $a = [bool]$mGate.Invoke($form, @())
        $b = [bool]$mGate.Invoke($form, @())
        Assert-Equal $a $b "gate is deterministic across calls"
    }
    finally { $form.Dispose() }
}

Invoke-TestCase "2. 三档闸门逐条判定" {
    $form = New-SandboxMainForm -AutoStart $false
    try {
        $mGate = $tMain.GetMethod("ShouldStartPanelRefresh", $BF)
        $fWaiting = $tMain.GetField("refreshUiWaiting", $BF)
        $fApplied = $tMain.GetField("lastRefreshAppliedUtc", $BF)
        $fStarted = $tMain.GetField("lastPanelRefreshStartedUtc", $BF)

        $reset = {
            $fWaiting.SetValue($form, $false)
            $fApplied.SetValue($form, [DateTime]::MinValue)
            $fStarted.SetValue($form, [DateTime]::MinValue)
        }

        # ① 全空 → 放行（冷启动首个打开）
        & $reset
        Assert-True ([bool]$mGate.Invoke($form, @())) "all stale -> allow"

        # ② 已有刷新在等待 → 拒绝
        & $reset
        $fWaiting.SetValue($form, $true)
        Assert-True (-not [bool]$mGate.Invoke($form, @())) "waiting -> deny"

        # ③ 距上次落地 1s → 拒绝
        & $reset
        $fApplied.SetValue($form, [DateTime]::UtcNow.AddSeconds(-1))
        Assert-True (-not [bool]$mGate.Invoke($form, @())) "applied 1s ago -> deny"

        # ④ 距上次发起 1s（落地早已过期）→ 拒绝：第二维独立生效
        & $reset
        $fApplied.SetValue($form, [DateTime]::UtcNow.AddSeconds(-30))
        $fStarted.SetValue($form, [DateTime]::UtcNow.AddSeconds(-1))
        Assert-True (-not [bool]$mGate.Invoke($form, @())) "started 1s ago -> deny even if applied is stale"

        # ⑤ 两者都超过节流窗 → 放行
        & $reset
        $fApplied.SetValue($form, [DateTime]::UtcNow.AddSeconds(-10))
        $fStarted.SetValue($form, [DateTime]::UtcNow.AddSeconds(-10))
        Assert-True ([bool]$mGate.Invoke($form, @())) "both older than window -> allow"
    }
    finally { $form.Dispose() }
}

Invoke-TestCase "3. 双击序列：第一次放行，第二次被吞掉" {
    $form = New-SandboxMainForm -AutoStart $false
    try {
        $mGate = $tMain.GetMethod("ShouldStartPanelRefresh", $BF)
        $mBegin = $tMain.GetMethod("BeginRefreshUiWait", $BF)
        $mApplied = $tMain.GetMethod("MarkRefreshAppliedOnUi", $BF)
        $fWaiting = $tMain.GetField("refreshUiWaiting", $BF)
        $fApplied = $tMain.GetField("lastRefreshAppliedUtc", $BF)
        $fStarted = $tMain.GetField("lastPanelRefreshStartedUtc", $BF)

        $fWaiting.SetValue($form, $false)
        $fApplied.SetValue($form, [DateTime]::MinValue)
        $fStarted.SetValue($form, [DateTime]::MinValue)

        # 手势 1（Click → ToggleWindow → ShowWindow）
        Assert-True ([bool]$mGate.Invoke($form, @())) "first gesture proceeds"
        $fStarted.SetValue($form, [DateTime]::UtcNow)   # 与 RequestVisibleRefresh 同步的记账
        $mBegin.Invoke($form, @())

        # 手势 2（DoubleClick → ShowWindow，约 150-400ms 后）：必须被吞掉
        Assert-True (-not [bool]$mGate.Invoke($form, @())) "second gesture suppressed in-flight"

        # 首轮落地：waiting 被清空，但"距上次发起"仍不足 3s → 后续连击依旧被挡
        $mApplied.Invoke($form, @())
        Assert-True (-not [bool]$fWaiting.GetValue($form)) "waiting cleared on landing"
        Assert-True (-not [bool]$mGate.Invoke($form, @())) "post-landing burst still throttled by started-at"

        # 越过节流窗后自然恢复
        $fStarted.SetValue($form, [DateTime]::UtcNow.AddSeconds(-5))
        $fApplied.SetValue($form, [DateTime]::UtcNow.AddSeconds(-5))
        Assert-True ([bool]$mGate.Invoke($form, @())) "recovers after throttle window"
    }
    finally { $form.Dispose() }
}

Invoke-TestCase "4. 源文本契约：闸门前置 + 先记账后等结果" {
    $src = Read-Source "src\UI\Forms\MainForm.RefreshUi.cs"

    # ① 面板打开路径必须先过 ShouldStartPanelRefresh
    Assert-True ($src.Contains("if (!ShouldStartPanelRefresh()) return;")) "panel-open path gated"
    # ② 记账语句位于 BeginRefreshUiWait 之前（否则等待标志会先被抬起，第二维永远读不到）
    $iStamp = $src.IndexOf("lastPanelRefreshStartedUtc = DateTime.UtcNow;")
    $iWait = $src.IndexOf("BeginRefreshUiWait();")
    Assert-True ($iStamp -gt 0) "started-at is recorded in RequestVisibleRefresh"
    Assert-True ($iWait -gt 0) "BeginRefreshUiWait is called"
    Assert-True ($iStamp -lt $iWait) "started-at recorded before entering the wait"
    # ③ 只在非 Suppressed 时记账（被抑制的请求不会落地，也不该占用节流窗）
    Assert-True ($src.Contains("!= RefreshOutcome.Suppressed")) "started-at only recorded for deliverable requests"
}
