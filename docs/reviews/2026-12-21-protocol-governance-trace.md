# 协议治理执行追踪（S0–S6）

> 基线：`dev` / `9435ccd554d5378f45ccd7396fc45394b84d0d2c`（2026-12-21）。
> 验收对象：`2464afcb281a63f87cdd0b9393165e5ee3fe8044`；其后缺陷收敛在工作区继续，最终提交与测试结果待补。
> 本记录只汇总 B+ 执行结果、证据与边界；行为规则仍在 `architecture/`、`hardware/` 与 `dev/` 专题文档。

## 1. 提交与状态

本地提交（未推送、未创建远程 Release）：

- `0bfbd38` S0-A 北通主动查询许可与能力分离
- `5ad83ee` S0-B Pulsar/VGN 冲突候选隔离
- `80153bf` S0-C HECATE 安全文档对齐
- `401de3c` S1 重叠身份纯裁决与 FA09 单一持有者
- `401b617` S2 操作许可与能力分离
- `5272779` S3 HID 写终态与旧会话保护
- `a6907a8` S4 17 字节协议公共构帧
- `d8a8248` S5 自报身份变化后的能力清理

| 阶段 | 结果 | 说明 |
|---|---|---|
| S0 | 完成 | A/B/C 三个局部安全修复各自提交 |
| S1 | 完成 | `DeviceOwnershipSnapshot` 纯裁决；VGN 精确路由；FA09 单一持有者 ACK 路由 |
| S2 | 第二轮代码完成，待测试 | Betop/Mchose 显式操作许可；所有直接 HID 写点与主机 GET 已接句柄门控；`ProtocolEngine.activeAllowed` 默认拒绝 |
| S3 | 第二轮代码完成，待测试 | 写终态跨通道隔离、旧在途任务恢复门槛、会话 ID、ATK/VGN/MCHOSE/Razer/QueryRunner 迁移 |
| S4 | 完成 | `Vendor17Frame` 与 `Pulsar17Query`；不合并响应解析 |
| S5 | 完成目标范围 | 迈从身份变化清理旧能力/协议；既有身份/连接模型保持 |
| S6 | 第一轮已结项；第二轮待最终构建/测试 | 追踪、接入演练与真机待验清单保留；不得以第一轮结果替代当前 HEAD 验证 |

第二轮验收缺陷收敛（基于验收对象，尚未宣称完成）：

- 所有生产 Output、Feature、控制传输与主机 GET 已携带显式 `ActiveOperation`；
- 插件关闭即时 `RevokeWrites`，探测/跟踪/自管句柄都纳入撤销集合，不等待串行轮询；
- 未知终态跨写入族隔离，旧在途任务未收口前不允许同路径重建；MCHOSE V1/V3 与雷蛇事务重试只在明确未发送时继续；
- 认领、MCHOSE 身份缓存、FA09 确认、状态发布都绑定 `SessionId`；旧回调不能污染新会话；
- `DeviceOwnershipSnapshot` 改为通用候选裁决，核心不再含 VGN/FA09 品牌分支；
- 三个历史失败已核实：协议数量为过期断言，图标为 RGBA/BGRA 断言方向错误，下载为双源失败文案断言错误；均已做最小测试修复。

映射：ADR-01→S1；ADR-02→S0-A/S2；ADR-03→S4；ADR-04→S3；ADR-05→S5；ADR-06→逐阶段提交与验收。
F-01→S0-B/S1；F-02→S0-A/S2；F-03→S1；F-04→S2；F-05→S2；F-06/07/08→S3；F-09/10→S2/S6；
F-11→S0-C；F-12→S4。R-01 基线、R-02 纯裁决、R-03 证据 JSON、R-04 路径清单、R-05 回滚点、
R-06 Beta 边界均落在本记录与各提交中。

### 1.1 验收后修复依据

维护者已确认修复前可构建，手头迈从、雷柏设备能识别。未提供具体型号或本轮改动后的复测结果。

