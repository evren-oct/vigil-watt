# 已关闭的审查条目

> 从 `docs/reviews/BACKLOG.md` 移出的 `done` / `wontfix`。编号不复用。
> 只留结论。调查过程在 `docs/project/changelog.md`、`docs/dev/runtime-pitfalls.md` 和本目录的审查报告里。

## done

| 编号 | 结论 |
|---|---|
| CR-36 | 2026-12-30 设备页与小组件入队失败均复位待刷新标记。已核对两条代码路径，Windows 切页回归见 CR-205。 |
| CR-35 | 2026-12-26 罗技接口成功重开后清除 OpenFailed，长接口打开失败后下一轮恢复短接口。 |
| CR-162 | 2026-11-30 已实施：manifest 内置、PNG 走 123/R2 双源按需下载，缓存按版本隔离；Release 不再带 25.8 MB 图片。 |
| CR-72 | issue #11 已关闭，按 2026-11-24 口径随 Issue 关闭；断电死锁现象未单独修复，不再单列。 |
| CR-107 | issue #67 已关闭；显示配置切换导致贴片重叠已由 `b3006fa` 的四道防线收口，残留单点成因不再跟踪。 |
| CR-123 | issue #41 已关闭；三个子问题未单独修复，按口径随 Issue 关闭。 |
| CR-132 | issue #71 已关闭；ATK A9 Ultra Max 2.0 `0x11FE` 已登记，本体 PID 未知不再单列。 |
| CR-133 | issue #40 已关闭；狼途 T98 零写入被动帧已落地，充电位仍 `Unknown`，随 Issue 关闭。 |
| CR-135 | issue #83 已关闭；西伯利亚 X7 单点样本未再补，随 Issue 关闭；新采集以 open issue #94 为准。 |
| CR-136 | issue #82 已关闭；飞智冰原狼3 采错接口未再重采，随 Issue 关闭。 |
| CR-69 | 删除离线设备（连带清历史 + 永久移除黑名单）、忽略设备、展示去重已落地；社区 PR #16 的「只显示在线」「电量条对齐」不纳入。 |
| CR-99 | 2026-10-24 使用真实 DeviceManager 原生一分钟节拍完成首次认领及五轮自然轮询：初次第 14 次读取返回长度 0，其后各轮第 1 次返回长度 0，均读取 100%，未失败或熔断。原始日志与边界见 `hardware/akg.md` §3。原分支编号 CR-94 与 dev 的迈从条目重号，合入时迁为 CR-99。 |
| CR-95 | AKG 空闲态确认及响应阶段对瞬时空读、其它报告 ID 有界重试；持续失败不写入或不重发，格式错误仍立即停止。回归覆盖恢复、耗尽窗口及等待中关闭开关。 |
| CR-96 | AKG 只在本轮按有效区域跳过相邻重复快照，空闲态及新查询重置比较；回归覆盖重复分片、尾部旧缓存变化及连续两轮相同电量。无事务号的剩余歧义见 `hardware/akg.md` §2。 |
| CR-98 | HERO 68 Air 文档与 changelog 明确仅处理完整包之间的通知穿插；响应分片中途插入通知仍可能使本轮失败，不再声称普遍支持。传输层离线测试仍跟踪 CR-97。 |
| CR-85 | 补齐 endermiteDOTcn 的贡献者名单和 PR #44 待合入范围，明确贡献者真机验证及上游维护者尚未复测。 |
| CR-86 | AKG 每轮独立等待成功 ACK，忽略此前的异步结果；增加独立报告、同报告、缺失 ACK 和跨轮超时的 4 项回归用例。无事务号的协议边界见 `hardware/akg.md` §2。 |
| CR-87 | 传输层返回匹配的电量消息，成功 Info 日志按电量变化记录 `原始=<HEX>`，不输出报告尾部旧缓存；回归测试验证返回消息与所采纳电量一致。 |
| CR-101 | 凌豹 M5PRO Max 充电位已校准：`[5]` 插线 `0x01`、拔线 `0x00`（同晚两态各采一次）；有线接口 `3151:4026` 只回显命令、不返回状态，故不认领。见 lingbao.md §1.3–1.4。原分支编号 CR-84 与 dev 的 AKG 条目重号，合入时迁为 CR-101。 |
| CR-73 | 贴片拖动改为轮询驱动（Win11 任务栏 XAML 吃掉子窗口鼠标消息）。`WM_MOUSEACTIVATE` 让 DefWindowProc 先处理，只在父窗口要吃消息时干预；fallback 为常驻 10Hz 轮询（拖动中 60Hz）。设置页新增「重置贴片位置」按钮。见 runtime-pitfalls.md §16.5.1 |
| CR-62 | 空槽负缓存 5 分钟 + 每轮最多补探 1 槽；空接收器也启只读监听。见 code-flow.md §2.1 |
| CR-01 | 罗技补上写入闸门、熔断和默认关闭 |
| CR-02 | 北通探测在写帧前检查写入开关 |
| CR-03 | `Upsert` 先克隆再比较，变化判定不再恒为假 |
| CR-04 | 历史清理改为定时任务 |
| CR-05 | 历史库开启 WAL 和 busy_timeout |
| CR-06 | 历史页和统计页的查询改到后台 |
| CR-07 | 退出时释放托盘、设备和历史库 |
| CR-08 | 未处理异常在短窗口内达到次数后不再吞掉 |
| CR-09 | 小组件关闭时解绑订阅 |
| CR-10 | Elan 的 feature 扫描离开正常路径 |
| CR-11 | `safety.md` 的写入规则改成按插件开关 |
| CR-12 | 独立写入许可取消，插件开关即授权 |
| CR-14 | 删掉没有调用点的 HID 写入变体 |
| CR-15 | 低电量提醒回到阈值之上会复位 |
| CR-17 | 罗技打开失败后会再试 |
| CR-18 | 文档里不存在的 `safety.md` §2.2 改为 §2 |
| CR-19 | 没声明写入开关的插件默认不许写 |
| CR-20 | 设置文件改为原子写 |
| CR-21 | HID 读失败留 Debug，不再完全静默 |
| CR-22 | 插件没真卸载时不再每分钟打「已卸载」 |
| CR-23 | 低电量提醒表随设备移除清理 |
| CR-24 | 电量文案收到 `DeviceStatusFormatter` |
| CR-25 | 迈从的日志去重改用 `Log.Once` |
| CR-26 | 删掉罗技的 `StableHash` 包装 |
| CR-27 | 热路径写日志前先看级别 |
| CR-28 | 雷柏心跳只在状态变化时记 Info |
| CR-29 | 小组件和设备页的刷新合并成一轮一次 |
| CR-34 | 设置页拆成只建一次和每次重读 |
| CR-37 | 罗技不再因为第二套开关而发现不了设备 |
| CR-38 | 贴片改原生窗口后，不再依赖尚未就绪的 XamlRoot 算 DPI |
| CR-40 | 贴片是任务栏子窗口，不再抢 Z 序 |
| CR-43 | 旧 WinUI 贴片的透明问题随方案替换消失。小组件仍走 `TransparentWindowSurface` |
| CR-45 | 贴片宽度按位图实测，不再估算 |
| CR-46 | 点任务栏闪一下的成因（抢 Z 序）已消失 |
| CR-47 | 16ms 抬 Z 序的定时器已删除 |
| CR-49 | 窗口子类化按 HWND 保存旧过程 |
| CR-53 | 熔断改为递增退避，设备自己的通知可以打破熔断 |
| CR-54 | Win10 白框：小组件两层背景都清。贴片已不走这条路 |
| CR-55 | Win10 上 `%` 被裁：贴片改为按位图定宽 |
| CR-56 | Win10 小组件白方块：去掉与透明冲突的 DWM 非客户区策略 |
| CR-58 | 右键菜单改成 Win32 弹出菜单 |
| CR-59 | 任务栏文档补上 `SetParent`，并更正「deskband 是唯一真方案」 |
| CR-65 | 导航后清空 `BackStack` |
| CR-D1 | 蓝牙离线判定改为属性缺失时沿用现状，移除时发布离线 |
| CR-D2 | 合并状态时带上类型和协议 |
| CR-D3 | 关掉插件时设备下线 |
| D2 | 状态文案抽成 `DeviceStatusFormatter` |
| D7 | 日志「只记一次」抽成 `Log.Once` |
| D8 | 充电状态映射抽成 `ChargingStateMap` |
| D9 | 删除罗技 `StableHash` 直通 |
| D10 | 作废。独立写入许可被「插件开关即授权」取代 |
| CR-75 | 拔出后 HID++ 通知空转：`BatteryPluginBase.StartPassiveListen` 与 `LogitechPlugin.EnsureListening` 按"连续 3 次读取在 100ms 内返回 null"判定句柄失效，退避 200ms。正常静音仍等满 500ms，节拍不受影响 |
| CR-76 | 与 CR-75 同一修法落地。Inphic/Hecate/Delux 的读窗口 `continue` 有 deadline 兜住（不无限循环），未改 |
| CR-77 | `MarkOffline` 注释改为"插件内软离线的唯一落地点"，并注明拔出走 `ReconcileRemovals`（不该盖 `LastUpdated`）。行为本来就对，是注释过满 |
| CR-68 | 未采用 PR #14 的按显示名去重，改为按 MAC 判定自研实现：`Ble/DualChannelId` 归一 `btc:`/`ble:` 端点，`DeviceManager.AbsorbDualChannel` 收敛到经典那条。PR #14 的 `Devices` getter 副作用与 `NormalizeName` 大小写问题随之不适用 |
| CR-179 | 历史库时间戳按本地时区读回（`HistoryStore.LocalTime`）：离线设备的「更新于」原先显示成 UTC，比本地时间少 8 小时。见 runtime-pitfalls.md §21 |
| CR-108 | 半开探活的闸门改成 opt-in 本身：`IBatteryPlugin` 新增 `HasHalfOpenProbe`（= 覆写了 `BreakerProbeInterval`），`DeviceManager.DiscoverOnlyAsync` 的探活循环不再按 `SupportsDiscoveryProbe`/`SupportsFastDiscovery` 过滤。原写法下"只覆写间隔、没开发现 flag"的插件会静默空转（无帧、无日志）。线上零变化：唯一开探活的 ATK 两个 flag 本来就都开着。新增用例 `NudgeHalfOpenWorksWithoutDiscoveryFlags` 钉住语义 |
| CR-109 | `SupportsDiscoveryProbe` 的注释口径按实现改写：`ProbeCooldown` 小于 15 秒才吃得到每个节拍，大于 15 秒不会多写帧、只是部分节拍被挡住白跑（VGN 就是 20 秒）。VGN 的冷却值未动——它没有被动监听，有效节拍 30 秒已够用，降到 10 秒是写入预算变更 |
| CR-111 | `NudgeHalfOpen` 的 XML 注释压回 `AGENTS.md` §2 配额（原约 10 行），并补上"只在 `_passGate` 内调用"的线程前提。压缩前先把「与 CR-53 通道的分工」「闸门不是那两个 flag」两句补进 `runtime-pitfalls.md` §23，避免信息丢失 |
| CR-125 | 2026-10-31 决定不入库：`hardware/inphic.md` §2 的来源行补「三份 pcapng 为维护者本机留存、未入库，关键帧已摘录在下方」，序号递增 / 重启从 `01` 起 / 充电位 `[19]` 三条结论仍可按文内摘录复核 |
| CR-129 | changelog 2026-10-31 的北通三条压回「改了什么 + 为什么」两句 + 指针，时间线与样本表留在 `hardware/betop.md` §1.4.2 / §1.4.3 |
| CR-130 | `hardware/betop.md` §1.4.2 样本数改为「246 条里 byte[1] 从未出现 `0x00`：`0x02` 168 条、`0x03` 73 条，另有 `0x04` / `0x0C`」，消除「只出现」与「还有」的同句冲突 |
| CR-131 | `code-flow.md` §4.2 的 `LastUpdated` 措辞改为「最近一次读数；`MarkOffline` 幂等、只在真正翻转在线状态时写一次」，与 `BatteryPluginBase.cs:557` 一致；过期判定逻辑未动 |
| CR-127 | 删掉 `InphicIn9Codec.TryParseModel` 及 `ModelOffset` / `ModelLength` / `using System.Text`，同步删掉 `ReadsModelStringForDiagnostics` 用例。型号串对排错没有增量价值——原始帧本来就由 `Log.Hex` 完整打进日志。IN9 用例 19 → 18 |
| CR-128 | `BetopSettleTests.cs` 文件头用户名 `workbuddy` 改为 `20211`（Windows 用户名），符合 `comment-style.md` §7 |
| CR-150 | 2026-11-16 已修：`RapooDeviceIdentity` 用「目录型号 + 序列号」归一有线/无线 ID，`SkipPathsForThisPass` 同轮优先保留有线；目录 172 条配对记录补 `wired`，加载期校验每组恰一条；黑名单改用同一 ID。VT2S Air MAX V2 真机同 SN 已验证，其余 85 组待真机复看。见 `hardware/brands/rapoo.md` §4.4。 |

