# AULA 狼蛛键盘、鼠标与耳机电量协议

> 2026-12-25 · [运行目录](../../../src/VigilWatt.Core/Plugins/Aula/aula-catalog.json) · [官方来源快照](../reference/aula-sources.json) · [支持矩阵](../support-matrix.md)
>
> 本轮新增 6 条有条件查询，5 条仅接收。SC360 沿用英菲克插件，F108 Pro 沿用高斯插件。G9 独立被动监听。均未在本项目进行新的 Windows 真机验收。设备目录、开源实现、真机帧分开核对。

## 1. AULA F99 Pro（接收器 VID_3554&PID_FA09）—— 贡献者真机声明，本机未复测

厂商集合 `0xFF02/0x0002`，report `0x13`，进出各 20 字节，和迈从 G87 的接口指纹一致，因此复用 `MchoseV1Codec`。只发送贡献者在本机见到的开会话帧 `13 05 01`，不发送无应答的 `13 4A`。推送 `13 0A` 的 `[6]` 是电量，`[7]` 的 `0x10` 位表示充电。

插件默认关闭。不参加 15 秒发现节拍，避免未认领时把会话帧抬到大约每 15 秒一次；打开后只跟 60 秒主轮询。迈从插件不再整段排除 `0x3554`，改为按会话 ACK 型号分流（§1.1）。

### 1.1 与迈从 G75、凌豹 K98 的认领冲突（2026-10-24/25）

`3554:FA09` 被三家共用，接口指纹（`0xFF02/0x0002`、20/20）与帧格式完全一致，HID 层分不出品牌。只能按**会话 ACK 的型号码**分流：

| 型号码 | 归属 |
|---|---|
| `0x0158` | AULA F99 Pro（本插件） |
| `0x00A4` | AULA F99（非 Pro，本插件，见 §1.2） |
| `0x0212` | 凌豹 K98（`LingbaoPlugin`，见 [lingbao.md](lingbao.md) §2） |
| 命中迈从型号密码表 | 迈从 G75（`MchosePlugin`，见 [mchose.md](mchose.md) §5） |

- 纯归属裁决在 `DeviceOwnershipSnapshot` 里只给这条精确指纹选一个持有者（顺序固定为 AULA → 凌豹 → 迈从，取首个已启用者），不再靠插件顺序、2 秒等待或谁先响应；
- 持有者只发既有 `13 05 01` 会话帧，ACK 型号码写入 `CompxSharedIdentity`；确认归属后后续只路由给正确品牌，正确品牌关闭时保持无人认领；
- 三个插件都要求 ACK 后才接受电量，ACK 前到达的电量帧丢弃；ACK 缺失、未知或错误时不得发布读数。

AULA 自己的真机 ACK 密码是 `03 00 00 00 01 58`（型号码 `0x0158`），不会被误判（`AulaProtocolTests` 有回归）。

### 1.2 F99（非 Pro，型号码 `0x00A4`）—— 贡献者采集包，本机未复测

接口（`0xFF02/0x0002`、进出 20 字节、report `0x13`）与帧格式和 F99 Pro **完全相同**，因此共用同一条解析路径，只多认一个型号码。

来源：2026-10-29 采集包（v1.3.1，零写入，105 秒 / 30 帧 / 0 错误）。会话 ACK 与推送成对自发，ACK 每次相同：

```text
ACK     13 05 01 00 0A 03 00 00 00 00 A4 01 … CB     # 型号码 0x00A4
73% 放电 13 0A 01 00 04 05 49 01 … 71
80% 充电 13 0A 01 00 04 05 50 10 … 87
```

- 30/30 帧校验和通过（Σ`[0..18]` & 0xFF）；`[6]` 电量 73~81，`[7]` 的 `0x10` 只在插电区间置位、拔掉后归 `0x00`，与 §1 一致。
- ACK 与推送的间隔是 15.0 / 4.3 / 10.6 秒三拍循环（采样期内重复两遍），像是固件自己的节奏。**不能据此改成纯被动**：无法排除采集时官方驱动在跑，需一次关掉官方软件的对照采集才能定。
- 显示名随当前句柄的 ACK 区分 F99 和 F99 Pro。新句柄不继承旧型号，同一会话出现不同型号码时拒绝发布。

