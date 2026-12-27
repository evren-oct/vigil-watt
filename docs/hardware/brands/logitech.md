# 罗技 Logitech (VID_046D) —— ✅ Bolt 真机验证（2026-10-08）；协议驱动 + 嵌入目录

> 从 [protocols.md](../protocols.md) 拆出（2026-10-21）。结论均来自真机验证或官方软件抓包；改协议代码前先读本文。

## 1. HID++ 接收器与直连设备

HID++ 1.0/2.0 协议发现（无型号白名单）。电量级联：
`0x1004` Unified Battery → `0x1000` Battery Status → `0x1001` Battery Voltage → `0x1F20` ADC Measurement → 1.0 寄存器 `0x07`/`0x0D`。

**feature 下标探测（2026-11-16，CR-165）**：GetFeature 解析回 0 时**不立刻认定"不支持"**——先留空、下一轮再试，连续 3 次才写 0 永久跳过（`HidppFeatureProbe`）。发现期一次超时若直接写 0，会把这条电量路径禁用整场会话，只能靠重插接收器恢复；参考实现每次刷新都重查 GetFeature。代价：真不支持的 feature 会多花 2 次请求，只发生在发现后的前 3 轮。

嵌入资源 [`logitech-hidpp.json`](../../../src/VigilWatt.Core/Plugins/Logitech/logitech-hidpp.json) 提供接收器槽位/报文偏好与毫伏曲线；**目录是补充不是白名单**——未知 PID 仍打开 HID++ 接口（仅试第 1 槽，无响应时再试直连地址，有长则跳短）。

