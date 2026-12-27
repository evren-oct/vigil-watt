# 主动查询安全规范

> 状态：规范生效；M2 阶段 1 方案定稿，手动目标探测设计稿待审查，全面门控受能力声明覆盖阻塞，尚未实施。
> 本文定义所有主机→设备写入的授权边界；事故复盘、逐插件开关现状和写入规则仍以 [`docs/hardware/safety.md`](../hardware/safety.md) 为准。
> 基线：2026-11-23，`dev` 分支 `d117b59`。

## 1. 目的与覆盖范围

主动查询是主机向设备发送数据的行为。只要字节从主机流向设备，就属于本文范围，不论它叫查询、握手、会话、唤醒还是探测。

覆盖：

- Output Report 写入；
- Feature Report 写入 / `SetFeature`；
- 固定查询帧与动态查询模板；
- 会话帧、握手帧、ACK 帧；
- 发现探测、半开探活、事件驱动核实；
- `ProtocolEngine` 的主动查询路径；
- 厂商插件直接操作 HID 的路径；
- 诊断采集中的手动发帧（另有人工授权要求）。

不覆盖：

- 纯被动 `ReadInput` / `GetFeature` 读取；
- BLE GATT 读取、经典蓝牙属性读取、本机电源读取；
- UI、历史库、日志等纯软件行为。

## 2. 安全原则

1. **被动监听优先**：能靠设备上报或只读 Feature 拿到的，不写帧。
2. **未登记设备默认禁止主动查询**：没有目录条目、没有接口指纹确认、没有能力证据时，只能被动听。
3. **设备身份先确认**：先确认“这是哪台设备、这条接口是不是它的通道”，再谈查询；接收器在位不等于设备在线。
4. **能力逐项授权**：读电量不等于可以读 DPI、回报率、充电或连接方式；每项能力独立判断。
5. **最小权限**：每轮只发完成当前能力所需的最少帧；重试的永远是同一条已知命令。
6. **失败关闭**：授权链任何一层不满足，就不发帧；不能“先试一下再说”。
7. **禁止枚举与猜测**：不做命令扫描、report ID 扫描、字节猜测；帧必须有官方抓包、公开文档或真机证据。

## 3. 授权层级与优先级

主动查询必须同时通过以下四层。任何一层不满足，结果都是“不写”。

| 层级 | 约束 | 当前实现锚点 | 说明 |
|---|---|---|---|
| **全局** | 产品只读原则；不实现设备配置写入；不发送用于修改配置的帧 | `AGENTS.md` §11；[`hardware/safety.md`](../hardware/safety.md) §3 | 不是 UI 开关，不提供“全局写入许可” |
| **插件** | 会写帧的插件默认关闭；用户打开插件即授权其工作所需写入 | `PluginEnabled`；`WritesEnabled`；`CanWrite`；`ProbeWrites` | 唯一用户授权入口，不新增第二套写入开关 |
| **设备** | 目录能力为 `supported`；接口指纹命中；身份已确认 | `devices[].capabilities`；`BatteryReadVerified`；`ProtocolEngine.CapabilityOf` | 能力未声明 / `unverified` / `unsupported` 都不授权 |
| **运行时** | 熔断、递增退避、发现探测预算、半开探活间隔 | `BatteryPluginBase.CanWrite`；`WriteBackoff`；`BreakerProbeInterval` | 自动降级，不能绕过插件开关 |

优先级不是“高层覆盖低层”，而是“低层不能突破高层”：全局禁止的写入，插件开关打开也不能发；设备能力未验证，插件开关打开也不能发；运行时熔断中，事件驱动核实也只能按放行规则走。

## 4. 设备身份确认与握手

### 4.1 什么时候算“已确认”

至少满足：

- VID/PID 命中目录，或插件白名单 + 接口指纹明确命中；
- 接口形态（Usage Page/Usage、输入/输出/Feature 长度、report ID、路径片段）符合协议；
- 设备身份与协议匹配不是同一件事：接收器 PID 命中不等于本体型号已确认；
- 多接口设备只对插件实际认领的那条接口授权，不跨接口继承。

未登记、接口不符、`implementation=none` 一律按“未确认”处理。

### 4.2 握手与会话帧

握手、会话建立、ACK、密码门都是写入，不是“读取前的免费动作”。规则：

- 只对已确认设备发送；
- 受插件开关、熔断、退避和预算约束；
- 每句柄只发一次或按协议明确的最小次数，不循环重试；
- 不能用握手去识别未知设备，也不能为了“试试看”对未登记接口发会话帧；
- 握手失败按失败处理，不得换命令或扩大扫描范围。

## 5. 能力级授权

每项主动能力独立判断，不允许“读电量成功，所以 DPI 也能读”：

