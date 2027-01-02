# 设备支持矩阵

> **唯一事实源**：某台设备是否已适配、验证到什么程度、默认开关、对应文档，只看本表。
> `README.md`、`handoff.md`、`protocols.md` 不再维护第二份状态表，只链接到这里。
> 核对日期为 2026-12-27，基于 [dev 分支 d3a63f5](https://github.com/evren-oct/vigil-watt/tree/d3a63f553c864cd2860e2eddef38500774657ebc)。本表包含基于该提交的协议修订，已发布版本可能与此不同。

**查设备**　按 Ctrl+F 搜型号或 `VID:PID`，再核对连接方式和“默认”列。部分接收器共用编号，型号、接口和协议必须同时匹配。支持电量读取不自动包含充电状态、DPI、档位或回报率。

| 想查什么 | 从哪里看 |
|---|---|
| 某个型号是否读到过电量 | 下方设备表的状态列和对应品牌文档 |
| 品牌目录收录了哪些身份 | [厂商目录覆盖审计](reference/coverage-audit.md)及各品牌 JSON。数量按硬件身份统计，同一型号可能有多条 |
| 只收到反馈或存在身份冲突的设备 | 本页第 4 节，单独列出待取证项 |

## 状态口径

- **本机已验证**：维护者有对应设备的实测记录。是否与官方界面逐项对照、验证了哪些功能，见品牌文档。
- **贡献者真机**：社区贡献者真机验证，维护者未复测。
- **官方实现支持**：厂商官方客户端运行时实现已完整核对，维护者认可为支持证据；仍需真机复测。
- **已适配、待验证**（含「仅实现待验」「外部证据，本项目待验」）：已有对应运行路径，当前项目仍缺真机验证。被动监听依赖设备发出匹配的报文。
- **仅离线**：只能解析已有数据或回放样本，安装应用后不能据此读取设备。
- **待适配**：身份已登记，但未完成运行映射或证据不足，不参与主动查询。
- **未实现**：只有协议资料或采集包，没有插件。
- **不支持**：已确认主机侧无电量通道，不再投入。

> 2026-11-23 统一口径：旧 `README.md` 曾把部分贡献者设备写成「本机验证」，本表按 `handoff.md` 的保守口径改为「贡献者真机」；若维护者后来已复测，直接改这一列并注明日期。

> 2026-12-23 雷蛇统计：169 条参考身份中 119 条实际软件支持（79 鼠标/接收器、20 键盘、20 耳机身份，非物理型号数），1 条暂缓（0552 估算电量）、6 条待适配，43 条不适用电量监控。新增 114 条均待本项目真机核验（含 R1 的 00E3、R2 的 93 项及 R3 的 20 条运行身份）。逐条来源见 [雷蛇目录](../../src/VigilWatt.Core/Plugins/Razer/razer-catalog.json)。

默认开关见 [AppSettings.cs](../../src/VigilWatt.Core/Settings/AppSettings.cs) 的 `PluginEnabled`。默认关闭的品牌需在设置中手动启用。是否允许查询还取决于设备、接口和操作类型。

## 1. 2.4G / 厂商 HID 设备

| 品牌 | 型号 / 设备 | VID:PID | 通道 / 协议 | 状态 | 默认 | 文档 |
|---|---|---|---|---|---|---|
| 迈从 MCHOSE | G87 | `41E4:2001` | transport / `keyboard-v1` | 本机已验证 | 关 | [mchose.md](brands/mchose.md) §1 |
| 赛睿 SteelSeries | Aerox 3 Wireless | `1038:183A/1838` | aerox3-gen1 | 已适配、待验证 | 关 | [steelseries.md](brands/steelseries.md) |
| 迈从 MCHOSE | G87 V2 等共用 2.4G 接收器（含 G75 V2 / K87S / K99 V3） | `3837:3033` | CZ 分块读 `cz-block` | 本机已验证 G87 V2 通道；[G87 V2-1](https://gitee.com/YGWG-LX/vigil-watt/issues/IKOQJ0) 待原反馈者复测 | 关 | [mchose.md](brands/mchose.md) §2.4 |
| 迈从 MCHOSE | G87 V2 | `3837:201B` | transport / `keyboard-v1` | 贡献者真机；本体 PID 未登记 | 关 | [mchose.md](brands/mchose.md) §1.6 |
| 迈从 MCHOSE | A7 V2 Pro | `3837:100A` | transport / `mouse-v2` | 贡献者真机；唯一性待证 | 关 | [mchose.md](brands/mchose.md) §1.6 |
| 美商海盗船 Corsair | SCIMITAR ELITE WIRELESS SE | `1B1C:2B22` | Bragi GET | 电量、充电、档位原码和回报率仅离线 | 未启用 | [corsair.md](brands/corsair.md) |
| 迈从 MCHOSE | 0x4D 鼠标通道（K7 V2 Ultra+ 等） | `3837:1018` | shared transport + `0x0900` | 贡献者真机；Pending → ReportedModel | 关 | [mchose.md](brands/mchose.md) §3 |
| 迈从 MCHOSE | 0x4D 通用 dongle | `3837:1014` / `1016` / `101C` / `101D` | shared transport + `0x0900` | 仅官方 PID 列表；Pending、零能力 | 关 | [mchose.md](brands/mchose.md) §3.8 |
| 迈从 MCHOSE | K7 Ultra | `3837:1001` / `4150`、`5253:1021`；`5253:1020` candidate | 官方 Feature `0x11/0x06` | 官方实现支持（待真机复测） | 关 | [mchose.md](brands/mchose.md) §7 |
| 极度未知 HyperX | Pulsefire Haste 2 S | `03F0:0BB8` | haste-universal | 电量及充电待验证，指针仅离线 | 开（仅被动） | [hyperx.md](brands/hyperx.md) |
| 迈从 MCHOSE | G3 V2 | `3837:4245` | transport / `gmouse` | 贡献者真机；本体 PID 未登记 | 关 | [mchose.md](brands/mchose.md) §4 |
| 迈从 MCHOSE | A5 V2 Ultra | `3837:100C` | transport / `mouse-a5` | 仅实现待验 | 关 | [mchose.md](brands/mchose.md) §6 |
| 迈从 MCHOSE | G75 Pro | `3554:FA09` | shared fingerprint / `keyboard-v1` | 贡献者真机；ACK 前用官方 HID 产品名 | 关 | [mchose.md](brands/mchose.md) §5 |
| 格洛瑞 Glorious | Model O 2 PRO 4K/8K | `258A:201B` | CORE 2 Feature / Input 04 | 电量、充电、DPI 和档位仅离线 | 未启用 | [glorious.md](brands/glorious.md) |
| 迈从 MCHOSE | G87 V3 | `3837:1015` + 自报 `2029/202A` | `keyboard-v3`，flags `0x03` | 贡献者真机（PR #138） | 关 | [mchose.md](brands/mchose.md) §8 |
| 迈从 MCHOSE | G98 V3 | `3837:1015` + 自报 `2025/2026` | `keyboard-v3`，flags `0x01` | 贡献者真机（PR #121） | 关 | [mchose.md](brands/mchose.md) §8 |
| 迈从 MCHOSE | K87 V3 | `3837:1015` + 自报 `2023/2024` | `keyboard-v3`，flags 待定 | candidate；缺真机 | 关 | [mchose.md](brands/mchose.md) §8 |
| 因科特 Incott | G23 2.4G | `093A:522C` | Feature 09 | 贡献者实测 67%、68%，本实现待 Windows 复测，充电未知 | 关 | [协议](brands/incott.md) |
| 达摩鲨 Darmoshark | N3、M3S | `248A:FF30/FF31` | Telink 双应答 | 仅离线，21 字节与描述符分离 | 未启用 | [协议](brands/darmoshark.md) |
| 达摩鲨 Darmoshark | M3S Pro、M3 Pro Max、M3 Pro | `1915:0723/0725/0734` | Nordic | 仅离线，需校验尾和 | 未启用 | [协议](brands/darmoshark.md) |
| 达摩鲨 Darmoshark | M3 2.4G TYPE-A | `248A:FF30` | Feature 51 | 仅离线，接口实录，配对与电量应答待真机验证，充电未知 | 未启用 | [协议](brands/darmoshark.md) |
| 达尔优 Dareu | A950 PRO Mg / Wing | `260D:1117/1196` | jm | 电量、充电、档位和回报率待验证 | 关 | [dareu.md](brands/dareu.md) |
| 迈从 MCHOSE | 0x1017（待确认） | `3837:1017` | 未确认 | candidate；不假定与 0x1015 并存 | 关 | [mchose.md](brands/mchose.md) §8 |
| 迈从 MCHOSE | V9 Pro 耳机 | `291D:385D` | 64 字节查询帧 | 贡献者真机 | 关 | [mchose-v9-pro.md](devices/mchose-v9-pro.md) |
| 迈从 MCHOSE | X9 耳机 | `3837:6045` | 64 字节查询帧 | 贡献者真机 | 关 | [mchose-x9.md](devices/mchose-x9.md) |
| 黑爵 Ajazz | NJ07 MC | `A8A4:2167` | nj07-v1 | 电量、充电、DPI、档位及回报率待验证 | 关 | [ajazz.md](brands/ajazz.md) |
| 罗技 Logitech | G502 LIGHTSPEED | `046D:C08D` / `046D:C539` | HID++ 直连 / 接收器 | 已实现，待验（#84 有旧版复现日志，直连寻址及双链路去重待复测） | 关 | [logitech.md](brands/logitech.md) |
| 罗技 Logitech | M590 | `046D:C52B` | Unifying 短报文优先，长报文重试 | 贡献者真机手动切长可读，自动切换待验 | 关 | [logitech.md](brands/logitech.md) |
| 罗技 Logitech | Bolt C548 + MX Master 3S | `046D:C548` | HID++ | 本机已验证 | 关 | [logitech.md](brands/logitech.md) |
| 鲨鱼 AttackShark | X11 | `1D57:FA60` | x11-status | 已补接口匹配，仅被动监听，尚无真机电量帧 | 关 | [attackshark.md](brands/attackshark.md) |
| 罗技 Logitech | PRO X 2 LIGHTSPEED | `046D:0AF7` | LIGHTSPEED / Centurion；蓝牙走 HFP | 本机已验证（USB 有线未验） | 关 | [logitech.md](brands/logitech.md) §2 |
| 雷柏 Rapoo | VT3 二代 | `24AE:1412` | `status-report7` 被动心跳 | 本机已验证 | 开 | [rapoo.md](brands/rapoo.md) |
| 雷柏 Rapoo | VT2S Air Max V2 及同族 | 见目录 | `status-report7` 被动心跳 | 本机已验证（其余型号未逐台复测） | 开 | [rapoo-catalog.md](reference/rapoo-catalog.md) |
| 渴创 Keychron | M6 | `3434:D060` | launcher-m6 | 电量、充电及配对帧指针数据待验证 | 关 | [keychron.md](brands/keychron.md) |
| 北通 BETOP | 宙斯2（T9） | `20BC:5073` | Col04 被动流 | 本机已验证电量档位；无充电字段 | 开 | [betop.md](brands/betop.md) §1.4 |
| 北通 BETOP | 鲲鹏20 2.4G | `20BC:5159` | 杂项页广播 | 贡献者真机 | 开 | [betop.md](brands/betop.md) §1.8 |
| 北通 BETOP | 鲲鹏20 有线 | `20BC:5158` | `02 15` 查询 | 贡献者真机 | 开 | [betop.md](brands/betop.md) §1.8 |
| 北通 BETOP | 鲲鹏20精英版 BTP-KP20EB 有线 | `20BC:5190` | 先监听，静默后 `02 15` 查询 | 贡献者真机（#172），充电时读数可能偏高 | 开 | [betop.md](brands/betop.md) §1.8 |
| 北通 BETOP | 鲲鹏20精英版 BTP-KP20EB 2.4G | `20BC:5191` | 先监听，静默后 `02 15` 查询 | 贡献者真机（#166） | 开 | [betop.md](brands/betop.md) §1.8 |
| 北通 BETOP | 新批次 `20DD`（5128 / 5130） | `20DD:5128` / `20DD:5130` | 已观察到 `02 CD` 配置帧 | 已登记，未确认电量回包 | 开 | [betop.md](brands/betop.md) §1.8.4 |
| 英菲克 Inphic | ZHEN | `1D57:FA65` | 被动 report `0x03` | 本机已验证 | 关 | [inphic.md](brands/inphic.md) §1 |
| 英菲克 Inphic | IN9 | `248A:5B2F` | Feature `0x0C` + 刷新帧 | 本机已验证 | 关 | [inphic.md](brands/inphic.md) §2 |
| HECATE | G5M Pro | `35BB:D00B` | 被动 `0x04` + 主动查询 | 贡献者真机 | 关 | [hecate.md](brands/hecate.md) §3 |
| HECATE | G3M Pro 升级版 | `35BB:D3FB` | 17 字节 `0xFF02` | 本机已验证（充电位未验） | 关 | [hecate.md](brands/hecate.md) §2 |
| 狼蛛 AULA | SC580 | `089D:062F` | 30 查询、M137 | 外部真机，项目待验 | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | SC580 SE | `248D:5B5F` | 0C Feature、M057 | 贡献者真机 76% | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | SC360 | `248A:5B2F` | 英菲克插件、M3602 | 贡献者真机 17% | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | V9 Pro+ | `320F:22BA` | 04 / 1A | 外部真机，项目待验 | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | F87 Pro V2C | `0C45:FEFC` | AA 10 页 00，核对内层型号 | 外部真机，项目待验 | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | F87 Pro V2D | `0C45:FEFE` | AA 10 页 00 | 外部真机，项目待验 | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | F99 MAX | `05AC:024F` | AA 10 双页确认 | 仅实现待验 | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | SC360 SE、AULA 8K | `249A:5C2F / 320F:22A0` | 仅监听，型号不确定 | 仅实现待验 | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | NOVA98、MINI60HE MAX、MINI 60 HE PRO | `0C45:FEFC / FEFE` | 仅监听页面 00 | 仅实现待验 | 关 | [aula.md](brands/aula.md) §5 |
| 狼蛛 AULA | F99 / F99 Pro | `3554:FA09` | 0x13 会话推送 | 贡献者真机 | 关 | [aula.md](brands/aula.md) §1 |
| 狼蛛 AULA | G9 耳机 | `38A6:0030 / 0021` | 被动 `AB 47 4D 86` | 仅实现待验 | 关 | [aula.md](brands/aula.md) §3 |
| 狼蛛 AULA | L9 Ultra | `38A6:28FD` | `0x81` 查询 | 仅实现待验 | 关 | [aula.md](brands/aula.md) §4 |
| 狼蛛 AULA | HERO 68 Air | `372E:106C` | Bytech 8K 分片查询 | 贡献者真机 | 关 | [aula.md](brands/aula.md) §2 |
| 狼蛛 AULA | F108 Pro | `05AC:024F` | 33 字节查询帧 | 贡献者真机 | 关 | [ganss.md](brands/ganss.md) §7 |
| 瓦尔基里 VALKYRIE | VK99 | `05AC:024F` | GANSS 同款查询帧（查询-应答，USBPcap 证实无自发推送） | 贡献者真机，充电未知 | 关 | [valkyrie.md](brands/valkyrie.md) |
| 乌龟海岸 TURTLE BEACH | Stealth 600X Gen 3（600 MAX） | `10F5:2275` | RACE `SGSI` 查询（中断 OUT 写、GET_REPORT 读应答） | 本机已验证 | 关 | [turtlebeach.md](brands/turtlebeach.md) |
| 黑爵 AJAZZ | AK870 | `3151:4011` | Feature `F7` 状态查询 | 贡献者真机 | 关 | [ak870-ml903.md](devices/ak870-ml903.md) |
| 机械师 Machenike | L7 Arctic（产品串 L7 Mix） | `248A:FF4C/FF4E` | Feature 51 | 外部真机帧回放，无线 64%、有线 74% 充电，本项目待实测 | 关 | [协议](brands/machenike.md) |
| 游狼 G-Wolves | 其余 17 款及共享 8K 接收器 | `33E4` 目录 | Feature / 17 字节 | 仅回放，接收器不代表具体鼠标 | 未启用 | [协议](brands/gwolves.md) |
| 游狼 G-Wolves | VUK、HTX Mini | `33E4:3917/3908/2717/2708` | 旧协议 | 仅离线，外部实现及构造帧，待实测 | 未启用 | [协议](brands/gwolves.md) |
| 游狼 G-Wolves | Fenrir Pro、HSK Pro 2.0、HTXU、HTM Plus（仅有线） | `33E4:3617/3608/6817/6808/5617/5608/3808` | 新协议 | 仅离线，外部实现及构造帧，待实测，排除共享 3817 | 未启用 | [协议](brands/gwolves.md) |
| 雷神 THUNDEROBOT | ML903 NearLink Se | `369B:0234` | `0xA0` 设备信息 TLV | 贡献者真机 | 关 | [ak870-ml903.md](devices/ak870-ml903.md) |
| DELUX | M900 Pro | `1D57:FA65` | 被动 `0x000A` | 贡献者真机 | 关 | [delux.md](brands/delux.md) |
| 索尼 SONY | DualSense（蓝牙） | `054C:0CE6` | 蓝牙 HID `0x31` | 贡献者真机 | 开 | [dualsense.md](devices/dualsense.md) |
| Haute42 | Adapter 4DS | `054C:0CE6`（USB） | 只读 Feature `0xF8` / `0xFA` / `0xF9` | 仅实现待验 | 关 | [haute42.md](devices/haute42.md) |
| 阿斯盾 AUSDOM | G04 Ultra 接收器 | `363C:FF9D` | 被动状态与信息帧 | 贡献者真机，充电未知 | 关 | [ausdom.md](brands/ausdom.md) |
| 阿斯盾 AUSDOM | G04 Ultra 有线、Pro / AIR 接收器及有线 | `363C:FF9C / FF9B / FF9A / FF93 / FF92` | 只接收 | 已适配、待验证 | 关 | [ausdom.md](brands/ausdom.md) |
| 蝰蛇 K-snake | X11 | `A8A5:2255` | Gmouse 单次查询 | 贡献者真机，电量与充电 | 关 | [ksnake.md](brands/ksnake.md) |
| 高斯 GANSS | GS3075T | `0C45:FEFE` | SONiX AA 10 18 | 外部真机，项目待验 | 关 | [协议](brands/ganss.md) §9 |
| 高斯 GANSS | GS3108T-PRO | `05AC:024F` | 33 字节查询帧 | 贡献者真机，充电未知 | 关 | [ganss.md](brands/ganss.md) §8 |
| 高斯 GANSS | GS3104T-Pro | `05AC:024F` | 33 字节查询帧 | 贡献者真机 | 关 | [ganss.md](brands/ganss.md) §7 |
| CHERRY | PIXIU75 | `046A:01E4` / `01E2` | 64 字节块 `0x1A` | 贡献者真机 | 关 | [cherry.md](brands/cherry.md) §1.5 |
| 派世 Pulsar | X2 V2 | `3554:F508` | 17 字节 STATUS/POWER | 贡献者真机 | 关 | [pulsar.md](brands/pulsar.md) |
| 寸渊影弑 Darkrim | SHADOW | `3654:6901` | `0x11/0x01` + GetBasicInfo | 贡献者真机 | 关 | [darkrim.md](brands/darkrim.md) §1.3 |
| 盖世小鸡 GameSir | Super Nova | `3537:103E` | FFA0 厂商接口 | 仅离线，充电哨兵无电量 | 未启用 | [协议](brands/gamesir.md) |
| 盖世小鸡 GameSir | 启明星 2 接收器 | `3537:1098` | MI_02、FF7A 设备信息百分比 | 仅离线，外部实现，本项目待验 | 未启用 | [gamesir.md](brands/gamesir.md) §2 |
| 盖世小鸡 GameSir | G7 Pro CE | `3537:10B9` / `3537:0575` | 心跳 `0F F2 00` + 0x12 状态流 | 贡献者真机 | 关 | [gamesir.md](brands/gamesir.md) §1 |
| 盖世小鸡 GameSir | G7 Pro（XGIP 接收器，无 HID 接口） | `3537:1004` | XInput 四档电量（XInputGamepadWatcher） | 贡献者真机，四档、充电未知 | 开 | [gamesir.md](brands/gamesir.md) §3 |
| 前行者 EWEADN | X87 键盘 | `0C45:FEFE` | 33 字节查询帧 | 贡献者真机 | 关 | [eweadn.md](brands/eweadn.md) §1.1 |
| 前行者 EWEADN | S9 鼠标 | `372E:1026` | Feature `0x03` | 贡献者真机 | 关 | [eweadn.md](brands/eweadn.md) §1.2 |
| 凌豹 Lingbao | M5PRO Max | `3151:402D` | 65 字节 `F7` 查询 | 贡献者真机 | 关 | [lingbao.md](brands/lingbao.md) §1 |
| 凌豹 Lingbao | K98 | `3554:FA09` | 0x13 会话 | 贡献者真机 | 关 | [lingbao.md](brands/lingbao.md) §2 |
| VGN | F1 MOBA 有线 / Dragonfly 4K 接收器 | `3554:F506` / `3554:F505` | 17 字节电量及充电位 | 贡献者读数，本项目切换待验 | 关 | [vgn.md](brands/vgn.md) §6 |
| VGN | F1 Pro | `3554:F503` | 17 字节电量查询 | 贡献者真机，充电切换待验 | 关 | [vgn.md](brands/vgn.md) §6 |
| VGN / VXE | 蜻蜓 3 Pro（Dragonfly 3 Pro） | `391D:1A03` / `391D:1003` | 永嘉信 yjx，仅被动监听 | 已实现，待真机验证；[反馈](https://gitee.com/YGWG-LX/vigil-watt/issues/IKX47T) 无原始帧 | 关 | [vgn.md](brands/vgn.md) §7 |
| VGN | 蜻蜓 3 Ultra | `391D:1A25 / 1028` | F7 / 8A | 外部证据，本项目待验 | 关 | [vgn.md](brands/vgn.md) §6 |
| VGN | 蜻蜓 3 Pro Max | `391D:1A04` | F7 | 外部证据，本项目待验 | 关 | [vgn.md](brands/vgn.md) §6 |
| VGN | Falcon 3 Extreme REV_0129 | `391D:1A2A` | LD 64B | 外部证据，本项目待验 | 关 | [vgn.md](brands/vgn.md) §6 |
| VGN | Neon75 Air | `391D:2A05` | F7 键盘 | 外部证据，本项目待验 | 关 | [vgn.md](brands/vgn.md) §6 |
| VGN | V98 Pro V3 | `258A:024F` | 电量与充电 | 外部证据，本项目待验 | 关 | [vgn.md](brands/vgn.md) §6 |
| VGN | V98 Pro V4 2.4G | `391D:2A03` | `09 87` 查询 | 外部有读数；[本项目采集摘要](https://gitee.com/YGWG-LX/vigil-watt/issues/IKRB2T) 未确认电量字段 | 关 | [vgn.md](brands/vgn.md) §6 |
| VGN | 蜻蜓 3 Turbo+ | `391D:1A21` | kc2 仅电量 | 仅实现待验 | 关 | [vgn.md](brands/vgn.md) §1.4 |
| VGN | 蜻蜓 F1 V5 | `391D:1A23` / `1026` | kc2 `0x06` | 贡献者真机 | 关 | [vgn.md](brands/vgn.md) §1 |
| VGN | 蜻蜓 F2 大师+ | `3554:FB56` / `FB57` | y2 BatteryLevel | 贡献者真机 | 关 | [vgn.md](brands/vgn.md) §2 |
| VGN | V98 Pro | `320F:5088` | `0x1A` 查询 | 仅实现待验 | 关 | [vgn.md](brands/vgn.md) §3 |
| AKG | N9 Hybrid | `0ECB:20D9` | RACE 查询 | 贡献者真机（充电态未知） | 关 | [akg.md](devices/akg.md) |
| ATK / VXE | VXE R1SE+ | `3554:F58E` | 17 字节电量查询 | 贡献者真机，仅接收器 | 关 | [atk.md](brands/atk.md) §12 |
| ATK / VXE | VXE R1 星闪（Nearlink） | `373B:10C9` 接收器 / `373B:10C7` 有线 | `FF02` 17 字节 | 本机已验证无线电量、有线充电及拔线后重扫；[反馈](https://gitee.com/YGWG-LX/vigil-watt/issues/IKQ7A6) | 关 | [atk.md](brands/atk.md) §9 |
| ATK | F1 Pro Max | `373B:101B` / `101A`（本体 `1015`） | `FF02` 17 字节 | 本机已验证 | 关 | [atk.md](brands/atk.md) §2 |
| ATK | 8K 通用接收器 / F1 Ultimate 2.0 本体（独立） | `373B:11D9` / `373B:11E4` | `FF02` 17 字节 | 贡献者真机 | 关 | [atk.md](brands/atk.md) §4.3 |
| ATK | F1 V3 ULTIMATE+ | `373B:1303`（本体 `12A9`） | `FF02` 17 字节 | 贡献者真机（上游真机，维护者未复测） | 关 | [atk.md](brands/atk.md) §4 |
| ATK | A9 Air 大师版+ | `373B:1278`（本体 `1293`） | `FF02` 17 字节 | 贡献者真机（充电读数虚高约 15pp） | 关 | [atk.md](brands/atk.md) §2.2 |
| ATK | A9 Ultra Max 2.0 | `373B:11FE` | `FF02` 17 字节 | 仅实现待验 | 关 | [atk.md](brands/atk.md) §10 |
| ATK | A9 2.0 NK 本体 / NK NANO 接收器 | `373B:1223` / `1216` | FF05 电量，充电未知 | 贡献者真机 | 关 | [atk.md](brands/atk.md) §11 |
| ATK | A98 Pro 键盘 | `373B:1152` | VIA `02 96 24` | 贡献者真机 | 关 | [atk.md](brands/atk.md) §7 |
| ATK | N9 系列耳机 | `373B:1204` | CDC-ACM 串口 | 未实现 | 关 | [atk-n9.md](devices/atk-n9.md) |
| HyperX | Cloud Flight 2 | `03F0:0AC1` | `FF90` 被动推送 | 贡献者真机 | 开 | [hyperx-cf2.md](brands/hyperx-cf2.md) |
| 雷蛇 RAZER | 毒蝰 V4 Pro | `1532:00E6` / `00E5` | 经典 90 字节 Feature | 贡献者真机（充电态未知） | 关 | [razer.md](brands/razer.md) |
| 雷蛇 RAZER | BlackShark V2 Pro | `1532:0555` | 独立 PA 协议 | 贡献者真机 | 关 | [razer-headset.md](devices/razer-headset.md) |
| 雷蛇 RAZER | Viper V3 Pro SE | `1532:00DF` | 零权限 Feature | 贡献者真机 | 关 | [razer-viper-se.md](devices/razer-viper-se.md) |
| 雷蛇 RAZER | Kraken V4 | `1532:056C` | 64 字节 `0x02` | 仅实现待验 | 关 | [razer-kraken.md](devices/razer-kraken.md) |
| 雷蛇 RAZER | Basilisk V4 Pro（接收器） | `1532:00E3` | 经典 90 字节 Feature，严格 MI_03 消费控制 | 仅实现待验（外部 Windows 电量与 Synapse 对照，非本项目真机） | 关 | [razer.md](brands/razer.md) §8 |
| 雷蛇 RAZER | Naga Epic | `1532:001F` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Mamba 2012 | `1532:0024 / 1532:0025` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Ouroboros | `1532:0032` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Naga Epic Chroma | `1532:003E / 1532:003F` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Mamba | `1532:0044 / 1532:0045` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Lancehead | `1532:0059 / 1532:005A` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Atheris | `1532:0062` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Lancehead Wireless | `1532:006F / 1532:0070` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Mamba Wireless | `1532:0072 / 1532:0073` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Pro Click | `1532:0077 / 1532:0080` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Viper Ultimate | `1532:007A / 1532:007B` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | DeathAdder V2 Pro | `1532:007C / 1532:007D` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk X HyperSpeed | `1532:0083` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk Ultimate | `1532:0086 / 1532:0088` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Naga Pro | `1532:008F / 1532:0090` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Orochi V2 | `1532:0094 / 1532:00E0` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Pro Click Mini | `1532:009A` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | DeathAdder V2 X HyperSpeed | `1532:009C` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Viper Mini SE | `1532:009E / 1532:009F` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Viper V2 Pro | `1532:00A5 / 1532:00A6` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Naga V2 Pro | `1532:00A7 / 1532:00A8` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk V3 Pro | `1532:00AA / 1532:00AB` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Cobra Pro | `1532:00AF / 1532:00B0` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Naga V2 HyperSpeed | `1532:00B4` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | DeathAdder V3 Pro | `1532:00B6 / 1532:00B7 / 1532:00C2 / 1532:00C3` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Viper V3 HyperSpeed | `1532:00B8` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk V3 X HyperSpeed | `1532:00B9` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | DeathAdder V4 Pro | `1532:00BE / 1532:00BF / 1532:00EF / 1532:00F0` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Viper V3 Pro | `1532:00C0 / 1532:00C1` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | DeathAdder V3 HyperSpeed | `1532:00C4 / 1532:00C5` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Pro Click V2 Vertical | `1532:00C7 / 1532:00C8` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk V3 Pro 35K | `1532:00CC / 1532:00CD` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Pro Click V2 | `1532:00D0 / 1532:00D1` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk Mobile | `1532:00D3 / 1532:00D4` | 90 字节 Feature；仅电量 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk V3 Pro 35K Phantom Green | `1532:00D6 / 1532:00D7` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Cobra HyperSpeed | `1532:00DA / 1532:00DB` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Viper V3 Pro SE | `1532:00DE` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk V4 Pro | `1532:00E2` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Naga V3 Pro | `1532:00E7 / 1532:00E8` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Basilisk V4 HyperSpeed | `1532:00EA / 1532:00EB` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | BlackWidow V3 Mini HyperSpeed | `1532:0258 / 1532:0271` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | BlackWidow V3 Pro | `1532:025A / 1532:025C` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | DeathStalker V2 Pro | `1532:0292 / 1532:0290` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | DeathStalker V2 Pro TKL | `1532:0298 / 1532:0296` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | BlackWidow V4 Mini HyperSpeed | `1532:02B9 / 1532:02BA` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | BlackWidow V4 TKL HyperSpeed | `1532:02D7 / 1532:02D5` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Joro | `1532:02CD` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | BlackWidow V4 Low-Profile HyperSpeed | `1532:02CC / 1532:02C9` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | BlackWidow V4 Low-Profile TKL HyperSpeed | `1532:02D4 / 1532:02D2` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Pro Type Ultra | `1532:027B` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Pro Type Ergo | `1532:02C4 / 1532:02C2` | 90 字节 Feature；电量＋充电 | 已适配、待验证（公开协议及接口来源） | 关 | [razer.md](brands/razer.md) §8.4 |
| 雷蛇 RAZER | Mouse Dock Pro（配对鼠标） | `1532:00A4` | 90 字节 Feature；电量＋充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | HyperPolling Wireless Dongle（配对鼠标） | `1532:00B3` | 90 字节 Feature；电量＋充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | Nari / BlackShark V2 Pro (2020) | `1532:051C / 1532:0528` | Feature FF；粗粒度电量＋电源状态 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | Barracuda Pro | `1532:053A` | PA report 01；电量＋充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | BlackShark V2 Pro Xbox | `1532:0A49` | PA report 02；电量＋充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | Barracuda X (2022) | `1532:0550` | Airoha RACE YS；只读原始电量，不推断充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | Barracuda X (2022 电压估算变体) | `1532:0552` | RACE Macronix 电压解析保留；估算值缺少结构化来源/可信度，暂停常规发布 | 暂缓 / 无主动许可 | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | BlackShark V2 HyperSpeed | `1532:0565 / 1532:056E` | MediaTek report 02；电量＋充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | Kraken V4（USB 有线） | `1532:056B` | MediaTek report 02；电量＋充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | Barracuda X Chroma | `1532:0574` | MediaTek report 02；电量＋充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | BlackShark V3 / V3 Pro | `1532:0576 / 1532:0577 / 1532:0579 / 1532:057A` | MediaTek report 02；五分钟限频 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | BlackShark V3 Pro Xbox | `1532:0A4E / 1532:0A55` | MediaTek report 02；五分钟限频 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 雷蛇 RAZER | BlackShark V3 X / Xbox | `1532:057C / 1532:057D / 1532:0A5B` | Feature 07；电量＋充电 | 已适配、待验证（参考开源协议） | 关 | [razer.md](brands/razer.md) §8.6 |
| 华硕 ASUS ROG | Strix Scope II 96 | `0B05:1ACE` | 接收器分组 + 通道 2 查询 | 贡献者真机 | 关 | [asus-rog.md](brands/asus-rog.md) |
| 华硕 ASUS ROG | ROG 棱镜2 / Delta II 耳机 | `0B05:1AFA` | `0xCC` 报告 + group `0x12`（`12 07` 电量 + `12 08` 充电） | 贡献者真机（89~99%，维护者未复测） | 关 | [asus-rog.md](brands/asus-rog.md) §5 |
| 索尼 SONY | INZONE H9 II | `054C:0FA8` | `0xFF04` SET_REPORT | 贡献者真机 | 关 | [inzone-h9.md](devices/inzone-h9.md) |
| 墨将 MOJHON | 烈风2 GALE2 | `E2B7:122C` | 厂商页 `A5 04 04` | 贡献者真机 | 关 | [mojhon.md](brands/mojhon.md) §7.4 |
| 飞智 FLYDIGI | APEX6（型号 ID 150） | `37D7:2502` | 33 字节心跳，10% 一档 | 贡献者真机，充电切换待验 | 关 | [flydigi.md](brands/flydigi.md) §7 |
| 飞智 FLYDIGI | APEX5 | `37D7:2501` | NewXInput 心跳 | 贡献者真机 | 关 | [flydigi.md](brands/flydigi.md) |
| 狼途 LANGTU | T87 | `0C45:FEFE` | 首包电量与充电位 | 贡献者真机 | 关 | [langtu.md](devices/langtu.md) §4 |
| 狼途 LANGTU | T98 | `1A2C:8FFF` | 被动状态帧 | 贡献者真机 | 关 | [langtu.md](devices/langtu.md) |
| ilovbee | b98 | `258A:01BB` | 被动 20 字节状态帧 | 仅实现待验（贡献者采集包） | 开 | [ilovbee.md](devices/ilovbee.md) |

## 2. 蓝牙 / 系统设备

| 来源 | 设备 | 标识 | 通道 | 状态 | 默认 | 文档 |
|---|---|---|---|---|---|---|
| EDIFIER | W820NB | HFP 网关 | `DEVPKEY_Device_BatteryLevel` | 本机已验证 | 开 | [code-flow.md](../project/code-flow.md) §3 |
| 经典蓝牙耳机 | 通用 HFP 网关 | — | `DEVPKEY_Device_BatteryLevel` | 本机已验证（EDIFIER 样本） | 开 | [code-flow.md](../project/code-flow.md) §3 |
| 本机电池 | `sys:battery` | — | `GetSystemPowerStatus` | 本机已验证 | 关 | [code-flow.md](../project/code-flow.md) §3.1 |

## 3. 不支持 / 无电量通道

| 品牌 | 设备 | 标识 | 原因 | 状态 | 默认 | 文档 |
|---|---|---|---|---|---|---|
| 弱水时砂 ROSE | FIRST ANGEL | `38FF:0001` | 2.4G 主机侧无电量通道 | 不支持 | — | [rose.md](brands/rose.md) |
| 北通 BETOP | 鲲鹏20 蓝牙模式 | — | 本机所查模式无电量通道 | 不支持 | — | [betop.md](brands/betop.md) §1.8.3 |
| 华硕 ASUS | AURA | — | 与电量无关 | 不支持 | — | — |
| 系统虚拟设备 | Virtual Multitouch | — | 与电量无关 | 不支持 | — | — |
| lifeme | 音箱 | — | 与电量无关 | 不支持 | — | — |

## 4. 社区反馈与待核实设备

以下条目不计入已验证清单。设备名称和编号取自反馈，等待可复现的接口、报文及对应读数。请勿公开序列号、蓝牙地址或完整设备路径。

| 设备 | 反馈身份 | 当前结论与下一步 |
|---|---|---|
| [飞智 APEX4](https://github.com/evren-oct/vigil-watt/issues/135) | 未确认 | ZIP 仅含雷柏，需飞智厂商接口及带充电切换的采集 |
| [盖世小鸡 启明星2](https://gitee.com/YGWG-LX/vigil-watt/issues/IKRB3I) | `3537:1098` | IG_00 游戏接口不适用，另见 [MI_02 厂商接口](brands/gamesir.md)，有线及充电待证 |
| [前行者 A5 Pro](https://github.com/evren-oct/vigil-watt/issues/110) | `258A:0136` | [只有 DPI 事件](brands/eweadn.md)，需官方软件读取电量的请求和应答 |
| [西伯利亚 X7 Ultra Max](https://github.com/evren-oct/vigil-watt/issues/94) | `36F9:AA20` | MI_03，FF0A:0001，29 帧中出现 00 55 12 和 00 55 14，需两个已知电量下的同类帧及插拔时间，不能以零填充判离线 |
| [IQUNIX Q101](https://github.com/evren-oct/vigil-watt/issues/87) | `369B:0184` | FFA0:0002，25 帧。A1 50 帧参考 36% 时偏移 7/8 为 37/36，另见偏移 8 为 BC。需第二电量点及充电对照，见 CR-134 |
| [华为 FreeBuds SE 2](https://gitee.com/YGWG-LX/vigil-watt/issues/IKTOIU) | 蓝牙 RFCOMM / SPP | 已有方案，示例为构造数据。未接入专用协议，需左右耳及充电盒真实响应和同步读数 |

### 御斧 R87

[实机反馈](https://github.com/s0ng1v/Octans/issues/142)报告 `25A7:2420`、MI_00、0001:0006、Feature 65。暂不认领、不查询。需在同一固件确认查询帧，并区分[共享接收器](protocols.md#2-共用号段的陷阱认领前必读)。

### 社区贡献的六款外设

[Gitee IKRX0N](https://gitee.com/YGWG-LX/vigil-watt/issues/IKRX0N) 和 [GitHub #106](https://github.com/evren-oct/vigil-watt/issues/106) 跟踪同一批贡献。贡献者报告在自己的改版上实测，尚未确认下面这些身份在本项目的完整读取路径。

| 型号 | 贡献者报告的 VID:PID | 核对重点 |
|---|---|---|
| 黑爵 AJ199 | `25A7:FA7B` / `25A7:FA7C` | 分开核实有线与接收器查询、回包 |
| 达尔优 EK75 | `260D:0045` / `260D:0042` | 键盘 Feature 通道，不能沿用 A950 鼠标结论 |
| 迈从 K99 | `05AC:024F` | 与狼蛛、高斯、瓦尔基里等设备共用编号，需接口和产品串；与 K99 V3 的共享接收器分开 |
| ATK A9 Ultimate | `373B:11B6` / `373B:11D9` | 11D9 只作接收器，11B6 缺电量口与应答，需核对配对本体 |
| 雷柏 VT1 PRO MAX | `24AE:1233` / `24AE:4433` | 核实两种连接下的心跳与充电变化 |
| LEOBOG GM3 | `258A:0138` / `258A:0136` | 核实 Feature 报告长度、ID 和读数来源 |

## 维护规则

- 新设备先改 `specs/*.protocols.json` 或目录 JSON，再在本表加一行；状态没有真机证据就写「仅实现待验」。
- 状态升级必须能指出证据（读数、对照截图、抓包记录），不接受「代码已接入」当成「已验证」。
- 本表只回答「这台设备现在怎样」；帧格式、偏移、时序仍在各品牌文档，不在这里复制。