**直连与接收器（2026-12-26）**。[#84 复测日志](https://github.com/evren-oct/vigil-watt/issues/84#issuecomment-7236569358) 中 C539 返回 1 个槽位的设备，C08D 在 1 到 6 上均返回同名鼠标。目录 `directDevices` 中的 C08D 用 `FF00/0002`（20 字节）优先，按 HID++ 2.0 直连地址 `0xFF` 发现，跳过配对槽位和通知补扫。目录内接收器的 `0xFF` 只用于管理。未登记的多槽位接收器需补充目录后才能发现第 2 槽及以后设备。

**跨连接展示**。仅在 C08D 和 C539 的 HID++ 2.0 长接口发现时，通过现有 IdentityQuery 许可读取 `0x0003` 的 GetDeviceInfo。参考 [OpenLogi 的字段定义](https://github.com/AprilNEA/OpenLogi/blob/426ed9656cdc346e8e84fef000b8840b637896a2/crates/openlogi-hidpp/src/feature/device_information.rs) 和 [G502 型号记录](https://github.com/pwr-Solaar/Solaar/issues/2895)。要求 eQuad 与 USB 能力、完整型号 `407FC08D0000` 和非零非全 FF 的 Unit ID。两条链路标识相同且恰有一条直连和一条接收器记录时，展示优先取在线、有电量、最近更新的一条。只在内存中保存组合标识的摘要。无法核实时保留两条在线记录，未按名字合并。会话、历史、忽略设置和告警仍按通道独立，未迁移旧记录。

**C52B 通道选择**。[#128](https://github.com/evren-oct/vigil-watt/issues/128) 中 M590 通过 `0x11` 返回 90% 时，接收器寄存器 `0x83B5` 仍超时。选择依据是槽位发现的结果。参考 [OpenLogi Windows 接口分组](https://github.com/AprilNEA/OpenLogi/blob/426ed9656cdc346e8e84fef000b8840b637896a2/crates/openlogi-hid/src/transport/windows.rs)，保留 MI 和实例前缀，仅去掉集合号及实例尾部集合序号。要求唯一的 FF00/0001（7 字节，0x10）和 FF00/0002（20 字节，0x11）且序列号一致。未知路径、冲突、报告 ID 不明确时不自动切换。32 字节集合不参与。

仅当所有槽位都完成发送并静默等待至超时，才用下一次重开机会尝试长接口一次。拒绝、读写失败、协议错误、部分空槽不触发。两条路径同租约、串行打开，沿用短接口的槽位 ID。长接口发现成功后沿用至会话结束，否则退回短接口。热插拔、身份变更、关闭插件时丢弃选择。验证时分别覆盖短接口正常、仅长接口正常、双接收器、拔插和关停；保持 C532、C548 的目录偏好。

**槽位容量以接收器自报为准（2026-11-11）**：`0xB5` 子寄存器 `0x03` 返回接收器信息，**参数区 `[6]` = 配对槽位容量**（相对 feature 缓冲即 `resp[8]`，序列号在 `resp[3..6]`）。`LogitechPlugin.ProbeSlotCount` 每开一次句柄读一次，成功就覆盖目录 `maxSlots`，失败/越界才退回目录值——目录是静态表，自报值是这颗固件的事实。只接受 `1..6`，且校验 `resp[2]` 是子寄存器回显，偏移对不上时宁可读不到。判据同 Solaar `extract_max_devices`（读不到时退回 `product_info["max_devices"]`）与 OpenLogi `get_receiver_info`。**只对目录登记过的接收器 PID 探**：设备本体 PID 不在接收器表里，对 `0xFF` 读 `0xB5` 只会白等一个超时。**局限**：`PreferShort` 的接收器（Unifying / Nano）走短报文句柄，凑不出 9 字节响应，这两族实际仍以目录值为准——不是缺陷，目录对它们的登记本来就对；日志里会留一条 Debug 说明退回了。**C548 真机（2026-11-11）**：`0xB5/0x03` 三次读取均无回包（同会话 Root.Ping 正常），确认该接收器不提供此子寄存器；`ReportedSlotCount` 保持 null，`SlotCapacity` 取目录 6 槽。详见 §1.1。

| 新设备类型 | 怎么扩展 |
|---|---|
| 新的 HID++ 鼠标 / 键盘 / 演示器（已有特征） | **零代码**——ping + GetFeature 自动发现 |
| 新的接收器族（确认 PID / 槽位 / 长短偏好后） | 在 JSON `receivers` **加一行** |
| 某 WPID 电压曲线与默认锂电差很大 | JSON `wpidCurves` + `voltageCurves` |
| 全新电量特征 ID，或根本不是 HID++ | **改 C#**（耳机 / Centurion / 仅 G HUB 等） |

蓝牙罗技走标准 GATT `0x180F`（`BleBatteryWatcher`），不在此插件。

**本机 Logi Bolt 接收器 `046D:C548` + MX Master 3S（2026-10-08）：**
- 必须走 20 字节长接口（usage `FF00/0002`，report **0x11**）；旁边 7 字节短接口（`0x10`）对 Bolt 鼠标不应答，应跳过（目录 `reportPreference=long`）。
- Unifying（`C52B`/`C532`）目录保留短接口优先。仅 C52B 允许在短接口整轮无响应后重试同一物理接口的长集合。
- 把 `0x10` 补零写进长接口 → 驱动 `ERROR_INVALID_FUNCTION`（与北通硬编码错 report ID 同类）。
- `Request()` 返回缓冲从 feature 字节起，**参数在下标 2**：GetFeature 下标 / 电量% / 充电态分别是 `resp[2]` / `resp[2]` / `resp[4]`（旧代码读 `resp[0]` 会把 feature 下标当成电量）。
- 发现 ping 醒着约 1s 才回，超时宜 ≥1.5s；设备名走 `GetFeature(0x0005)` 再 GetCount + **按块**取正文（一帧一个字符的读法在长营销名上会撞上限，见 §1.2）；设备类型优先读接收器配对寄存器 `0xB5`（Unifying `0x2N` / Bolt `0x5N`），读不到再 `DeviceKindGuesser`。
- Unified Battery `0x1004`：**func 1 = GetStatus**（电量% + 充电态），**func 0 = GetCapabilities**（不能当电量，**也不做回退**——func 1 超时一次就会锁到档位数上，见 CR-164）。组装请求必须 `(feature<<8)|(func<<4)`，写成 `|func` 会被 SwId 补丁抹成 func 0（真机曾把 Capabilities 的 15 误当电量，充着电也读不到 charging）。
- **实时充电**：插拔电时设备会发 HID++ 自发通知（`sw` 低 4 位=0，payload 与 GetStatus 同布局）。插件后台 `PumpNotifications` 只读不写，经 `StatusPushed` 即时 Upsert——不必等 60 秒轮询（与 Logi Battery Dashboard 同源）。未知 `devIdx` 的通知会当场补 ping 发现。
- 每次 `Attach` 按目录槽位数补扫尚未发现的索引（接收器上第二台不必等重启）。

**接收器身份（M4-3B-2B1，2026-11-11 全量开放）**：`AddDevice` 在非 Direct 路径、且 `HidppCatalog.FindReceiver` 的记录带 `familyDisplay` 时填 `ReceiverIdentity(Role: null, Family: 枚举派生, DisplayName: 目录 familyDisplay, IconKey: 目录 familyIcon)`。目录登记的族（Bolt / Unifying / LIGHTSPEED / Nano / Legacy27Mhz）**一律填身份**，未收录 PID 与 Direct 路径保持 `null`。身份只是"这颗 PID 属于哪一族"的目录事实，**不蕴含链路结论**——`Connection` 由 `LogitechConnectionPolicy` 另一个策略单独门控（见下段），两者都只读目录、互不引用。`DisplayName` 来自 `logitech-hidpp.json` 的 `familyDisplay`（C548 = `Bolt`），图标来自 `familyIcon`（语义 key：`bolt` / `unifying` / `nano` / `lightning` / `multi` / `wireless`），插件代码不再写协议名字面量；设备列表用它们在链路徽标旁显示体系标签（`DeviceConnectionInfo.ReceiverLabel` / `ReceiverIconKey`）。族→图标当前一对一：Bolt `bolt`、Unifying `unifying`、Nano `nano`（小插头）、LIGHTSPEED `lightning`、Legacy27Mhz `wireless`；`bolt` / `unifying` 直接复用 OpenLogi（MIT / Apache-2.0）的官方 path，2026-11-11 用户授权，其余为自绘几何。`ReceiverIdentity` 描述接收器/传输通道，不是鼠标本体；`DirectDevice`、认领、去重、`SlotId` 与配对读取逻辑未改。

**接收器槽位连接推断（M4-3B-2B2；2026-11-11 由"仅 Bolt"放开到全 2.4G 族）**：`AddDevice` 在**非 Direct、接收器 PID 经 `HidppCatalog.FindReceiver` 查到的记录属于 2.4G 族（Bolt / Unifying / LightSpeed / Nano）、且槽位落在容量内**时填 `Inferred(Wireless24G)`。**容量 = 接收器自报值优先、目录 `maxSlots` 兜底**（见上段 `0xB5/0x03`）：C518 目录只登记 1 槽，但若它自报 6，槽 2 也算有证据。未知 PID 既没有目录记录也没有自报值，不借默认 6 槽当证据，只能 Unknown。Direct `0xFF`、空槽、越界槽位、未收录 PID 与 PID 缺失一律保持 `Unknown`。**27MHz 与 Unknown 族不推断**：前者不在 2.4GHz 频段、`ConnectionKind` 无对应值；后者目录没定性。该门**不读 `0xB5` 配对寄存器**（`0x2N`/`0x5N`），与 CR-153 的配对布局无关——判据只有"目录族 + 槽位容量"两项，`0xB5/0x03` 读的是容量不是配对信息。**放开的依据**是这几族的协议同源：OpenLogi 的接收器注册表（`crates/openlogi-device-registry/src/receiver.rs`）把 Nano 与 LightSpeed 一律记为 `ReceiverProtocol::Unifying`，只有 C548 记为 `Bolt`，即槽位枚举与寻址是同一套 HID++ 1.0 寄存器流程，族名只影响展示。Slot Ping 只证明该槽位路径有 HID++ Root 响应，不证明设备在线、电量可读或真实链路已直接确认，来源固定 `Inferred`，不升级为 `DeviceReported`。**C548 真机（2026-11-11）**：槽位 1 落在目录 6 槽内，推断 `Inferred(Wireless24G)`；`0xB5/0x03` 无回包、走目录兜底。Unifying / LightSpeed / Nano 三族的槽位枚举仍未实测，见 CR-156 与 §1.1。

**HID++ 报文层（字节级；实现见 `Plugins/Logitech/HidppIO.cs` / `HidppCodec.cs`）：**

| 报文 | 布局 |
|---|---|
| 短（7 字节） | `[0x10, devIdx, feature, (func<<4)\|sw, p0, p1, p2]` |
| 长（20 字节） | `[0x11, devIdx, feature, (func<<4)\|sw, p0..p15]` |
| 错误响应 | `data[0]` = `0x8F`（1.0）/ `0xFF`（2.0）；`data[1..2]` 回显请求前两字节；`data[3]` = 错误码 |
| 设备自发通知 | `sw` 低 4 位 = 0（本应用请求应答用 SwId `0x0B`，据此区分） |

**各特征的电量 / 充电编码（实现见 `HidppCodec.cs`）：**

| 特征 | 编码 |
|---|---|
| Battery Voltage `0x1001` | 大端毫伏 + flags；`bit7`=充电中、低 3 位 `1`=充满、`bit5`=危急 |
| ADC Measurement `0x1F20` | 大端毫伏 + flags；`0x01`=放电 / `0x03`=充电 / `0x07`=充满 |
| Unified Battery `0x1004` 充电状态码 | `0`=放电、`1`=充电、`2`=慢充、`3`=充满、`4`=**充电故障**（→ Unknown，不能报充电中） |
| Battery Status `0x1000` 充电状态码 | `0`=放电、`1`=充电、`2`=**几乎满**、`3`=充满、`4`=**慢充**、`5`/`6`/`7`=无效电池/过热/其它错误（→ Unknown） |
| 配对信息 `0xB5` 字节布局 | Unifying `0x2N`：参数区 `[3..4]`=WPID、`[7]`=kind；Bolt `0x5N`：`[1]`=kind、`[2..3]`=WPID（小端，交换后成大端） |
| 设备名称/类型 `0x0005` | func 0 = 名称字符数（代码上限 64 只为防坏字节，不是协议值）、func 1 = 按起始下标回**一块**正文（长报文 16 字符 / 短报文 3 字符，不回显下标）、func 2 = 营销类型字节 |

**设备类型的判定顺序**：`0x0005` func 2 的营销类型（权威，能正确区分触控板/轨迹球/演示器）→ 配对寄存器 `kind`（粗，会把触控板报成键盘鼠标）→ 按产品名猜。没有对应 `DeviceKind` 的类型（触控板、演示器、接收器、摄像头等）一律回 `Unknown` 交给下一级，不硬套。2026-11-01 加入 func 2；此前只用配对寄存器。

### 1.1 C548 + MX Master 3S 真机验证（2026-11-11）

**环境**：Debug 构建，基线 `2490d70712750e331d7aa5b5b3e5cf4280056d2b` + 本轮工作区改动（未提交）；接收器 `046D:C548`（Bolt），鼠标 MX Master 3S；长接口 `usage 0xFF00/0x0002`，report `0x11`。

| 证据级别 | 内容 |
|---|---|
| 官方资料确认 | 无。Logitech 未公开 HID++ 1.0 寄存器文档，不能把开源实现当成官方保证。 |
| 开源实现交叉验证 | Solaar `Registers.RECEIVER_INFO = 0x2B5`、`read_register = 0x8100 \| (reg & 0x2FF)` → 请求 `0x83B5`；OpenLogi `get_receiver_info` 用 `0xB5/0x03`、参数 `[0,0]`，容量在响应 `[6]`（相对寄存器回显缓冲）。两者一致，`83 B5 03` 帧顺序正确。 |
| VigilWatt 代码支持 | `ProbeSlotCount` 每句柄一次、只对目录登记 PID 发 `0x83B5/0x03`；`TryParseReceiverSlotCount` 校验 `resp[2] == 0x03`、容量 `resp[8]` 在 `1..6`；失败留 null，`SlotCapacity` 回退目录 `maxSlots`。 |
| VigilWatt 真机验证 | 同会话 `Root.Ping dev=1` 0.609s 回包；`0x83B5/0x03`、`0x51`、`0x61` 各 3s 零回包、无 `0x8F`/`0xFF` 错误帧，重试 `0x03` 仍无回包。`ReportedSlotCount = null`，C548 目录 `maxSlots = 6` → `SlotCapacity = 6`；槽位 1 推断 `Inferred(Wireless24G)`。`wpid = -`，类型 Mouse（`0x0005` 营销类型兜底）；DPI = 1000（`DeviceReported`）；`0x8060/0x8061` 无应答，回报率 Unknown。设备列表显示鼠标图标 + `2.4G` 徽标 + 独立 `Bolt` 图标/文字，名称为 MX Master 3S。 |
| 尚未验证 | C548 的 `0xB5/0x5N` 配对信息与 WPID（同样无回包）；Unifying / LightSpeed / Nano 的槽位枚举；27MHz 是否要加 `ConnectionKind`；深色主题视觉（用户 2026-11-11 明确跳过）；离线行真实截图（文案/取色已有单测）。 |

**原始响应**（`scripts/probe-bolt-receiver-info.py` 的输出）：

```text
[Root.Ping dev1] write 11 01 00 1B 00 00 5A ...
  +0.609s raw=11 01 00 1B 04 05 5A 00 ...   -> MATCH
[RECEIVER_INFO 0xB5/0x03] write 11 FF 83 B5 03 00 00 ...
  -> no match within 3s（无 raw 回包）
[BOLT_PAIRING 0xB5/0x51] write 11 FF 83 B5 51 00 00 ...
  -> no match within 3s
[BOLT_CODENAME 0xB5/0x61] write 11 FF 83 B5 61 01 00 ...
  -> no match within 3s
[RECEIVER_INFO retry] write 11 FF 83 B5 03 00 00 ...
  -> no match within 3s
```

**日志证据**（`data/logs/app-2026-11-11.log`，20:46 启动）：

```text
20:46:17.941 [WARN] HID++ 响应超时 dev=255 req=0x83B5 report=0x11
20:46:25.090 [WARN] HID++ 响应超时 dev=255 req=0x83B5 report=0x11
20:46:26.330 [INFO] 发现罗技设备 devIdx=1 proto=4 kind=Mouse wpid=- name=MX Master 3S conn=Wireless24G/Inferred
20:46:32.390 [INFO] 罗技电量更新: MX Master 3S 95% Discharging
20:46:33.973 [INFO] 罗技指针遥测更新: MX Master 3S dpi=1000 rate=-Hz
```

**结论**：C548 身份 = Bolt；容量读取是“请求正确、设备不响应”，目录 6 槽兜底是已实测的安全路径；槽位 1 的 `Wireless24G` 是 `Inferred`，不是设备上报；WPID 与回报率仍 Unknown。**不要**把 C548 的接收器 PID 写进鼠标本体身份，也不要把 `Inferred` 升级成 `DeviceReported`。

### 1.2 C53F（G304）的两个识别缺陷（2026-11-13 日志，2026-11-16 修）

**环境**：Debug 构建，接收器 `046D:C53F`（G304 官方 `C-U0008` Nano 接收器，罗技规格页写作 "Nano receiver"，无线技术是 Logitech G 2.4 GHz），槽位 1 是 G304。证据是 `data/logs/app-2026-11-13.log` 的 18:01–18:03 段，**不是**本轮新采的样本。

**缺陷一：长营销名被 32 字符上限挡死。** 发现阶段 `name=罗技设备 1`，同时 `kind=Mouse`（来自 `0x0005` func 2）、电量 90%、DPI 1600 / 1000 Hz 全部正常——坏在名字这一环。判定过程：

- 整段发现**没有任何 `HID++ 响应超时`**（`0x0005` func 0/1 都没有），而同一次发现里 func 2 成功 → feature 存在、帧有回包，是代码自己把结果判成无效。
- 旧实现 `resp[2] is 0 or > 32` 直接丢弃，且 func 1 按"一帧一个字符"读。G 系自报的是长营销串（G304 = `G304 Lightspeed Wireless Gaming Mouse`，**37 字符**），正好越过 32。
- 另一种会走到同一现象的分支是 func 0 回 `0x8F` 错误帧（`HidppIO.ReadMatching` 对错误帧静默返回 null，同样不留日志），当时未排除。
- 修法（2026-11-16）：func 0 只校验 `1..64`，func 1 改为**按块**读（长报文 16 字符、短报文 3 字符，末块按剩余长度截断），拼完再拒非可打印字符（防 GetCount 回垃圾值拼出不可见串）。37 字符从 37 次往返降到 3 次。**该修法尚未真机复验**（CR-163）。
- 交叉对照：OpenMouse（`@openmouse/protocol` 0.59.0 `dist/drivers/logitech/hidpp.js` `readName`）就是 `offset += 16` 的分块读法、无 32 上限——用户报告同一台鼠标在那边能正确显示型号。

**缺陷二：32 字节扩展集合被当成第二台接收器。** C53F 同时暴露三个 HID++ 集合：7 字节（`FF00/0001`，`0x10`）、20 字节（`FF00/0002`，`0x11`）、32 字节（`FF00/0004`，`0x20`）。旧 `ShouldSkipInterface` 只分 short(<20)/long(≥20)，20 与 32 都被认领成独立会话（`_sessions` 按 device path 键），而 32 字节那条对 HID++ 请求**零回包**：18:01:32 / 18:02:14 / 18:03:14 各重开一次句柄、每次 3 次超时后「整轮无应答」丢弃，60 秒循环。C548 只有 COL01/COL02（无 32 字节集合），所以本机 MX Master 3S 一直没暴露这个问题。风险不止空转：它一旦应答，同一台鼠标会按两个路径哈希 ID 出两行。修法：`PreferLong` 下，扩展集合（`OutLen > 20`）只有在**同 PID 没有 20 字节同伴**时才认领。

**日志原文**：

```text
18:01:14.157 罗技跳过冗余接口（偏好=PreferLong）: USB Receiver [VID_046D&PID_C53F] usage=0xFF00/0x0001 in=7 out=7
18:01:14.162 罗技 HID++ 接口打开: USB Receiver [VID_046D&PID_C53F] usage=0xFF00/0x0002 in=20 out=20 report=0x11
18:01:19.506 发现罗技设备 devIdx=1 proto=4 kind=Mouse wpid=- name=罗技设备 1 conn=Wireless24G/Inferred
18:01:32.596 罗技 HID++ 接口打开: USB Receiver [VID_046D&PID_C53F] usage=0xFF00/0x0004 in=32 out=32 report=0x20
18:01:37.925 罗技接收器整轮无应答（第 1 次），丢弃句柄稍后重开
18:01:38.235 罗技电量更新: 罗技设备 1 90% Discharging
18:01:39.395 罗技指针遥测更新: 罗技设备 1 dpi=1600 rate=1000Hz
```

**产品图连带**：名字读不到时列表显示占位名，详情页无型号、无图。即使名字读对，`device-images/logitech/G305/manifest.json` 的 `displayNames` 也必须包含长名变体——`DeviceImageCatalog` 是**整串**归一化精确比较，`g304` 匹配不到 `g304lightspeedwirelessgamingmouse`。其余 15 个 G 型号的变体仍待真机核对（CR-160）。

## 2. PRO X 2 LIGHTSPEED（Centurion）

**适用范围**：LIGHTSPEED 2.4G 接收器 `046D:0AF7` 的 vendor HID collection `UsagePage=0xFFA0, Usage=0x0001`，输入/输出报文均至少 64 字节。此接口不是 HID++ `0xFF43`。蓝牙由项目通用经典蓝牙监视器读取 Windows 电量属性，不经过 Centurion 插件；USB 有线模式当前不认领。

**协议依据**：HeadsetControl 的 PRO X 2 设备说明标出 PID `0x0AF7`、`0xFFA0:0x0001`、64 字节 report `0x51`；其已公开的只读 legacy 电池查询为固定报文 `51 08 00 03 1A 00 03 00 04 0A` 后补零至 64 字节。预期应答以 `51 0B` 开头，`[8]=0x04`，电量在 `[10]`（0–100）。VigilWatt 只发送该固定查询，不枚举 feature / 命令。

| 字节 | 含义 | 当前处理 |
|---|---|---|
| 请求 `[0..9]` | 固定电池状态请求 | 每次探测 / 轮询最多发送一帧 |
| 响应 `[0]` / `[1]` | report `0x51` / 电池应答 `0x0B` | 严格匹配 |
| 响应 `[8]` | 电池项标记 `0x04` | 严格匹配 |
| 响应 `[10]` | 电量百分比 | 超出 0–100 即丢弃 |
| 响应 `[12]` | 充电状态 | `0x00` 放电、`0x02` 充电；其余 Unknown，待本机核验 |

来源中的独立真机报告对充电状态 `0x03` 的解释与 HeadsetControl 当前 legacy 解析不完全一致，因此 VigilWatt 暂不把 `0x03` 推断为“已充满”。设备至少需要开机并与接收器连接才能通过电量应答认领；休眠 / 关机的离线事件未在此处实现。写入始终受现有“罗技”插件开关控制；Centurion 连续 4 次查询无应答才熔断并标记离线（默认其他主动查询插件仍为 3 次），按项目退避策略重试。2026-10-23 真机拔下充电线时，连续 3 次短时查询失败但耳机仍正常使用，下一轮查询成功；因此为 Centurion 额外容忍 1 次失败，避免短暂链路抖动造成离线闪烁。

**真机验证（2026-10-23）**：Windows PnP 枚举到 `046D:0AF7`；VigilWatt 扫描出 16 个 HID 接口，并以 `UsagePage=0xFFA0 / Usage=0x0001`、IN/OUT 各 64 字节、report ID `0x51` 认领 PRO X 2 LIGHTSPEED。Centurion 查询成功解析为 **45% / Discharging**；充电测试时应用显示 **43% / Charging**，设备页有闪电标识及“充电中，暂停估算”，更新时间 18:37:43（用户提供的真机截图）。这确认了应用对充电状态的端到端呈现；截图未包含原始响应字节，故未独立核验状态字节 `0x02`。测试使用临时数据目录，未改正式设置；进程日志显示以管理员 / High 完整性运行。

同机 `046D:C54D` 接收器上的 HID++ 设备也显示为 PRO X 2，读到 78%；用户确认这是另一台鼠标，不是耳机。休眠时应用标记离线、唤醒后恢复为充电中并重新上线（用户截图：18:41:46 离线、18:43:51 在线，电量均为 43%）。插件关闭零写入已于 2026-10-23 按后文方式核验；蓝牙模式另由通用经典蓝牙监视器真机读到 Windows HFP 电量，USB 有线模式未覆盖。

**诊断版补充验证（2026-10-23，2.4G）**：用户在 19:29 后、19:30 前插入充电线，约 19:31 拔下。诊断日志 `app-2026-10-23.log` 记录 19:29:10 首次读到 53% / Discharging，19:30:10 读到 53% / Charging，19:31:10 仍为 53% / Charging，19:32:10 读到 55% / Discharging。之后轮询每分钟一次，查询耗时约 8–13 ms。与用户截图一致：19:32:11 鼠标行更新时间为 19:32:11，耳机为 19:32:10；诊断版的成功读数时间戳现能同步到列表，即使状态未变化也会刷新。按用户给出的约略插拔时间，状态在下一分钟轮询中反映，延迟约不超过 70 秒；这是分钟级轮询的实测表现，不代表更快的事件通知。此轮用日志确认了系统返回的解析值和截图状态，但原始响应字节未落日志，故未单独复核充电状态字节。插件关闭零写入见下段；USB 有线模式未覆盖。

**插件关闭核验（2026-10-23）**：用户在诊断版设置中关闭“罗技”，并保持应用运行约两分钟。设置文件记录 `PluginEnabled.Logitech=false`；日志于 19:42:40.058 记录 Logitech 插件卸载、释放 1 台 Centurion 设备、HID++ 插件释放 1 个接收器会话，并移除 2 台罗技设备。最后一条 Centurion 查询在 19:42:11.534；禁用后的约两分钟内没有新的查询记录。代码检查确认 Centurion 查询在 `WriteOutput` 前检查 `WritesEnabled`，HID++ 唯一写点也由 `WritesAllowed` 拦截。由应用日志、设置与代码闸门可确认 VigilWatt 在开关关闭后停止了罗技通信；本次没有 USB 总线级抓包，因此结论范围是 VigilWatt 本身。

**蓝牙补充验证（2026-10-23）**：用户将 PRO X 2 切换并连接到 Windows 蓝牙音频。VigilWatt 日志 19:50:08.330 将经典蓝牙设备 `PRO X 2` 识别为耳机，19:50:15.017 记录 `经典蓝牙电量(HFP 节点): PRO X 2 60%`；同一时刻用户截图中 Windows 蓝牙设置与 VigilWatt 蓝牙行均为 60%。这是 Windows HFP 设备节点电量属性的端到端验证，不是 BLE GATT，也没有使用 Centurion / Logitech HID++ 查询。VigilWatt 同时显示另一条 2.4G 耳机接口离线（55%），符合切换离开 LIGHTSPEED 模式后的表现；鼠标仍独立显示 77%。用户 G HUB 截图将 77% 鼠标标为 PRO X SUPERLIGHT 2、55% 耳机标为 PRO X 2 LIGHTSPEED，因此经典蓝牙类型确认是耳机且原始名称为 `PRO X 2` 时，将列表名规范为 `PRO X 2 LIGHTSPEED`；其他名称不作型号推断。列表提示“采集不足”是剩余时间估算还未满足多个时间点，不影响当前 60% 电量读数。

详细来源见 [sources.md](../sources.md)；外部协议参考：[HeadsetControl PRO X 2 实现](https://github.com/Sapd/HeadsetControl/blob/master/lib/devices/logitech_gpro_x2_lightspeed.hpp)、[LogitechBatteryMonitor 协议与实机记录](https://github.com/Recopec/LogitechBatteryMonitor)。两项目均注明 GPL-2.0；本项目只参考公开协议事实，未复制其实现代码。

## 3. 通知派发与递归事故（issue #55）

**事故**：G102 Lightsync 上有线 HID++ 通道的 `WriteOutput` 恒报 `ERROR_INVALID_PARAMETER`，对端永不回包；等包窗口里到达的每条通知都被同步 `Invoke` 给订阅方，订阅方（`OnHidppNotification → TryDiscoverSlot`）又发新请求 → 同线程重入 `lock (_ioGate)`（Monitor 可重入，锁拦不住）→ 栈耗尽 `0xc00000fd`。贡献者转储实测 **1335 层完全同构的调用环**。

**修法（三层，均在 2026-11-01 落地）**：

| 层 | 位置 | 做法 |
|---|---|---|
| 通知不再内联回调 | `HidppNotificationQueue` | 读报文的一方只入队；`Drain` 在 `_ioGate` **之外**执行，`Interlocked` 守卫保证派发期间重入只入队（由外层循环接手），递归变平循环 |
| 通知不再就地发现 | `LogitechPlugin.OnHidppNotification` | 未认过的槽位只记进 `PendingDiscover`，由监听线程在 `PumpNotifications` 返回后补发现，一拍只探一个 |
| 写不通就停手 | `HidppIO.Request` | `WriteOutput` 失败即停写 **30 秒**，冷却期内不写不读不派发 |

配套两条：队列上限 256 条（超出丢最旧并计数）、单次泵出预算 200ms（**按时间不按条数**，否则 N 条 × 请求超时会把线程占满几分钟）。

**空槽冷却**：`TryDiscoverSlot` 过去先 `EmptySlotUntil.Remove` 再 `Ping`，等于通知路径完全绕过 5 分钟负缓存——每来一条通知就重探一次，是递归的放大器。现在对所有调用方一律先查冷却。

**未修**：G102 那条接口本身写不进去是另一个问题（疑似该走 `SetOutputReport` 而非 `WriteOutput`），并入 `reviews/BACKLOG.md` 的 CR-88 一起查，要设备才能验。

## 4. 指针遥测（DPI / 回报率，只读）

**范围**：HID++ 2.0 鼠标，接收器槽位与直连共用同一套查询。只发 `Root.GetFeature` 与"读当前值"的 func，不写任何配置（`hardware/safety.md` §1）。

| 用途 | Feature | func | 响应（参数区，即 `resp[2]` 起） |
|---|---|---|---|
| 当前 DPI | `0x2201` AdjustableDpi | 2 = getSensorDpi | `[0]`=传感器回显、`[1..2]`=DPI 大端 |
| 当前 DPI（扩展） | `0x2202` ExtendedAdjustableDpi | 5 = getSensorDpiParameters（长报文） | `[1..2]`=dpi_x、`[3..4]`=默认 dpi_x、`[5..6]`=dpi_y |
| 回报率（毫秒） | `0x8060` ReportRate | 1 = getReportRate | `[0]`=间隔毫秒（1..8） |
| 回报率（码表） | `0x8061` ExtendedAdjustableReportRate | 2 = getExtendedReportRate | `[0]`=下标 0..6 → 125/250/500/1000/2000/4000/8000 Hz |

**证据等级**
- **Confirmed（源码互证）**：OpenLogi `crates/openlogi-hidpp/src/feature/adjustable_dpi.rs`（`get_sensor_dpi` 取 `payload[1..2]` 大端）、`extended_dpi.rs`（func 5 长报文，`dpi_x` 在 `payload[1..2]`）、`report_rate.rs`（func 1 返回 1..8 毫秒）；Solaar `lib/logitech_receiver/settings_templates.py` 的 `AdjustableDpi`（read_fnid `0x20`）、`ExtendedAdjustableDpi`（`0x50`）、`ReportRate`（`0x10`）、`ExtendedReportRate`（`0x20`）与之一致。两者都是公开实现，不是罗技官方规范，属互证而非官方保证。
- **Confirmed（真机）**：`046D:C548` + MX Master 3S 读回 `DPI=1000`（2026-11-10，日志「罗技指针遥测更新」）。
- **Unknown（真机）**：同一台鼠标对 `0x8060` / `0x8061` 都不应答，回报率保持空白。**不能**因为 MX 系列标称 125Hz 就补 125。

**实现要点**（`LogitechPlugin.RefreshPointer` / `HidppPointerCodec`）
- 只在电量读取成功之后跑，间隔 2 分钟：DPI 只有按 DPI 键才变，不跟 60 秒电量节拍。
- feature 下标首次查询后缓存，查不到记 0 且**不再重探**（不支持的 feature 每次都要等满超时）。
- 探测超时 600ms（电量读仍是 3s），不拖慢整轮轮询。
- `0x2201` 优先；只有接口是长报文（`HidppIO.IsLongMessage`）才退回 `0x2202`。
- 解析全在 `HidppPointerCodec`（纯函数）：DPI 只取 X 轴，`DpiY` 留空——单传感器设备两轴相同，不复制 X 冒充双轴。
- 来源记 `DeviceReported`（设备直接回答的当前值），不是 `Inferred`；读不到就保持 `Unknown`。

### ADC 状态映射依据（2026-12-27）

[Linux HID++ 驱动](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-logitech-hidpp.c#L1913-L1943) 的 `hidpp20_map_adc_measurement_1f20` 对 01、03、07 分别返回放电、充电、充满，对 0F 和其他码返回未知。仅收窄未知码的状态映射，沿用现有电压范围及曲线。[Solaar](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/hidpp20.py#L2271-L2277) 的 bit0 判据与 Linux 不同，未据此增加丢帧条件。以上为开源实现对照，待具体型号真机复核。