| 能力 | 允许的主动行为 | 授权条件 |
|---|---|---|
| `BatteryRead` | 电量查询 | 插件授权 + 设备 `batteryRead=supported` + 接口确认 |
| `DpiRead` | 读取当前生效 DPI | 插件授权 + 设备 `dpiRead=supported` + 协议/接口确认 |
| `DpiLevelRead` | 读取 DPI 档位索引 | 独立能力，不由 `DpiRead` 自动授权 |
| `RateRead` | 读取保存的回报率设置值 | 独立能力，不由 `DpiRead` 自动授权 |
| `ChargingRead` | 读取充电状态 | 独立能力；没有充电位时保持 `Unknown` |
| `ConnectionRead` | 读取当前链路 | 独立能力；推断值必须标 `Inferred` |

`unsupported` 与 `unverified` 都按“不授权”处理；只有 `supported` 才能进入主动查询分支。能力声明不跨型号、不跨接口、不通过 `extends` / `override` 继承。

能力与具体主动操作分开：设备条目还可声明 `activeOperations`，只有其中列出的操作才允许发送对应命令。
`BatteryRead=supported` 不会自动授权 DPI、档位、回报率或身份握手；`ProtocolEngine` 的
`activeAllowed` 默认值为 `false`，调用方必须显式传入设备/操作许可。

## 6. 公共引擎与厂商直接 HID 的覆盖

| 路径 | 当前授权方式 | 现状 | M2 要求 |
|---|---|---|---|
| `ProtocolEngine.ProbeAsync` | `writesEnabled` + `activeAllowed` | 已有接缝；默认 `activeAllowed=true` | 调用方必须传设备级能力结果，未知设备传 `false` |
| `ProtocolEngine.Poll` | `writesEnabled` + `activeAllowed` | 已有接缝；默认 `activeAllowed=true` | 同上；未授权返回 `NotAttempted`，不记失败 |
| 北通 | `activeOperations: ["batteryRead"]` + `WritesEnabled` + `CanWrite` | 已落地；`5159` 静默零发送，`BetopActiveGateTests` 覆盖 | 保持并作为参考实现 |
| 迈从 | `MchoseActiveQueryPolicy` + `mchose.identities.json` 的逐型号/传输 `activeOperations` | Battery 查询按显式许可；DPI/Rate 无独立许可时零发送；Pending/Shared 只保留受限身份路径 | 继续按操作维度迁移其它直接 HID 路径 |
| 其它数据协议插件 | 多数只检查 `WritesEnabled` / `CanWrite` | 设备级能力门控未统一 | 逐插件补能力授权与测试 |
| 厂商直接 HID | `WritesEnabled`、`CanWrite` 或等价闸门 | 罗技用 `HidppIO.WritesAllowed`；其它插件各自实现 | 必须有等价设备级授权，不能只靠插件开关 |
| BLE / 经典蓝牙 / 本机电源 | 无主动写入 | 不属于主动查询 | 不引入插件写入抽象 |
| 诊断采集手动发帧 | 用户在会话中显式勾选并授权 | 独立路径，见 [`capture.md`](../project/capture.md) §11 | 不并入插件开关，也不得自动发帧 |

### 6.1 手动目标探测

手动目标探测是受控只读例外，不是自动发现，也不是全面主动化。用户选择目标（`TargetSelection`）不等于确认设备身份；探测结果（`ProbeResult`）也不能直接写成已确认身份。

只有同时满足插件开关、一次性用户确认、已审核 `ProbePlan`、接口指纹、设备能力、运行时未熔断/退避/让位时，才允许执行已知只读查询。探测计划只能包含已登记命令，失败立即停止，不得枚举、扫描、猜测、自动切换目标或扩大范围。

`ProbeVerified` 是证据来源，不是第四种能力状态；只影响当前设备实例实际验证的能力，失败保持 `unverified`，不得自动推广到同型号或其他槽位。完整设计见 [手动目标探测设计](../reviews/2026-11-24-manual-target-probing-design.md)。

2026-11-23 已完成静态写入点盘点，矩阵与风险见 [主动查询写入点审计](../reviews/2026-11-23-active-query-write-audit.md)。完整运行时行为仍需逐插件测试；方案已定稿，实施尚未开始。

门控方案见 [主动查询门控方案](../reviews/2026-11-23-active-query-gate-design.md)：先补能力覆盖，再按插件逐批启用；不能把 `Unverified` 当 `Supported`。

## 7. 失败处理

- 写失败：视为当前通道不可用，不换命令、不扩大重试范围；必要时标记句柄失效。
- 所有生产 Output、Feature、控制传输和主机 GET 都携带显式 `ActiveOperation`；许可检查与实际提交在
  `HidDeviceHandle` 同一会话锁内完成。插件关闭先 `RevokeWrites` 撤销全部活句柄，清理句柄可随后在轮询闸门内完成。
- `WriteOutputDetailed` / `SetFeatureDetailed` / `SendOutputReportDetailed` 区分未尝试、完成、未知和隔离；
  Win32 false、提交异常和超时不再直接归为未发送。未知终态会阻止同会话的 Output、Feature、控制传输与主动 GET，
  旧在途任务未结束前不重建会话；可检测替换后的新 `SessionId` 才可恢复。