| 修复范围 | 依据及保留的边界 |
|---|---|
| 写入超时、释放和同路径重开 | [Windows CancelIoEx](https://learn.microsoft.com/en-us/windows/win32/api/ioapiset/nf-ioapiset-cancelioex) 与 [libusb 异步传输](https://libusb.sourceforge.io/api-1.0/group__libusb__asyncio.html) 均区分取消请求和实际完成。保留原写任务至终态，隔离范围为同一设备路径。 |
| ATK 后备 | [既有通道记录](../hardware/brands/atk.md) 与 [.NET Stream.CanWrite](https://learn.microsoft.com/en-us/dotnet/api/system.io.stream.canwrite?view=net-8.0)。授权通过且流明确不可写时可判定未提交。普通读写句柄的驱动错误仍按未知处理，不能推断该设备支持控制传输。 |
| 认领、通知和状态合并 | [.NET 原子条件删除](https://devblogs.microsoft.com/dotnet/little-known-gems-atomic-conditional-removals-from-concurrentdictionary/)、[互斥锁](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/statements/lock)、[罗技](../hardware/brands/logitech.md) 和 [Haute42](../hardware/devices/haute42.md)。租约按完整值释放，同设备合并前复核会话，保留 HID++ 专有通知泵。 |
| FA09 路由 | [AULA 实测 ACK 表](../hardware/brands/aula.md) 与 [迈从 G75 记录](../hardware/brands/mchose.md)。失败持有者只交接下一次握手目标，新句柄仍需重新验证 ACK。非空枚举确认接口消失后丢弃交接。 |
| 迈从 V1 与换配对 | [G87、G87 V2 和自报身份记录](../hardware/brands/mchose.md)。只为已有 G87 两款型号和对应接收器补原会话许可，未增加命令、DPI 或 Rate 权限。自报身份变化清掉旧派生信息。 |
| ASUS Omni | [项目配对帧和两路接口实测](../hardware/brands/asus-rog.md) 与 [Windows HID 集合](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/top-level-collections)。唯一同接收器控制口只查配对表，并复核键盘句柄许可。 |
| 回归断言 | [北通](../hardware/brands/betop.md)、[派世](../hardware/brands/pulsar.md)、[VGN](../hardware/brands/vgn.md) 与 [协议测试规范](../architecture/protocol-regression-testing.md)。正例显式授权，四开关组合走生产候选。下载测试按项目 DeviceImageDownloader 双源失败结果校验。 |

## 2. 关键差异

- 北通 `5158` 保留 `02 15` 查询；`5159` 保留广播解析但静默时不发送；`5191` 无主动许可。
- `3554:FB56/FB57` 的 VGN y2 精确接口不再落入 Pulsar 宽候选；VGN 关闭时无人认领。
- `3554:FA09` 不再使用 2 秒等待或“谁先响应”：纯裁决只路由给一个已启用持有者，ACK 确认前不发布电量，
  正确品牌关闭时不回退。
- 迈从能力 `batteryRead=supported` 不自动授权 DPI/回报率；当前没有独立许可的 0x4D 指针查询零发送。
- `ProtocolEngine` 主动查询默认 `false`；只有显式许可才发送。
- 写超时或提交后失败返回 `InFlightUnknown` 并隔离句柄，不能换 report ID、换控制传输或盲重发。
- 自报身份变化会清除旧协议/型号缓存并重算能力；未收录身份回到 `Unverified`。
- 罗技 HID++ 按 Battery / Identity / DPI / Rate / Discovery 分项授权，仍保留专用会话与通知分流。
- 未知终态后的新会话不会立即重发：旧任务未结束继续阻塞；隔离重建受探测冷却约束。

保持不变的契约：设备 ID、默认插件开关、既有命令字节、响应偏移、品牌独立解析、被动监听、离线策略、
熔断/退避预算（除安全收紧）、连接遥测来源与未知值语义。未修改 UI、版本号、发布配置或设备配置写入。

## 3. 未迁移路径与边界

代码扫描中未发现仍不携带操作类别的主机写点或主动 GET。其它厂商的默认操作仍以既有电量查询为主，
DPI/Rate/身份等扩展操作必须由品牌策略显式放行；缺少逐操作真机证据的能力保持 `Unverified`，
不能因已迁移到统一句柄门控而宣称真机已验证。

Logitech HID++ 保留专用会话、通知分流、`HidppIO.WritesAllowed`、熔断和槽位/接收器身份；
不得用通用 17 字节组件或统一同步请求替代。Rapoo 被动零写入、Betop 广播优先、Mchose 默认关闭
均未放宽。人工采集发帧仍是独立人工授权路径，不继承常规轮询许可。

## 4. 下一厂商接入演练

以 JSON 数据协议为例，新增厂商只需：品牌插件继承 `BatteryPluginBase`；新增品牌目录与协议规格 JSON；
在目录为已证实操作显式填写 `activeOperations`；补接口匹配、开关默认值、Golden Frame 与零发送测试；
补品牌/支持矩阵文档。无需修改 `DeviceManager`、`ProtocolEngine` 或 `DeviceOwnershipSnapshot`。
若协议是已逐字节证实的 17 字节固定请求，可复用 `Vendor17Frame`；响应解析、身份和许可仍留在本品牌。
该演练不新增真实厂商、型号或通信权限。

## 5. 构建、测试与离线断言

执行命令：

```powershell
dotnet build VigilWatt.sln -c Debug
dotnet test src/tests/VigilWatt.Core.Tests --no-build --filter "<专项过滤>"
python scripts/check-protocol-hardcode.py
python scripts/check-doc-links.py
python scripts/check-doc-health.py
```

第一轮验收对象的历史结果为：**2127 通过 / 3 失败 / 1 跳过**；三个失败均已在原始基线复现，
分别对应过期协议数量、图标通道断言方向和双源错误文案断言，第二轮已做最小测试修复。
第二轮新增断言覆盖：授权撤销后零后续提交、跨通道未知终态隔离、旧在途任务完成前禁止替换、
同路径替换新会话、MCHOSE 身份缓存/协议/指针清理、FA09 旧确认不覆盖新会话、通用候选顺序无关、
以及 MCHOSE DPI/Rate 正负生产链。最终构建、全量测试与脚本结果必须由维护者执行后回填，当前不得宣称通过。

## 6. 真机待验证

以下均未在本次执行中打开或通信真实设备：

- Betop `20BC:5159`：静默时主机保持零发送，广播仍更新；`5158` 有线查询不回归；`5191` 不主动查询。
- Pulsar `3554:F508` 与 VGN `3554:FB56/FB57`：两插件四种开关组合、插拔/重连、同接口多集合均不误发。
- FA09：AULA F99/F99 Pro、凌豹 K98、迈从 G75 Pro 分别验证 ACK 正确/缺失/错误、ACK 前电量帧、
  正确品牌关闭不回退、无 2 秒等待。
- Mchose 0x4D：电量仍工作；DPI/回报率在无独立许可时零发送；Pending 身份查询在关闭/熔断/退避时零发送。
- ATK FF02：超时后不切控制传输；VGN：超时后不切 report ID；既有正常设备读数、间隔和预算不变。
- HECATE `35BB:D00B` 与 `35BB:D3FB`：两个开关独立，D00B 主动查询只在 `Hecate` 开启时发生，
  D3FB 只在 `HecateWireless` 开启时发生。
- 罗技 Bolt/Unifying/LIGHTSPEED/Nano 槽位、通知分流与多接口；Rapoo 被动心跳；各既有支持设备的
  在线/离线、充电、历史与设备 ID 不变。

## 7. Beta 与回滚

本次不改变版本、不打包、不发布。技术结论：第二轮安全门控代码与离线断言已收敛，但最终构建、
全量测试、脚本检查和真机项尚未完成；不据此宣称 Beta 可直接发布。回滚按阶段提交粒度进行；
不得回滚已证实的零发送、未知终态隔离与 ACK 门控来恢复未授权通信。