## wontfix

| 编号 | 为什么不修 |
|---|---|
| CR-57 | Win10 小组件投影判据已过时（本机 Win11）；不做 |
| CR-70 | BLE 大改未纳入；通用 GATT 已够用，不做 |
| CR-71 | 与 CR-39 同源；贴片避让托盘等 CR-39 真机结论，不单独立项 |
| CR-102 | 插件级策略按型号分化不做通用化；现有拆类方案足够 |
| CR-113 | ATK 充电虚高属固件电压估电量，codec 不修正；展示层平滑不做 |
| CR-114 | 不新增插件学习名持久化；用户手动改名已覆盖 |
| CR-141 | 插件按需下载已被作者部分否决；保留“插件认领设备”方案 |
| CR-30 | HID 枚举改只读打开会改变能看见的设备。每分钟几十次打开不值得换这个风险 |
| CR-31 | 更新源由用户自己填，下载前有确认。签名属于发布流程 |
| CR-32 | GitHub token 已在 `.gitignore`。分享仓库目录前先删那个文件 |
| CR-33 | 本地互斥被抢占时，攻击者能做的事已经不止占一个名字 |
| CR-44 | 在旧 WinUI 贴片上 `WS_EX_LAYERED` 测过无效。原生贴片后来用的是另一条合成路径，不要把这条结论套过去 |
| CR-51 | 日志按用户要求一天一个文件，大小靠保留天数限制 |
| CR-64 | 反复打开主窗口抬高的是工作集，不是泄漏。判泄漏只看私有提交。见 `memory-growth-2026-10-12.md` |
| CR-78 | 原判断有误：`RunExclusiveAsync` 已 catch `WaitAsync` 的 `ObjectDisposedException` 并 return，`Release` 也有 catch。剩下的 `Detach` 与在跑 `Poll` 并发由插件内 try/catch 兜住，退出时不影响用户 |
| CR-145 | `MchoseA5Plugin` 与 `MchosePlugin` 同名导致认领互斥失效。已把 `DeviceClaimRegistry` 的 owner 拆成 `ClaimOwner(Id, PluginName)`：Id 做互斥、PluginName 查设置开关；A5 覆写 `ClaimId = "Mchose#A5"`。A5 接收器 `3837:100C` 也进了目录，主插件按身份让路，不再靠形态猜。回归见 `PluginUtilsTests.R2b`、`MchoseInterfaceClassifierTests` |
| CR-144 | 迈从 gmouse / V9 / X9 已迁进解释器：帧模板、窗口、重试次数在 `specs/mchose.protocols.json`，`MchosePlugin` 只剩 `TrySpec` 一次调用；三个 codec 改成薄壳（保留 `IsSupportedInterface` 与既有断言），35 条 codec 用例现在钉的是 JSON 偏移。接口形态判据仍在 `MchoseInterfaceClassifier`，见 CR-16 |
| CR-146 | **原判断有误，撤回**：目录优先下 `0x2E3C:0x5745` 是会被查到的，`implementation: "none"` 正确地拒绝认领；`vendors` 白名单只影响"未收录设备"的形态回落，不影响已收录条目 |
| CR-147 | `"qhw-push"` 不再进设备协议名：协议名统一记 `qhw`，"只拿到被动推送"另记在 `_pushOnly`（按路径）。`PollDevice` / `TryParsePassiveInput` 改查显式状态，UI 副标题也不会再显示内部标记 |
| CR-148 | `capabilities` 写在设备 `override` 里会被静默丢弃：它先深合并进协议对象，再在 `ProtocolDto` 反序列化时丢掉（`ProtocolDto` 没有该字段）。已在 `ReadDevices` 合并前拒绝，报错带 `VID:PID` 与完整字段路径（含嵌套对象与数组元素），`map` / `mapValue` 的取值表不参与扫描；设备条目顶层 `capabilities` 与现有 7 条 `passive.fields` override 不受影响。回归见 `ProtocolSpecLoaderTests.LoadFromJson_Override*`，规则见 `dev/protocol-json.md` §2.1 |
| CR-143 | 2026-11-08 复核：**合并 `qhw` / `mouse-k7` 后问题已消失**。`Claim0x4D` 恒返回协议名 `mchose-0x4d`，插件里已没有任何路径产出 `qhw`，而 `ResolveKind` 把 `mchose-0x4d` 映射到 `DeviceKind.Mouse`；只剩 `cz-block` 落 `Keyboard`，那批是 CZ 族键盘，本就正确。**无需再缓存 `DeviceKind`** |
| CR-180 | **已修（2026-11-27）**：不是修好 `icacls`，而是**删除**它。两个 post-build 目标（`RestoreExeIntegrityLevel` / `RestoreTestHostIntegrityLevel`）与 `run-app.ps1` 里的同类调用全部移除——它们写 SACL 强制标签需要 `WRITE_OWNER`，普通终端只有 `Modify`，恒失败（退出码 5），真出事时只留 `MSB3075` 警告而不能修复，属净负收益噪音。当前工作区路径（`D:\project-personal\vigil-watt`）全链路无强制标签，exe 默认 Medium，前提不成立。遇 Low IL 改由维护者在管理员终端按需执行，见 `runtime-pitfalls.md` §20 |