- `HidDeviceHandle.SessionId` 同时约束身份缓存、认领租约、FA09 确认、异步任务和状态发布；旧任务不能写入或释放新会话。
- 读超时：设备可能在睡，不立即判离线；按插件离线策略处理。
- 查询回显：接收器可能把主机写入回显到输入队列；整帧等于查询帧时丢弃。
- 无应答：区分“没发帧”（`NotAttempted` / `FailedBeforeSend`）、“确实发送但无有效应答”（`NoResponse`）与未知/隔离终态；只有 `NoResponse` 才进入品牌既有的失败记账，零写入协议不得被误记成失败。
- 熔断：连续失败达到阈值后停写，只留被动监听；退避期满按同一条已知命令半开重试。
- 发现探测 / 半开探活：失败不计失败次数、不升退避档位；间隔按品牌实测，不批量照抄。
- 安全失败默认“少做”：授权信息缺失、能力状态不明、身份不确定时，宁可不查询，也不猜测。

## 8. 测试与验收

主动查询改动至少覆盖：

- 未授权探测零写入；
- 未授权轮询返回 `NotAttempted`，不记失败；
- 未授权时被动帧仍可读；
- 已授权查询正常解析；
- 未登记接口 / 接口指纹不符不查询；
- `WritesEnabled=false` 时不写；
- 握手 / 会话帧受同一授权链约束；
- 熔断、退避、半开探活不绕过开关；
- 直接 HID 路径有与 `ProtocolEngine` 等价的零写入测试。

参考实现：`BetopActiveGateTests`（北通先行门控）、`ReadingStateTests`（熔断/半开探活）、`AkgN9Tests`（写入闸门与应答归属）。测试用可记录写入的 Fake Handle，不依赖真机。

## 9. 当前状态与 M2 后续

已完成：

- 2026-11-23 完成写入点静态盘点；
- 2026-11-23 完成阶段 1 门控方案定稿；
- 2026-11-24 完成手动目标探测设计稿，待审查；
- `ProtocolEngine` 有 `activeAllowed` 参数；
- `BatteryPluginBase` 有 `BatteryReadVerified`；
- 北通按目录能力门控主动查询；
- 北通门控测试覆盖未授权、已授权、被动帧、未登记接口、写入关闭。

已继续完成（2026-12-21）：

- `ProtocolEngine` 的 `activeAllowed` 改为默认 `false`，北通/迈从调用方显式传许可；
- 迈从把 Battery / DPI / Rate 操作许可从能力声明中拆开，Pending 轮询先过 `CanWrite`，共享指纹只允许受限身份探测；
- 北通 `5159` 保持广播解析但静默零发送，仅 `20BC:5158`、`20BC:5191` 允许监听静默后查询电量；
- `BetopActiveGateTests`、`MchoseActiveQueryPolicyTests` 覆盖未授权、能力与操作分离、零发送和旧读数边界。

验收缺陷收敛（2026-12-21 第二轮）：

- 生产写点与主机 GET 已全部迁到句柄级操作许可；ATK 不再通过重新打开原生句柄绕过隔离；
- 罗技 HID++ 按 Battery / Identity / DPI / Rate / Discovery 分项授权，保留专用会话与多槽位行为；
- 迈从 0x4D、V1、V3、雷蛇事务候选只在明确未发送时继续重试，未知终态立即停止；
- 插件关闭即时撤销授权，不等待串行轮询；空枚举容错、被动监听与离线策略保持不变；
- 最终构建、全量测试与真机待验项以 [执行追踪](../reviews/2026-12-21-protocol-governance-trace.md) 为准。

R4 厂商治理收敛（2026-12-23，待维护者构建与单测）：

- 完整 HID 路径枚举与过滤/归属候选分离；会话隔离只由可信非空完整枚举确认路径消失后解除。
- `QueryRunner` → `ProtocolEngine` → `PollOutcome` 保留提交前失败、无应答、未知和隔离终态，迈从只在 `NoResponse` 时记失败。
- 雷蛇交替查询不再把缓存电量作为新观测重提；充电与电量独立发布；0552 估算电压结果退出常规发布并回到 pending。
- V3 五分钟门按协议组和单调时钟跨路径/重开生效；RACE Macronix app mode 提交后确认丢失直接隔离，不追加无来源恢复命令。

## 10. 相关文档

- [通用协议引擎治理路线图](protocol-engine-roadmap.md)
- [手动目标探测设计](../reviews/2026-11-24-manual-target-probing-design.md)
- [硬件安全规则](../hardware/safety.md)
- [设备身份与能力声明规范](device-identity-and-capabilities.md)
- [协议回归测试规范](protocol-regression-testing.md)
- [厂商插件架构标准](../dev/plugin-standard.md)
- [代码审查标准与流程](../dev/review-standard.md)
- [运行时数据流](../project/code-flow.md)
