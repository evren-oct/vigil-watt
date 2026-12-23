# 雷蛇 Razer (VID_1532) —— 经典 90 字节 feature 协议 —— ✅ 插件已落地（会写帧，默认关闭）

> 2026-12-23 更新：§1–7 为原协议证据；新运行实现、授权和边界以 §8 为准。
> 2026-10-24 新增。结论来自本机真机验证（毒蝰 Viper V4 Pro 接收器）+ 公开逆向成果交叉核对。
> 改协议代码前先读本文；写入边界见 [safety.md](../safety.md)。

**协议出处**（公开逆向，多实现交叉验证）：
- [openrazer/openrazer](https://github.com/openrazer/openrazer)：`razer_report` 帧结构、`0x07/0x80` 电量命令、`0x07/0x84` 充电命令、事务号表；
- [xzeldon/razer-battery-report](https://github.com/xzeldon/razer-battery-report)：设备 PID 表与"部分型号不报充电"的说明；
- [etherfun/razer-taskbar](https://github.com/etherfun/razer-taskbar)：HID 直读实现与响应校验顺序（status 先于 echo）；
- 雷蛇官方网页驱动 `synapse.razer.com/products/229/`：确认 `{productId:229, dongleId:230}` 与 `floor(raw/255*100)` 缩放口径。

## 1. 接口：认长度，不要认 usage page

同一台毒蝰 V4 Pro（接收器 `1532:00E6`）有**两条互不相干的厂商通道**：

| 接口 | usage | 报告 | 用途 |
|---|---|---|---|
| `MI_03`（interface 3） | `0x000C/0x01` 消费控制 | **feature 91 字节**（90 载荷 + report ID） | **经典协议，电量走这里** |
| `MI_04`（interface 4） | `0xFF13/0x01` 厂商 | in `0x07` / out `0x06` / feature `0x14`，各 61 字节 | Synapse 4 新架构，语义未逆完，别碰 |

**教训**：第一版按 `usage_page >= 0xFF00` 过滤，正好把 91 字节那条漏了，于是误判"经典协议不存在"。
认领判据用 **`FeatureReportLength == 91` + 已知 PID**，一条就够。

PID 关系：`productId = 0x00E5`（鼠标本体），`dongleId = 0x00E6`（接收器，无线使用时枚举出来的是这个）。

## 2. 帧结构（90 字节载荷，report ID 0x00）

| 偏移 | 字段 | 查电量取值 |
|---|---|---|
| 0 | status | `0x00`（请求） |
| 1 | transaction_id | `0x1F`（本机验证；无应答时可试 `0xFF`） |
| 2..3 | remaining_packets | 0（大端） |
| 4 | protocol_type | 0 |
| 5 | data_size | `0x02` |
| 6 | command_class | `0x07`（BATTERY） |
| 7 | command_id | `0x80` 电量 / `0x84` 充电 |
| 8..87 | arguments | 全 0 |
| 88 | checksum | **payload 字节 2..87 逐字节异或** |
| 89 | reserved | 0 |

**校验不是 CRC-8**。OpenRazer 里函数名叫 `calculate_crc`，实际是 XOR：
`tx=0x1F` 查电量时 `0x02 ^ 0x07 ^ 0x80 = 0x85`。拿这条向量验算，一眼就能发现 CRC-8 是错的。

## 3. 响应解析

`HidD_GetFeature` 返回 91 字节，`[0]` 是 report ID：

```
[0] report id · [1] status · [2] transaction echo · [5] data size
[6] class · [7] command echo · [8..] arguments
```

判定顺序（重要）：**先判 status，再判 echo**。忙/无响应时，应答头可能还是上一条命令的 echo，
先判 echo 会把旧值当新值。

| status | 含义 | 处理 |
|---|---|---|
| `0x02` | 成功 | 取 `arguments[1]`（整包 byte 10） |
| `0x01` | 忙 | 重发 |
| `0x04` | 无响应（**鼠标休眠**） | 重试 1~2 轮后放弃，交给离线策略 |
| `0x03` / `0x05` | 失败 / 不支持 | 放弃 |

## 4. 电量缩放

`percent = raw × 100 / 255`（本机 `raw=0xFF` → 100%，与网页驱动 `floor(data[0]/255*100)` 一致）。
不要按 `<=100 就当百分比` 的启发式：本机满电就报 255，启发式会得到 255%。

## 5. 本机验证记录（2026-10-24）

```
请求  00 1F 00 00 00 02 07 80 00 … 85 00
应答  00 02 1F 00 00 00 02 07 80 00 FF 00 … 85 00   → 100%
充电  00 02 1F 00 00 00 02 07 84 00 00 … 81 00      → 未充电
休眠  00 04 1F 00 00 00 02 07 80 00 00 …           → status=0x04，参数全 0
```

**应用内验收（同日 23:40，本体 PID 有线模式）**：

```
认领雷蛇设备: Razer Viper V4 Pro [VID_1532&PID_00E5]
    usage=0x000C/0x0001 in=0 out=0 feat=91 proto=razer-hid 电量=100 充电=Unknown
```

`0x00E5`（本体/有线）与 `0x00E6`（接收器）两条路径都验过：feature 都是 91 字节、都能读电量。
有线模式下 `0x84` 充电查询没有得到有效应答，充电状态显示 `Unknown`——按"解析失败就退回 Unknown"处理。

充电命令的部分型号不支持（`razer-battery-report` 对 Viper V4 Pro 标注"不报充电"），
本机实测 `0x84` 有应答且返回 0，但仍按"解析失败就退回 Unknown"实现。

## 6. 写入安全

- 本插件**会写 feature report**，因此默认关闭：`AppSettings.PluginEnabled["Razer"] = false`，用户开开关 = 授权。
- 原实现每轮 2 帧（电量 + 充电），失败重试最多 2 轮；新实现见 §8；`ProbeCooldown` 8 秒，满足 15 秒发现节拍的写入上限。
- 只写 `report ID 0x00` 的 91 字节 feature 通道；**不要**往 `0xFF13` 那条 62 字节新通道写任何东西。

## 7. 其他已验证接口

- [Viper V3 Pro SE 无线](../devices/razer-viper-se.md)：`1532:00DF` 的受保护鼠标集合，零访问权限 Feature 句柄，严格校验与独立缩放。
- [BlackShark V2 Pro (2023)](../devices/razer-headset.md)：`1532:0555` 的 PA 音频协议，按会话进入、查询和释放。

这些型号共用品牌开关，分别匹配接口和解析协议，不参与 V4 的事务号学习。
原实现的 PID、缩放与帧样本为 §8 的交叉验证证据；新的会话不再学习全局事务号或盲重发。

## 8. 厂商级目录与协议收敛（2026-12-23）

### 8.1 来源与证据边界

基线 `cf07a740575db036243596d5379247199669bb9c`。以 [运行目录](../../../src/VigilWatt.Core/Plugins/Razer/razer-catalog.json) 的 `devices` 为唯一运行身份入口，`identityLedger` 是第三方/历史证据与适配状态索引，不能授权或参加认领。目录含 169 个参考身份（新增 Pro Type Ultra 有线候选）；R2 为 99 个真实运行身份；R3 账本接入 21 条（19 耳机、2 共享接收器），其中 `0552` 的电压估算暂停常规发布，现为 119 条运行身份、7 条 pending。最新分类与验证以[支持矩阵](../support-matrix.md)为准。软件适配与真机核验是独立状态。含有线、无线、BLE、底座、共享接收器、无电池产品及证据冲突，不能按条数声称支持台数。

优先交叉核对：
- [OpenMouse mouse-protocol 设备目录](https://github.com/OpenMouse-Project/mouse-protocol/blob/da38edb512abda0cabde626f6f60c0aab914e8ae/src/razer/devices.ts)（119 项）与 [逐型号测试记录](https://github.com/OpenMouse-Project/mouse-protocol/blob/da38edb512abda0cabde626f6f60c0aab914e8ae/docs/razer-testing.md)；[keyboard-protocol](https://github.com/OpenMouse-Project/keyboard-protocol/blob/93160d97c15a0169440eac005f116e72a60f5742/docs/razer-support.md) 只提供键盘协议线索、该库未真机测试雷蛇键盘。
- [OpenRazer](https://github.com/openrazer/openrazer/tree/d2ef6275b0a4b8accc30df10993dd0c2ed7f26dd) 的鼠标、键盘类及 charge_level / charge_status 调用链；静态解析明确及继承的电量方法共 86 项。事务号来自驱动具体命令分支而非通用猜测；无充电命令的设备只登记电量线索。
- [HaloBattery](https://github.com/HeyOkay/HaloBattery/blob/ee15d11bf5a360d84db7ef44b9a38930b18ec0fb/docs/protocols.md) 提供 Windows 实测和耳机补充线索。详见候选条目标记；耳机 registry 中的事务号不能当作鼠标 90B 协议。与 OpenRazer 共用源头的条目不是独立真机证据。
- [雷蛇官方 Synapse Web](https://www.razer.com/newsroom/product-news/synapse-web-beta) 用于确认官方覆盖与后续缺口逆向入口；此轮没有声称已逆完官方包。许可证与独立实现见 [协议来源](../sources.md)。历史实现已移动到测试参考目录，只用于对照已知向量，不进入生产 Core。

### 8.2 实现边界

协议入口见 [razer.protocols.json](../../../src/VigilWatt.Core/Plugins/Razer/specs/razer.protocols.json)。品牌级代码 `RazerCatalog`（严格运行目录、指纹、分项许可），`RazerFrameCodec`（首尾校验与百分比），`RazerSession`（句柄内查询、调度、结果与 PA 会话），`RazerPluginBase`（基类集成）。固定字节、偏移、帧长、比例、事务号、窗口与协议分类均在雷蛇 JSON。两种调度 adapter 使用不同 ClaimId、同一品牌 Name；快速组 15 秒发现/8 秒冷却，主轮询组保留 Kraken 限频。非候选身份或错误报告长度/ID、未授权操作在目录或句柄层拒绝。无通用 DSL、无 Core/UI/设置/设备 ID 变更。

V4 90B 与 SE 共享查询帧事实，但缩放和响应校验独立。V4 历史 100% 应答的校验字节存有矛盾（样本写 85，按 XOR 计算为 7A）；保留 V4 基于长度、report ID、状态、事务、命令类和命令回显的解析，不把 SE 严格 XOR 直接套过去。新实现只发送经证据确认的 1F 查询，不盲切事务号；Feature 忙/不匹配时仅在有界窗口读取同一请求的后续响应。SE 保留 60ms 等待与交替；PA 保留唤醒两次、单查询、受控释放；Kraken 每轮单查询并保留主轮询。所有主动操作以 BatteryRead / ChargingRead 分开；明确未提交/撤销不记为失败，未知写终态不重发。PA 释放以传输提交为界，不虚构 ACK；RACE 保留有来源的状态 ACK，Macronix app mode 提交后确认丢失直接隔离路径而不追加猜测恢复帧。阻断只在可信非空完整路径枚举确认目标消失后解除，过滤、归属、重开、空枚举或重建句柄都不解除；V3 五分钟门按协议组与单调时钟跨路径生效。交替查询只返回本轮新获得的字段，充电应答不重提缓存电量。

### 8.3 首个数据化新增型号：Basilisk V4 Pro 接收器

`1532:00E3` 的 Windows 2.4G 电量由 [HaloBattery #514 真实用户对照 Synapse](https://github.com/HeyOkay/HaloBattery/issues/514#issuecomment-7090441354) 确认，OpenMouse 设备目录记录 MI_03、Consumer Control、Feature Report 0 和固件 1.01。只为严格 `MI_03 / 000C:0001 / Feature 91` 开 BatteryRead，复用 `razer-hid`；未满足指纹零发送。充电及有线 `00E2` 不开放。该型号在 VigilWatt 保持 Unverified，运行目录许可并不代表本项目真机已验证；状态以 [支持矩阵](../support-matrix.md) 为准。

### 8.4 已适配待验证批量接入

将 BatteryTray 的 100 条鼠标/键盘只读模型映射（包括报告含 ID 的 91 字节长度、接口 MI、事务号、等待窗口）与 OpenRazer / HaloBattery 的事务号逐条校对。4 条已在旧运行范围，93 条新增为已适配待验证；3 条暂缓：Orochi V2 0095 属蓝牙（不套 USB MI）、00B3 通用 HyperPolling 接收器缺配对身份、0277 Pro Type Ultra 有线在 HaloBattery 被明确暂缓。未把任何无电池设备或无法确认的耳机并入鼠标协议。43 条根据 OpenMouse 目录中显式无电池或明确无电池的基础规格标为不适用；若出现相反证据需复核，不以单纯有线推断无电池。

共 16 个 Feature 变体以一份品牌级模板派生，只变更事务号和等待窗口；协议 `extends` 提供不同 MI 与设备类型。新增全部使用 Feature-only 句柄且只走主轮询；不复制上游重试/忙状态误判，也不提高探测频率；拒绝低于 1% 的睡眠占位回包。命中指定 MI、必要时消费控制 usage、91 字节长度才认领；同 PID+序列号出现多个候选集合时全部跳过而不轮流试发。无序列号的同 PID 多集合/同型号多设备无法可靠分流时同样保守拒绝。

93 个新增身份全部有 BatteryRead 许可；其中 82 项另有独立的充电查询来源，11 项只读电量。充电不支持或证据冲突时，不会广播式尝试。所有新能力保持 Unverified，不将参考项目已测试混同本项目验证。完整软件支持列表与验证状态只维护在 [支持矩阵](../support-matrix.md)，运行许可唯一来源仍为 `devices[]`。

### 8.5 验收与下一步

新 `RazerCatalogSessionTests` 对照历史向量、身份/报告边界、未知命令、校验、分项授权、未知终态、PA 释放及新句柄读数；需要维护者执行构建与单测，并验证原五个身份、00E3 及批量新增 93 项的行为。优先复核 Viper V2/V3 Pro、DeathAdder V3 Pro、Naga V2 Pro 与键盘；其余耳机依据各自通道独立，不从共享 VID 或型号名推断。具体待办见 [BACKLOG](../../reviews/BACKLOG.md)。

### 8.6 R3 剩余协议接入（21 身份，20 条运行）

本阶段按每个设备通信身份的直接来源接入，不把耳机扩展为全 VID 的 90 字节 Feature。参考 [BatteryTray 音频实现](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/razer_audio.rs)、[BatteryHub Razer 耳机](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c745b8f81357fd368a506d3080117f50b14d82f7/src/drivers/razer_headset.cpp)、[HaloBattery 协议事实及真机记录](https://github.com/HeyOkay/HaloBattery/blob/ee15d11bf5a360d84db7ef44b9a38930b18ec0fb/docs/protocols.md)、[Razer Battery Report](https://github.com/xzeldon/razer-battery-report/blob/58f7c7f4b66749f3096d2bc8b07674078ba351b9/crates/razer-hid/src/catalog.rs)。独立实现，未直接复制上游代码；参考项目真机核验与本项目真机状态分离。

| 协议族 | PID | 精确通道与读数边界 |
|---|---|---|
| 90B 共享接收器 | 00A4、00B3 | 00A4 依 OpenMouse 已测试 Generic Desktop Mouse 控制集合，00B3 依 BatteryTray/Razer Battery Report 的 MI0；均 Feature 91、1F、60ms、独占候选；仅代表配对鼠标读数，不声称接收器自带电池或识别具体鼠标 |
| Avnera | 051C、0528 | FF00:0001 / Feature 64 / FF，Nari 限 MI5；检查新鲜头、非零电压，粗粒度百分比；充电期间不发布跳变百分比（公共层保留旧读数），电源状态未知不猜 |
| PA | 053A、0A49 | Barracuda Pro FF00:0000 Report 01；Xbox FF00:0001 MI3 Report 02；进入、一次 GET、释放，不轮试另一种包 |
| MediaTek | 0565、056B、056E、0574 | FF14:0001 Report 02，Chroma 限 MI3；有线 domain 00，接收器 80；序号、状态、方向、数量、校验匹配。Chroma 采用固定 60 与严格回包头 |
| BlackShark V3 | 0576/0577、0579/057A、0A4E/0A55 | MI5 FF14:0001 Report 02；先两条本地只读唤醒，再按权限查询充电和电量；0577 电量请求采用 BatteryTray/OpenRazer 的一个零参数，其他线缆/Xbox 身份采用 BatteryHub/HaloBattery 的明确路径（线缆请求存在来源差异，独立待验）；至少五分钟一轮，拒绝手动刷新、重探或通道切换加速 |
| BlackShark V3 X | 057C、057D、0A5B | MI0 FF82:0001 Feature 64 Report 07，事务、成功状态、长度、类/命令和 XOR 校验；不尝试 FF90 |
| Airoha RACE | 0550、0552 | FF00:0001 Report 02 / FF00:0000 Report 01，64B；分别使用 YS-Tech CRC16 状态 ACK 与 Macronix app mode，严格有界流组帧及本地模式恢复；0550 运行目录只读原始百分比；0552 保留电压解析与换算研究，因缺少结构化电量来源/可信度模型暂停常规发布。 |

- R3 账本 21 条中 20 条进入运行目录，全部主轮询组、默认品牌关闭。运行身份中 19 条包含充电能力读取许可（Avnera 为同一条 GET 的状态字段），0550 仅电量许可；`0552` 保持 pending 且无主动许可。两类 RACE 的桥接模式必须释放，未确认则阻断该 HID 路径直至后续可信非空完整枚举确认路径消失；不进行盲重试。使用品牌独立状态机而非通用 Core 或 DSL；RACE 固定结构、CRC 多项式及会话控制为带注释的协议常量例外。
- V3 等限频使用单调时钟，路径级门覆盖同路径重开/手动刷新，协议组门覆盖同 PID 换路径及线缆/接收器切换，插件关闭再开不重置。组只按 JSON `radioGroup` 隔离，不扩张到整个雷蛇品牌；相同协议系列同时在场时先保留线缆候选，不合并跨 PID 设备身份/历史，也不因限频合并记录。
- 本轮不建立新后台监听，不伪造缓存为新读数；V3 唤醒后的初次失败可能再等五分钟，本期以避免音频链路重置优先。RACE 0552 不采七个电压样本、不依波动推断充电，估计百分比需与实际设备校对。0550 线缆状态曾与真实充电不一致，故暂不开放充电。
- 公开来源可用于自主适配，不代表该型号每种固件/连接已真机确认。特别复核 RACE 撤销、断电后的恢复；V3 有线与 Xbox 版本的请求长度和校验；Avnera 粗读数过滤与旧值展示；双设备、双连接通道的保守抑制。参见 CR-197。

### 8.7 六个未开放主动路径的身份

| PID | 已查证事实与处理 |
|---|---|
| 0095 | Orochi V2 Bluetooth；OpenRazer 和 BatteryTray 有记录；VigilWatt 现有 BLE BatteryLevel / Windows 经典蓝牙属性路径独立，未证实本型号会暴露系统电量，不套用 USB 接口 |
| 0277 | Pro Type Ultra USB；BatteryTray 明确 MI2/1F/91B，HaloBattery 仍明确暂缓该有线身份；待精确抓包或真实回包以解决冲突 |
| 0556、0557 | HaloBattery 存在 PA 与 90B fallback，0556 有合成测试，0557 先走通用路径；未找到可单独确认两种 PID 的确切 Windows 集合/真实回包，不把试探式 fallback 移植 |
| 0039 | [Razer 官方 Orochi 2013](https://www.razer.com/newsroom/product-news/updated-features-on-the-razer-orochi-mobile-gaming-mouse-lets-you-game-longer-on-the-go) 使用 AA 电池，USB/经典蓝牙双模；OpenMouse 只给通用有电池模型，待真实 USB 或 Windows 蓝牙电量证据 |
| 0A54 | HaloBattery 真机记录表明 V3 X Xbox 的 USB 身份缺少 FF82:0001，接收器无线链路也断开；不把接收器 0A5B 的 Feature 07 套在有线上；需要独立读取路径，否则明确该连接方式无法提供电量 |