## 2. HERO 68 Air（8K 接收器 372E:106C）

2026-10-23 贡献者真机验证：2.4G 电量 **10%**，未接线状态 `0x00`（放电），接充电线并保持 2.4G 后状态 `0x10`（充电）。实际 `AulaPlugin` 完成认领和后续轮询；关闭 `Aula` 开关不再查询。满电、中间电量、拔插恢复尚未真机验证，不据此宣称支持其他 HERO 型号或 USB / 蓝牙模式。

### 2.1 官方来源与接口

依据 [A HUB 官方在线驱动](https://hub.aulacn.com/checkDevice) 的公开前端协议行为独立实现，没有复制厂商源码或资源：

- [index-GW9ckk1o.js](https://hub.aulacn.com/assets/index-GW9ckk1o.js)：`er()` 用 UUID `0x12000000000A` 识别 HERO 68 Air；`372E:106C` 也用于 HERO 68 XS、HERO 75 HE、HERO68 MINI Air，不能仅凭 VID/PID 认领。
- [vendor-DTzSSMIf.js](https://hub.aulacn.com/assets/vendor-DTzSSMIf.js)：`gFe.loadUuid/getBatteryStatus`、`rFe`、`GFe`、`UFe` 定义固定查询、业务帧、8K 分片及 ACK；`S2e` 定义充电/充满标志。

本机 HID 描述符为 `FF60/0061`、report ID `09`、输入/输出各 **20 字节**。同一接收器的 `FF02/0002` 是另一套 17 字节通道，不得向它写入此协议。接口判定同时核对 VID、PID、usage、长度和 report ID，取得正确 UUID 后才发电量查询。

### 2.2 业务帧与读数

主机业务包共 64 字节，含首字节 report ID `09`；接收包为 63 字节，不含 ID。下表偏移以**接收包**为准：

| 位置 | 含义 |
|---|---|
| `[0]` / `[1]` | 命令 / 参数：UUID `82 01`，电量 `87 00` |
| `[2..4]` | 保留位、业务包总数、当前业务包：`00 01 00` |
| `[5]` | 数据长度：UUID `06`，电量 `02` |
| `[6..]` | UUID 六字节大端；或电量百分比、状态字节 |
| `[62]` | 所有业务字节加上 report ID `09` 的和取低八位必须为 `FF` |

UUID 查询前七字节为 `09 82 01 00 01 00 06`，其余补零，末字节 `6C`；电量查询为 `09 87 00 00 01 00 00`，末字节 `6E`。只使用这两条官方命令。接收侧校验完整长度、命令、参数、包序号、数据长度和校验和；百分比超过 100 拒绝。

真机响应（`…` 均为补零，完整长度 63）：

```text
UUID       82 01 00 01 00 06 12 00 00 00 00 0A … 50
10% 放电   87 00 00 01 00 02 0A 00 … 62
10% 充电   87 00 00 01 00 02 0A 10 … 52
异步推送   FE 05 0A 00 … E9
```

状态字节高四位非零表示充电，低四位非零表示已满；充电优先。未置位时按放电处理，不用百分比猜充电标志。查询期间收到完整 `FE 05` 异步推送时，完成 ACK 并忽略它，继续等待 `87` 响应；当前仅支持完整包之间的穿插。若通知插入尚未收齐的响应分片之间，重组器会重置并使本轮失败，不误报电量；传输层离线回归与进一步支持见 CR-97。

### 2.3 无线分片和安全边界

64 字节查询拆成五片（14/14/14/14/8 字节）；63 字节响应同样五片，末片 7 字节。每个 HID 报告含 `09` 加 19 字节正文，正文结构如下：

```text
66  total|sync.bit2  current|sync.bit1  length|sync.bit0  payload  sum  padding
```

总片数、当前片号、长度各占低七位，高位承载三位循环序号；每片序号递增并对 8 取模。校验和为正文从 `66` 到 payload 的低八位加和，不含 `09`。ACK 保留 `66`、总片数、片号及 sync 位，将长度低七位清零并重算和。每发一片先等匹配 ACK，再发下一片；每收一片先回 ACK，再按顺序重组。

`AulaHero68PacketAssembler` 有界重组 63 字节，拒绝乱序、序号跳变、超长或校验不符的报告，忽略已收分片的重传。完整包再经过业务校验，避免异步通知污染查询结果。

与 F99 Pro 共用 `PluginEnabled["Aula"]`，默认关闭，不进入 15 秒发现。UUID 是每句柄的身份握手，后续每轮只发一次电量逻辑查询；分片与必要 ACK 属于这次查询。每片及 ACK 都重新检查品牌开关和接口。单片 ACK 最多等 500ms，每个逻辑查询接收窗口 3 秒，最多回复 15 条 ACK，超时不重发、不换命令。实际失败交由基类三次熔断及递增退避处理。

### 2.4 验证范围与复测

- 已验证：官方 UUID、10% 放电及接线充电、实际插件认领和重复轮询、品牌开关关闭、句柄释放；单测覆盖真实响应、共享接收器的其他 UUID、查询字节、ACK 及分片边界。
- 真机曾在闲置后对固定查询无回应；用户按键唤醒后同样的查询恢复。沿用现有查询型插件的失败/退避策略，休眠与断连的跨插件问题见 `../reviews/BACKLOG.md` CR-81。
- 待复测：满电和中间电量、实际休眠/唤醒恢复时长、接收器拔插、不同固件。USB 与蓝牙暂不接入。
- 验证前退出其他持有设备会话的软件；保持 2.4G 并唤醒键盘。只启用「狼蛛 / AULA」，核对列表名称、原始帧和电量；接充电线时保持 2.4G，确认状态切换。不做命令枚举或报告 ID 扫描。

## 3. G9 耳机

[官方耳机驱动](https://cdn2.aulacn.com/apps/head/AULA_Driver_v0.9.45.exe) 只解包，不安装。AULA Driver.exe 的 0x1400a74d0 至 0x1400a7733 解析状态帧，0x140574148 明确指向音效与空间音频，0x1405741f0 标注 12 秒推送超时。另核对 [MyFinder G9](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/families/builtin/aula_g9.json)。下标包含报告 ID。

| 64 字节输入前缀 | 连接字节 | 电量 | 充电 |
|---|---|---|---|
| AB 47 4D 86 03 01 | [6] | [7] | 未知 |
| AB 47 4D 86 04 | [5] | [6] | 未知，[7] 与 [8] 为音效相关字段 |

- 仅以只读权限打开 FFAB/0000，保留 38A6:0030；38A6:0021 还要求产品串 AULA G9。没有主机命令。禁止用音效命令探测电量。
- 连接字节 0 明确断连，1 才取电量。电量 0 及旧固件全零状态保留无读数语义。未知格式、非法状态和超范围不发布。首次探测只接受在线帧。
- 基类静默窗口按接口输入计时，调整到 12 秒；杂帧也可能推迟超时。G9 可换电池，允许跨大步长变化。

**为什么它是独立插件类**：`SupportsPassiveListen` / `SupportsFastDiscovery` / `Offline.Silence` / `MaxPlausibleStepPercent`
都是**插件级**配置，而 AULA 的会话型协议（F99 Pro / HERO 68）恰恰需要相反取值（不被动听、不进 15 秒档、沉默不判离线、单步 20）。
硬折进 `AulaPlugin` 会把两边都改坏。所以 G9 保留自己的类，但 `Name` 同为 `Aula`、共用同一个品牌开关，
设置页按 `Name` 去重后**只出一行**（`AGENTS.md` §9）。插件级策略按型号分化见 `reviews/BACKLOG.md` CR-102。

## 4. L9 Ultra 鼠标（接收器 `38A6:28FD`）—— 贡献者声明，本机未复测

接收器枚举 4 个厂商接口，**只有 `0xFFA8` 应答**（`OutputReportLength ≥ 3`、`InputReportLength ≥ 11`），其余不认领。

查询：发 `0B 81 00…`（report ID `0x0B` + 状态命令 `0x81`）；回包 report ID `0x0A`：

```
0A 81 …  [17]=充电标志（0/1）  [18]=电量%
```

电量在 `0x81` 回包而非 `0x85`（官方 JS 的命令表与实际协议不一致，见 `protocols.md` 的教训）。
会写帧，故与 F99 Pro 共用 `PluginEnabled["Aula"]`、默认关；只在 60 秒主轮询里查，不进 15 秒发现。

## 5. 新增接口和型号证据

品牌开关默认关闭。主动查询必须匹配设备身份、集合、收发长度及当前句柄的报告描述符；每次实际发送均经过 BatteryRead 会话授权，不试其他 ID，不切换模式，不唤醒，不写参数。接收器型号切换时重新认领。新查询读不到有效值时不以失败次数判离线。未增加蓝牙、DPI、档位或回报率读取。

| 条件查询 | 身份及 Windows 指纹 | 电量证据与边界 |
|---|---|---|
| SC580 | 089D:062F，MI_02，FF02/0000，33 B | 两版 MS.ini 与 [#115](https://github.com/evren-oct/vigil-watt/issues/115) 接口一致。该采集仅有 5 条 D1 通知，不能证明查询。依 [实测协议](https://github.com/noonomyen/aula-sc580-cli/blob/4820c99b38b1a1288784842b64fcd4a59f09db9d/PROTOCOL.md) 和 [独立实现](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/df4e4e315826c49ac5dd5ad359afecbfd3801c19/src/drivers/aula_sc580.rs) 使用 30，要求 M137、在线、校验和有效。不放行有线 088D:062E。 |
| SC580 SE | 248D:5B5F，REV_0212，MI_01&Col04，FF00/0001，Feature 0C 33 B | GamingMS.exe 的 0x434a66、0x439eee、0x43a1f7、0x43a481 与 [#133 实测 76%](https://github.com/evren-oct/vigil-watt/issues/133) 和 [MyFinder](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/aula_sc580se.py) 交叉验证。按句柄递增序号，验证回显、M057 和链路。充电时 100% 仅报充电。未放行 5B5E 或 M137。 |
| V9 Pro+ | 320F:22BA，MI_01，FF1C/0092，04 64 B | AULA 8K 官方客户端包含产品串和 PID，按 [27 次样本记录](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/aula_mouse.py) 仅发 1A，排除回显。 |
| F87 Pro V2C | 0C45:FEFC，MI_02 或 MI_03，FF80/0001，33 B | [上游硬件样本](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/aula_f87v2c.py) 与官方设备表一致。页 00，内层身份限定 38A6 的 2712、2738、2747。 |
| F87 Pro V2D | 0C45:FEFE，MI_03，FF60/0061，33 B | [上游 USBPcap](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/aula_keyboard.py)，限定 AULA F87ProV2D Dongle，拒绝页 18 的残留响应。 |
| F99 MAX | 05AC:024F，MI_03，FF60/0061，33 B | 官方 GET_DEVICE_INFO 取 48 字节数据，剔除 8 字节头后偏移 17。对照 [双页读取](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/aula_f99max.py)，只在第一页内层标识正确时允许第二页，页尾确认后才发布。三款键盘充电均未知。 |

**只接收**。SC360 SE 的 249A:5C2F 与其他品牌共用，按官方 config.xml 及 [独立实现](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/aula_sc360se.py) 仅接收 C0 01，显示通用名称。320F:22A0 仅接收 [AULA 8K](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/df4e4e315826c49ac5dd5ad359afecbfd3801c19/src/drivers/aula_mouse.rs) 状态，不执行会话开始和结束。NOVA98、MINI60HE MAX、MINI 60 HE PRO 仅接收符合相应产品串和接口的页 00。探测期没有输入就不显示，未证明都能脱离官方驱动推送。

**跨品牌**。SC360 与英菲克 IN9 共享 248A:5B2F，官方 GamingMS.exe 的 0x435289、0x435295、0x43a591 可核对身份和查询头。[#134 附件](https://github.com/evren-oct/vigil-watt/issues/134) 的两帧均为 4D 33 36 30 32，即 M3602，文字误写成 M602。仅按原始字节命名，M9094 保留英菲克 IN9，不在狼蛛插件重复查询。继续隐藏充电时的占位百分比。FEFE 和 024F 的已知专用产品串不再由前行者或高斯宽匹配接管，即使狼蛛关闭也不跨品牌试发。

## 6. 来源复核

[官网驱动下载](https://www.aulacn.com/index/index/driverdownload.html) 的 ds 列表有 174 条、197 个下载链接。只静态提取下表所列安装包，未执行厂商程序。F99 MAX 安装包内 app-64.7z → resources/app.asar → dist/assets/layout-classic-CEADbNlA.js 中提取 95 条 supplierName 为 aula 的定义（51 USB、44 无线），合计 52 个 VID:PID。该表包含共用方案和其他商标，不能当成全品牌支持清单。原始产品串保留空格，匹配时 trim。未把网页混淆代码中无法确认的部分作为依据。

| 安装包 | SHA-256 |
|---|---|
| AULASC360 | `a4ae7640b0c1183de34b85f992ce44a2fdbdc4bc99333d3faccf37fb730a8341` |
| AULA SC360SE-1.0.0.2 | `04631222a3fa6d4658195550b85c9db923b81bc5d4d8894080a370e8b52f2381` |
| AULASC580SE | `300d07d8e2a271ae5d1798a66228f4c9d5545c5994de788890dd343e6fcce1f9` |
| AULASC580Setupv1.0.320250409 | `df8c469cd7ce09f8ff8be7358142de013a04d0e5db69bd01f38d5f290e29a9d3` |
| AULASC580Setupv1.0.320260918 | `eed1f20ceadd275f173f7f2b489485e7d7877ac31cb5f49b0050c94963919794` |
| AULA V9 8K Gaming Mouse | `c5b500d3d86cc4d73ef9ae03c645963f1cdcabb73e75939f9499ce139e3efb77` |
| AULA F99 Setup v2.0 20240531 | `2dbe21d63defc8d62c0f12b7de5f42f10ef0dc99cb0f773f371a79da9f4cfabd` |
| AULA F99MAX Setup 1.0.5 | `5ff53cf4cdf6c55295af9891d28164340a4cb63ca254c2c4835c702fd7ab6d1d` |
| AULA_Driver_v0.9.45 | `470baf931ec7d542390c18ed9a6d61f4fd0d9cf7fcbeec93d483965784098d51` |

执行 `python scripts/audit-aula.py` 做离线核验；加 `--page 下载页路径 --renderer JS路径` 重新比较来源。仅在审核快照变化后使用 `--write`。厂商覆盖脚本中 AULA 统计范围限定在 F99 MAX 软件所带键盘表，其他产品见[支持矩阵](../support-matrix.md)。

### 双页事务与共享集合复核

F99 MAX 首页 00 必须命中 450C0A80，再接受页 18 确认。尾页之前又收到首页时放弃本轮，禁止混用两轮电量。05AC:024F 和 0C45:FEFC/FEFE 仍需现有产品串、集合与内层条件。仅监听项不升级。#115 的 5 条 00 D1 不是 30 查询回复。[#134](https://github.com/evren-oct/vigil-watt/issues/134) 的 SC360 仍走英菲克 M3602，不增加第二个认领者。
