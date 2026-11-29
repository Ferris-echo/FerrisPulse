# 📘 FerrisPulse · 灵脉 智能体实战操作与接力维护手册 (Agent Operational Handbook)

> **致所有接手本项目的 AI Agent 伙伴**：  
> 本手册仅保留**跨模块的通用架构原则、通用硬件避坑共性规律、社区贡献融合规范与版本发布 SOP**，避免具体单品字节表稀释你的上下文注意力。  
> - **各品牌具体 HID 报文偏移字典**：请仅在修改特定品牌底层协议时，按需查阅 👉 **[docs/HARDWARE_PROTOCOLS.md](file:///D:/FerrisPulse%20%C2%B7%20%E7%81%B5%E8%84%89/docs/HARDWARE_PROTOCOLS.md)**  
> - **FDAS v2.0 / `.fp-driver.cs` 扩展包规范**：请按需查阅 👉 **[docs/ADAPTER_SPECIFICATION.md](file:///D:/FerrisPulse%20%C2%B7%20%E7%81%B5%E8%84%89/docs/ADAPTER_SPECIFICATION.md)**

---

## 1. 模块分层与核心架构

严禁单文件巨石化，所有代码严格遵守分层：
- `src/Core/`: 底层 Win32 P/Invoke (`NativeMethods.cs`)、注册表持久化 (`ConfigManager.cs`)、双通道自启动 (`StartupManager.cs`)、微表达式引擎 (`ExpressionEvaluator.cs`)、程序入口 (`Program.cs`)。
- `src/Hardware/`:
  - **统一插件与指令总线层**：`IHardwareDriver.cs`, `HardwareDriverBase.cs`, `HardwareDriverRegistry.cs`, `HardwareCommandBus.cs`, `DriverStateStore.cs`, `BuiltInDrivers.cs`, `CsScriptDriverLoader.cs`, `FdasRuntimeHelper.cs`, `BuiltInPackageExporter.cs`。
  - **品牌协议实现层**：各品牌 `*DeviceHelper.cs` 与通用传输层 `HidTransport.cs`。
- `src/Models/`: 强类型数据模型 (`MouseBatteryInfo.cs`, `DeviceCapabilities.cs`, `CustomDeviceAction.cs`, `FdasAdapterDefinition.cs` 等)。
- `src/Services/`: 全屏游戏探测 (`AutoGameManager.cs`)、自更新 (`UpdateManager.cs`)、音效反馈 (`SoundFeedbackService.cs`)。
- `src/UI/`: `Forms/MainForm.*.cs` 主窗体分部类体系、对话框 (`AddDeviceWizardForm.cs`, `ImportAdapterDialog.cs`, `DpiManagementDialog.cs`, `DpiOsdForm.cs`) 与自定义控件。

---

## 2. 环境锚定与开发终端指令集

- **唯一合法工作区**：`D:\FerrisPulse · 灵脉\`
- **常用指令**：
  - **原生编译**：`Stop-Process -Name "FerrisPulse" -Force -ErrorAction SilentlyContinue; cmd.exe /c "build.bat"`
  - **全量回归测试**：`powershell -ExecutionPolicy Bypass -File tools/run_all_tests.ps1`
  - **BOM 与换行符校准**：`python tools/ensure_boms_safe.py`
  - **全自动双平台发布**：`powershell -ExecutionPolicy Bypass -File tools/publish_release.ps1 -Version "X.Y.Z"`
- **平台路径注入避坑**：若 `run_command` 因中文/中点路径抛出 `/"D:/FerrisPulse · 灵脉": no such directory`，严禁盲目死循环重试，立即引导用户在本地终端或双击 `build.bat` 编译。

---

## 3. 全局架构与硬件避坑十大通用共性法则

### 3.1 C# 5.0 语法与 UTF-8 BOM 铁律
- 编译器锁定 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (`/codepage:65001`)。
- 严禁 C# 6.0+ 语法（禁止 `$"..."` 插值、`?.` 空条件、`nameof`、`out var`、`=>` 表达式属性）。
- 所有 `.cs`, `.ps1`, `.md` 必须保存为 **UTF-8 with BOM**（修改后运行 `python tools/ensure_boms_safe.py` 防 `\r\r\n` Double-CR 与无 BOM 乱码）。

### 3.2 双模硬件扩展包与 UI 零硬编码解耦架构 (`HardwareCommandBus`)
1. **UI 层零品牌硬编码**：`MainForm.*.cs` 严禁通过 `Brand == "Razer"` 等字符串拼接判断功能开关；一律读取 `dev.Capabilities` (`SupportsDpi`, `SupportsPollingRate`, `SupportsXyIndependence`, `CustomActions`) 并通过 `HardwareCommandBus` 派发指令。
2. **三级优先级热覆盖 (`HardwareDriverRegistry`)**：
   - **Priority 300 (`*.fp-driver.cs`)**：内存动态编译的 C# 5.0 脚本驱动，支持复杂多步握手与状态机。
   - **Priority 200 (`*.fp-adapter.json`)**：FDAS v2.0 声明式扩展包，支持多 PID `devices` 矩阵、`setStagesTxTemplate` 与 `customActions`。
   - **Priority 100 (`BuiltInDrivers`)**：内置驱动插件集，支持被同 `DriverId` 或同 `VID:PID` 的外部包无缝热覆盖。
3. **按物理指纹细粒度互斥锁**：`HardwareCommandBus.GetDeviceLock` 按 `VID:PID` 加锁，防止 50ms 高频 `FastQueryDpi` 与后台电量轮询并发交错。
4. **外置包精确端点归属**：脚本必须先完成身份校验，再通过 `ClaimedDevicePaths` 发布精确路径，内置驱动打开句柄前跳过已接管端点；仅靠最终列表去重不能避免重复协议访问。普通扫描与设备向导共用 `HardwareDriverRegistry.ScanSyncRoot` 扫描锁，每轮先暂存结果，回调异常不发布半份结果，显式空路径数组不能回退到 `HardwareId`。
5. **脚本实例寿命与同款设备隔离**：`CsScriptDriverLoader.Cache.cs` 按完整源码复用已编译实例，改变或删除脚本时仅撤销原实例。`VID/PID`/槽位不是物理唯一键，端点状态与命令路由必须包含完整 HID 路径，跨传输已确认关系通过 `PhysicalUnitId` 独立维护。

### 3.3 原生 DWM 弹窗动效、抗白框与坐标绝对记忆
1. **严禁 `AnimateWindow` 与 `Minimized` 隐藏**：`AnimateWindow` 会在深色模式下闪现白框；`Minimized` 会导致还原时从底栏飞出。
2. **标准唤醒范式 (`this.RecreateHandle()`)**：主窗体从托盘唤醒时调用 `this.RecreateHandle()` 重置 DWM 呈现状态机，随后 `RestoreWindowPosition()` 锁定原位坐标并 `this.Show()`，配合拦截 `WM_ERASEBKGND` 返回 `(IntPtr)1`，实现零白框、原生 DWM 居中微光展开。

### 3.4 硬件 HID 通信八大共性避坑准则（血泪沉淀）
1. **键盘 0 权限握手**：Windows 内核对键盘集合 (`\kbd` 或 `UsagePage 0x01 / Usage 0x06`) 实施防监听独占锁，传 `GENERIC_READ` 必报 `Access Denied (5)`。打开键盘或特征查询句柄必须优先传 **`0` 权限 (`FILE_READ_ATTRIBUTES`)**。
2. **内置设备过滤 (`IsInternalHidDevice`)**：笔记本内置 `HIDI2C Device` / `I2C HID` / `ACPI\HTIX` 触控板在通用 HID 扫描与自定义配置加载时必须双重过滤，防止误判为无线键盘。
3. **同厂公版 VID 必须用精确端点四元组隔离**：多个品牌/品类常共享公版 VID（如 CompX `0x3554` 同时用于 17 字节 VGN 鼠标与 20 字节 CompX 公版键盘）。严禁仅凭 `VID` 或宽松的 `ReportLength >= 17` 匹配，必须联合校验 **`VID + PID + UsagePage/Usage + 精确 Input/OutputReportLength`**。
   - **四元组仍然同质时，禁止把 PID 等同某个品牌**：CompX 公版 `3554:FA09` 被 MCHOSE G75 PRO / KZZI K75 / LEOBOG Hi98 Pro / MARVO / AULA / YUNZII 共用，产品串恒为 `2.4G Wireless Receiver`、端点恒为 `FF02/0002` 20/20、`0x4A` 电量帧逐字节同质。品牌归属只能读固件 `0x05` 状态帧的 `RX[5]` 子型号字节（`0x02`=KZZI K75；`0x03` 被 LEOBOG 与狼蛛 AULA 共用，故除 `0x02` 外一律中性名 `CompX 2.4G 无线键盘`，严禁猜测）。实现见 `CompxFa09KeyboardHelper.cs`，细则见 `docs/HARDWARE_PROTOCOLS.md` 1.5.1。
   - **同一公版 PID 的多个 Helper 必须在 `HardwareDriverRegistry.RequiresStrictIdentity` 登记**：否则仅凭 `MatchesVidPid` 的首个驱动会吞掉其它品牌卡片（KZZI K75 与 CompX 公版族即为此例）。
   - **命名空间前缀表与隐藏标记**：新增品牌命名空间（如 `CompX` / `LEOBOG`）必须同步补入 `DeviceManager.GetDeviceIdVariants` 的 `commonPrefixes`，否则同一物理设备会裂成两张卡；身份被重新判定的公版设备，其隐藏标记须用 `DeviceManager.IsHiddenExplicitly`（精确键）判定，避免旧错标卡片遗留的跨命名空间变体连带隐藏新卡片。
4. **8K 接收器中断端点谨慎预排空 (`DrainReports`)**：部分仅暴露 Interrupt In/Out 端点（无 Feature Report）的 8K 接收器（如 ATK F1 Ultimate 2.0 `373B:11D9`），在 `WriteFile` 前执行 `DrainReports` 会打断接收器与鼠标的无线握手状态机，此时应直接写入查询帧并按报表头过滤响应。
5. **警惕无线链路微状态位伪装充电**：部分接收器（如宏碁 OMR331 `249A:5C2F`）响应帧中的状态字节在未插线时也会随鼠标唤醒/休眠在 `0x01/0x00` 间跳变。未证实为真实 USB 充电位前，切勿盲目绑定为 `isCharging`，以免闪电图标反复横跳。
6. **物理事实优先，严禁盲扫异构协议或虚标能力**：严禁向同一设备盲目轮番发送多套异构 Feature Report；未实机验证 DPI/回报率写指令的设备，必须显式设置 `SupportsDpi = false`、`SupportsPollingRate = false`，宁缺毋滥。
7. **同一设备双形态 PID 合并仲裁**：当同一外设在 USB 充电与 2.4G 接收器下呈现不同 PID（如 ROG PELTA 充电 `0x1B82` 与接收器 `0x1B84`）时，应合并至单一规范 `DeviceId` 呈现，避免卡片裂变或插线失联。
8. **同一设备的不同连接形态是不同身份，能力必须按形态如实分流**：同一鼠标在 2.4G 接收器 / USB 有线直连 / 蓝牙 BLE 下可能是三个互不相同的 PID，能力集完全不同（如蓝牙形态走 HID over GATT，通常**没有**厂商通道，只能读电量）。必须按实际命中的接口 PID 判定形态并如实降级能力，严禁只认一个 PID，也严禁把某形态的缓存值冒充另一形态的实时值。具体 PID 清单、端点优先级与各形态协议差异见 `docs/HARDWARE_PROTOCOLS.md`。
9. **ATK Phantom Ultimate 共享接收器 (`373B:12CD`)**：先用 BITMOUSE `0x4A` 确认下游 `CID=1 / MID=10|21`，再以 `0x07`、`0x0F` 查询电量和充电状态，遇到非匹配通知帧继续等待有效响应。

---

## 4. 社区贡献代码评估与架构融合五步守则 (Contributor Integration SOP)

当收到社区开发者提交的补丁 (`.patch`)、源码包或协议摘要时，Agent 必须按以下五步法融合：
1. **静态审计与实机帧核验**：检查贡献者提供的真实硬件抓包样本 (`TX` / `RX` Hex)、校验和公式及未完成项说明，确认无 C# 6.0+ 语法及硬编码污染。
2. **端点隔离与冲突排查**：核对新设备的 `VID:PID` 是否与现有公版方案（如 `0x3554`, `0x373B`, `0x3837`）存在共享 VID 冲突，确保在 `UniversalGamingDeviceHelper`、`GenericHidHelper` 与专属 Helper 之间建立互斥边界。
3. **模块化插件挂载**：
   - 将协议实现合入对应 `*DeviceHelper.cs`，补齐离线/休眠状态缓存（`DriverStateStore` 或专属注册表键）；
   - 若为新品牌，在 `BuiltInDrivers.cs` 中注册 `HardwareDriverBase` 派生类，并在 `DeviceManager.GetDeviceIdVariants`、`QueryAllDevices` 与 `AddDeviceWizardForm` 中挂载。
4. **独立回放测试固化**：在 `tests/` 下新增独立 PowerShell 测试脚本（使用 `[System.IO.File]::ReadAllBytes` 全内存反射加载），对贡献者捕获的真实报文（正常电量帧、充电帧、错误校验和帧、端点隔离断言）执行 100% 自动化回放验证。
5. **署名致谢与字典归档**：在代码文件头部注释、`docs/HARDWARE_PROTOCOLS.md` 及 `CHANGELOG.md` 中为贡献者妥善署名。

---

## 5. 版本发布与“本地留旧测新”标准作业程序 (Release SOP)

### 5.1 标准双平台发布四步法
1. **对齐版本号**：同步更新 `src/Properties/AssemblyInfo.cs`、`version.json` 与 `CHANGELOG.md`。
2. **纯净编译与计算 Hash**：运行 `build.bat`，计算 `FerrisPulse.exe` 的 SHA256 与文件大小写回 `version.json`。
3. **全量回归测试（一票否决）**：运行 `powershell -ExecutionPolicy Bypass -File tools/run_all_tests.ps1`，确保 100% PASS。
4. **一键发布**：运行 `powershell -ExecutionPolicy Bypass -File tools/publish_release.ps1 -Version "X.Y.Z"`。

### 5.2 发布后“本地留旧测新”铁律
- 云端发布最新版后，**本地 `src/Properties/AssemblyInfo.cs` 必须立即回滚为上一版本（如 `2.0.4.0`）并重新执行 `build.bat`**（保持未提交状态），以便用户在本地双击 `FerrisPulse.exe` 实测端到端自更新弹窗、下载校验与热替换闭环。

---

## 6. 自动化测试防锁死铁律 (Byte-Array Reflection Load)

- **严禁 `Add-Type -Path "FerrisPulse.exe"`**：会建立操作系统强互斥文件锁，导致后续 `build.bat` 报 `CS0016` 文件占用错误。
- **强制全内存反射加载**：
  ```powershell
  $bytes = [System.IO.File]::ReadAllBytes((Resolve-Path "$PSScriptRoot\..\FerrisPulse.exe").Path)
  $asm = [System.Reflection.Assembly]::Load($bytes)
  ```
- **被反射的目标方法严禁新增同名重载**：既有测试普遍用 `GetMethod(name, flags)` 按名取方法，一旦新增同名重载会抛 `AmbiguousMatchException` 导致整个测试脚本崩溃。需要新语义时另起方法名，不要用重载。

---

## 7. 虚拟 HID（VHF）结构化过滤铁律 (Virtual HID Filter)

- **现象**：设备向导或扫描列表中出现 `HID VHF Driver / 2.4G 无线 / HID:5E2A:71B4` 等假设备。
- **本质**：Windows VHF（Virtual HID Framework）设备。网易 UU 远程（uuycinput.sys）等远程控制/串流/按键映射工具通过内核驱动调用 VHF 注册虚拟键鼠集合。虚拟设备没有物理电池或无线实体，误报“2.4G 无线 / 0%”会误导用户。
- **治理法则**：`VirtualHidFilter` 统一按 VHF 总线结构（`HID_DEVICE_SYSTEM_VHF`、`VHF\VID_`、`vhf#`）识别，严禁写死单一厂商黑名单，并在 `GenericHidHelper.ScanGenericHidMice` 扫描阶段与 `DeviceManager.QueryAllDevices` 最终列表实行双层过滤。

---

## 8. Agent 编辑陷阱三则（2026-11-28 实战踩坑）

### 8.1 编辑工具会吃掉 BOM —— 每次改完必须跑 `ensure_boms_safe.py`
- **现象**：用通用编辑/写入工具改过的 `.ps1` 在 `powershell.exe`（Windows PowerShell 5.1）里报出「缺少 `}`」「意外的 `)`」这类离谱语法错误，而文件看起来完全正常。
- **根因**：写入时丢了 UTF-8 BOM，5.1 按 ANSI 代码页解码，中文注释里的多字节序列可能与后面的 `{` / `}` / `(` 合成一个双字节字符，直接把语法结构吃掉。
- **铁律**：任何对 `.cs` / `.ps1` / `.md` 的编辑批次结束后，**立刻**执行 `python tools/ensure_boms_safe.py`（它会补 BOM + 统一 CRLF），再编译/跑测试。

### 8.2 源码文本契约断言：别随手改写调用形态
- 多个用例（如 `test_brand_razer.ps1`）是读 `src/**/*.cs` 原文做 `Contains("RazerHeadsetHelper.QueryAllRazerHeadsets()")` 断言的。
- 包装调用（改成方法组、加超时包装、抽成委托）会让这类断言失效。**要么保留原调用形态**（如 `delegate { return X(); }`），**要么同步更新断言并在提交说明里写清契约变更**，不要直接删断言。

### 8.3 方法组重载歧义（CS0121）：`Func<T>` 与 `Action` 不能同名
- **现象**：`timer.Time("X", SomeHelper.Query)` 报 `CS0121 调用不明确`。
- **根因**：同时存在 `Time<T>(string, Func<T>)` 与 `Time(string, Action)` 时，方法组到两个候选的转换无法比较优劣。
- **解法**：给无返回值版本换名（如 `TimeAction`），或显式写 `delegate { ... }` / `new Func<T>(...)`。

### 8.4 性能改造前先拿数字（本项目已固化的方法论）
- `docs/OPTIMIZATION_BACKLOG.md` 的 M2 遥测（`scan_trace.log`）就是为这条服务的：**先测，再改**。
- 本轮实测推翻了清单里两处前提：① 「HID 枚举是扫描慢的主因」——46 次枚举只占 ~2%，大头是 `Mchose`/`Vgn` 的超时阶梯；② 「解析/能力缓存能省大钱」——按设备缓存会把状态相关的 `CanHandle` 判错。改造前若没有基线表，这两处都会被做错。

---

## 9. 刷新可观测性契约（2026-11-28，打开面板即刷新 + 环形加载条）

任何"发起一次硬件刷新并展示进度"的功能，必须同时满足下面四条，否则必然长出**永转的加载环**或**被打满的扫描占空**：

### 9.1 三种收口结果必须分开处理
`MainForm.StartRefreshCore` 返回 `RefreshOutcome`：
- `Started` / `Coalesced`：**保证**后续会有一次 `ApplyDeviceStatus` 落地；
- `Suppressed`（`PauseBackgroundRefresh` 为真）：**永远不会**落地。

`Suppressed` 被当成`Started`处理 = 加载环转满 15 秒兜底。所以"先判结果，再点亮环"是硬顺序。

### 9.2 唯一的"完成"信号是数据落地，不是函数返回
收口点固定在 `ApplyDeviceStatus` 首行的 `MarkRefreshAppliedOnUi()`。**不要**用 `QueryAllDevices` 返回、`BeginInvoke` 投递、定时器节拍去猜完成——线程池与 UI 线程之间的时序无法保证。另配 15s 守卫定时器兜异常路径（读取异常走 `AbortRefreshUiWait`）。

### 9.3 触发必须节流，且与物理态读取串行
- 闸门：**先判"是否已有刷新在等待"（`refreshUiWaiting`）**，再判节流。托盘双击在企业级实现上是"两次打开手势"（第一次 `Click` 走 `ToggleWindow`→`ShowWindow`，第二次 `DoubleClick` 再 `ShowWindow`），只判时间戳拦不住它——第二次请求会置 `pendingRescan`，逼扫描器为首轮补跑一整轮，表现为"最后同步时间跳两次、间隔约一轮扫描耗时"。2026-11-29 已按此修复（`ShouldStartPanelRefresh`）。
- 节流：双维口径——距上次**落地** < 3s 或距上次**发起** < 3s 都跳过（`PanelOpenRefreshThrottleMs`），后者独立于 `refreshUiWaiting`，防超时/异常收口把标志提前清掉后连击复燃；
- 串行：`SyncAllDevicesPhysicalState(Action afterSync)` 把"读 Nuphy 硬件设置"与"全量扫描"串成链——两者都开 HID 端点，并发会让设备回 busy，被 helper 判成超时，凭空多出一张离线卡。

### 9.4 动效控件自身负责视觉节流
`RefreshRingControl` 内部固化：25FPS（`AnimIntervalMs=40`，别追 60FPS：WinForms Timer 分辨率只有 15.6ms）、最短展示 600ms（实测最快一次扫描 344ms，低于此值会被当成"闪一下"故障）、200ms 淡出、宿主隐藏/最小化自动停表。宿主只负责 `BeginSpinning` / `CompleteSpinning` / `AbortSpinning` 三个动词。

> 契约验证：`tests/test_panel_refresh_ring.ps1`（7 用例，含真实绘制像素断言）。

