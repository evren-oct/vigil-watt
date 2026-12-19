# 2.4G 协议手册（索引）

> 来源包括真机记录、官方脚本、开源实现和离线样本。协议索引用于查找资料，实际验证状态以[设备支持矩阵](support-matrix.md)为准。
> 2026-10-21 按品牌拆分：本文只留**索引 + 通用陷阱 + 抓包资料**，协议细节在各品牌文档里。
> 零写入原则与写入闸门见 [safety.md](safety.md)；来源与许可边界见 [sources.md](sources.md)。
> **设备是否已验证、默认开关、维护者是否复测，统一看 [support-matrix.md](support-matrix.md)。** 下表的验证备注列只是协议层提示，不是权威验证结论。

## 1. 品牌索引

| 品牌 | 型号 | VID:PID | 文档 | 验证备注 |
|---|---|---|---|---|
| 因科特 Incott | G23 | `093A:522C` | [incott.md](brands/incott.md) | 型号确认后读取 |
| 达摩鲨 Darmoshark | Telink / Nordic | `248A:FF30/FF31`、`1915:0723/0725/0734` | [darmoshark.md](brands/darmoshark.md) | 仅离线验证配对和本体 |
| 迈从 MCHOSE | G87 键盘 | `41E4:2001` | [mchose.md](brands/mchose.md) | 本机验证 |
| 赛睿 SteelSeries | Aerox 3 Wireless | `1038:183A/1838` | [steelseries.md](brands/steelseries.md) | aerox3-gen1 |
| 迈从 MCHOSE | 通用 2.4G dongle（G87 V2 / G75 V2 / K87S / K99 V3） | `3837:3033` | [mchose.md](brands/mchose.md) §2.4 | 本机验证（走 CZ 分块读 `cz-block`；不认 0x4D） |
| 迈从 MCHOSE | 0x4D 鼠标通道（`3837:1018` 通用 8K dongle，协议名 `mchose-0x4d`） | `3837:1018` | [mchose.md](brands/mchose.md) §3 | 贡献者真机；**配对型号身份待复核**，另有 4 颗传输 PID 未验证 |
| 迈从 MCHOSE | V9 Pro 耳机 | `291D:385D` | [mchose-v9-pro.md](devices/mchose-v9-pro.md) | 贡献者真机 |
| 美商海盗船 Corsair | SCIMITAR ELITE WIRELESS SE | `1B1C:2B22` | [corsair.md](brands/corsair.md) | Bragi GET |
| 迈从 MCHOSE | X9 耳机 | `3837:6045` | [mchose-x9.md](devices/mchose-x9.md) | 贡献者声明 |
| 迈从 MCHOSE | A5 V2 Ultra 鼠标（反码 Feature） | `3837:100C` | [mchose.md](brands/mchose.md) §6 | 贡献者声明 |
| 迈从 MCHOSE | K7 Ultra 鼠标（官方 Feature `0x11/0x06`） | `3837:1001` / `4150`、`5253:1021`；`5253:1020` 需产品串确认 | [mchose.md](brands/mchose.md) §7 | 状态见 [support-matrix.md](support-matrix.md) |
| 极度未知 HyperX | Pulsefire Haste 2 S | `03F0:0BB8` | [hyperx.md](brands/hyperx.md) | haste-universal |
| 迈从 MCHOSE | G75 Pro 键盘（与 AULA 共用 `3554:FA09`） | `3554:FA09` | [mchose.md](brands/mchose.md) §5 | 贡献者真机 36% |
| 凌豹 LINGBAO | M5PRO Max 鼠标 | `3151:402D` | [lingbao.md](brands/lingbao.md) | 贡献者真机 88%/95%，充电位已校准 |
| 罗技 Logitech | Bolt C548 + MX Master 3S | `046D` | [logitech.md](brands/logitech.md) | 本机验证 |
| 格洛瑞 Glorious | Model O 2 PRO 4K/8K | `258A:201B` | [glorious.md](brands/glorious.md) | CORE 2 Feature / Input 04 |
| 罗技 Logitech | PRO X 2 LIGHTSPEED | `046D:0AF7` | [logitech.md](brands/logitech.md) | 已实现，2.4G 与蓝牙真机验证通过 |
| 雷柏 Rapoo | VT3 二代 | `24AE:1412` | [rapoo.md](brands/rapoo.md) | 本机验证 |
| 北通 BETOP | 宙斯2（T9）/ 鲲鹏20、40、50、70 | [110 条运行身份，官方登记 66 个 PID、118 条身份](reference/betop-catalog.md) | [betop.md](brands/betop.md) §1.4、§1.8、§1.10 | 明确声明可读电量的身份见支持矩阵 |
| 达尔优 Dareu | A950 PRO Mg / Wing | `260D:1117/1196` | [dareu.md](brands/dareu.md) | jm |
| 英菲克 ZHEN | 接收器 | `1D57:FA65` | [inphic.md](brands/inphic.md) | 本机验证 |
| 英菲克 IN9 | 接收器 | `248A:5B2F` | [inphic.md](brands/inphic.md) §2 | 2026-10-31 维护者真机抓包 |
| HECATE | G5M Pro | `35BB:D00B` | [hecate.md](brands/hecate.md) | 贡献者真机 |
| 黑爵 Ajazz | NJ07 MC | `A8A4:2167` | [ajazz.md](brands/ajazz.md) | nj07-v1 |
| DELUX | M900 Pro | `1D57:FA65` | [delux.md](brands/delux.md) | 贡献者真机 |
| AULA | SC580（30 查询、M137） | `089D:062F` | [aula.md](brands/aula.md) §5 | 外部真机，项目待验 |
| AULA | SC580 SE（0C Feature、M057） | `248D:5B5F` | [aula.md](brands/aula.md) §5 | 贡献者真机 76% |
| 鲨鱼 AttackShark | X11 | `1D57:FA60` | [attackshark.md](brands/attackshark.md) | x11-status |
| AULA | SC360（英菲克插件、M3602） | `248A:5B2F` | [aula.md](brands/aula.md) §5 | 贡献者真机 17% |
| AULA | V9 Pro+（04 / 1A） | `320F:22BA` | [aula.md](brands/aula.md) §5 | 外部真机，项目待验 |
| AULA | F87 Pro V2C（AA 10 页 00，核对内层型号） | `0C45:FEFC` | [aula.md](brands/aula.md) §5 | 外部真机，项目待验 |
| 渴创 Keychron | M6 | `3434:D060` | [keychron.md](brands/keychron.md) | launcher-m6 |
| AULA | F87 Pro V2D（AA 10 页 00） | `0C45:FEFE` | [aula.md](brands/aula.md) §5 | 外部真机，项目待验 |
| AULA | F99 MAX（AA 10 双页确认） | `05AC:024F` | [aula.md](brands/aula.md) §5 | 仅实现待验 |
| AULA | SC360 SE、AULA 8K（仅监听，型号不确定） | `249A:5C2F / 320F:22A0` | [aula.md](brands/aula.md) §5 | 仅实现待验 |
| AULA | NOVA98、MINI60HE MAX、MINI 60 HE PRO（仅监听页面 00） | `0C45:FEFC / FEFE` | [aula.md](brands/aula.md) §5 | 仅实现待验 |
| AULA | F99 Pro | `3554:FA09` | [aula.md](brands/aula.md) | 贡献者真机 |
| AULA | HERO 68 Air（2.4G） | `372E:106C` + UUID `12000000000A` | [aula.md](brands/aula.md) §2 | 贡献者真机 10% 放电/充电 |
| AKG | N9 Hybrid（接收器） | `0ECB:20D9` | [akg.md](devices/akg.md) | 贡献者真机 50%；充电状态未知 |
| 凌豹 LINGBAO | K98 键盘（与 AULA 共用 `3554:FA09`） | `3554:FA09` | [lingbao.md](brands/lingbao.md) §2 | 贡献者真机 100% |
| VGN | F1 MOBA 有线 / Dragonfly 4K 接收器 | `3554:F506` / `3554:F505` | [vgn.md](brands/vgn.md) §6 | 见支持矩阵 |
| VGN | F1 Pro | `3554:F503` | [vgn.md](brands/vgn.md) §6 | 见支持矩阵 |
| VGN / VXE | 蜻蜓 3 Pro（yjx 被动监听） | `391D:1A03` / `391D:1003` | [vgn.md](brands/vgn.md) §7 | 待真机验证 |
| VGN | 蜻蜓 3 Ultra（F7 / 8A） | `391D:1A25 / 1028` | [vgn.md](brands/vgn.md) §6 | 外部证据，本项目待验 |
| VGN | 蜻蜓 3 Pro Max（F7） | `391D:1A04` | [vgn.md](brands/vgn.md) §6 | 外部证据，本项目待验 |
| VGN | Falcon 3 Extreme REV_0129（LD 64B） | `391D:1A2A` | [vgn.md](brands/vgn.md) §6 | 外部证据，本项目待验 |
| VGN | Neon75 Air（F7 键盘） | `391D:2A05` | [vgn.md](brands/vgn.md) §6 | 外部证据，本项目待验 |
| VGN | V98 Pro V3（电量与充电） | `258A:024F` | [vgn.md](brands/vgn.md) §6 | 外部证据，本项目待验 |
| VGN | V98 Pro V4（09 87） | `391D:2A03` | [vgn.md](brands/vgn.md) §6 | 外部证据，本项目待验 |
| VGN 蜻蜓 | F1 V5 Turbo+（2.4G / 有线） | `391D:1A23` / `1026` | [vgn.md](brands/vgn.md) §1 | 贡献者真机 |
| VGN 蜻蜓 | F2 大师+（接收器 / 有线） | `3554:FB56` / `FB57` | [vgn.md](brands/vgn.md) §2 | 贡献者真机 80% |
| VGN 蜻蜓 | 3 Turbo+（kc2 仅电量） | `391D:1A21` | [vgn.md](brands/vgn.md) §1.4 | 仅实现待验 |
| 狼蛛 AULA | F108 Pro（与 GANSS 同指纹，按产品名分品牌） | `05AC:024F` | [ganss.md](brands/ganss.md) §7 | 贡献者真机 |
| 狼蛛 AULA | G9 耳机（被动状态帧） | `38A6:0030 / 0021` | [aula.md](brands/aula.md) §3 | 贡献者声明 |
| 狼蛛 AULA | L9 Ultra 鼠标（`0x81` 查询） | `38A6:28FD` | [aula.md](brands/aula.md) §4 | 贡献者声明 |
| VGN | V98 Pro 键盘（`0x1A` 查询） | `320F:5088` | [vgn.md](brands/vgn.md) §3 | 贡献者声明 |
| 索尼 | DualSense 蓝牙 | `054C:0CE6` | [dualsense.md](devices/dualsense.md) | 贡献者真机 |
| Haute42 | Adapter 4DS（DualSense 适配器，USB） | `054C:0CE6`（借用 DualSense 号） | [haute42.md](devices/haute42.md) | 贡献者声明 |
| 阿斯盾 AUSDOM | G04 系列 | `363C:FF9D / FF9C / FF9B / FF9A / FF93 / FF92` | [ausdom.md](brands/ausdom.md) | 只接收 0A |
| 蝰蛇 K-snake | X11 | `A8A5:2255` | [ksnake.md](brands/ksnake.md) | 独立开关，复用 Gmouse |
| 瓦尔基里 VALKYRIE | VK99 | `05AC:024F` | [valkyrie.md](brands/valkyrie.md) | 只接收 20 01 00 |
| 高斯 GANSS | GS3075T | `0C45:FEFE` | [高斯](brands/ganss.md) §9 | 实录对应的厂商集合 |
| 高斯 GANSS | GS3108T-PRO | `05AC:024F` | [ganss.md](brands/ganss.md) §8 | 见支持矩阵 |
| GANSS | GS3104T-Pro | `05AC:024F` | [ganss.md](brands/ganss.md) | 贡献者真机 |
| CHERRY | PIXIU75（2.4G / 有线） | `046A:01E4` / `01E2` | [cherry.md](brands/cherry.md) | 贡献者真机 |
| 派世 PULSAR | X2 V2 | `3554:F508` | [pulsar.md](brands/pulsar.md) | 贡献者真机 |
| 寸渊影弑 DARKRIM | SHADOW | `3654:6901` | [darkrim.md](brands/darkrim.md) | 贡献者真机 |
| 盖世小鸡 GameSir | G7 Pro CE / 启明星2 / Super Nova | `3537:10B9` / `3537:0575`；启明星2 `3537:1098`、Super Nova `3537:103E`（仅离线） | [gamesir.md](brands/gamesir.md) | G7 状态流、启明星 2 仅离线解析 |
| ATK / VXE | VXE R1SE+ | `3554:F58E` | [atk.md](brands/atk.md) §12 | 见支持矩阵 |
| ATK / VXE | VXE R1 星闪（Nearlink） | `373B:10C9` / `373B:10C7` | [atk.md](brands/atk.md) §9 | 无线、有线与拔线后重扫有实测 |
| ATK / VXE | 无线鼠标（F1 Pro Max / F1 V3 ULTIMATE+ / F1 Ultimate 2.0） | `373B:101B` / `101A` / `1303` / `11D9` / `11E4` | [atk.md](brands/atk.md) | 各型号见支持矩阵 |
| ATK | A9 2.0 NK / NK NANO | `373B:1223` / `1216` | [atk.md](brands/atk.md) §11 | FF05 寄存器读 |
| ATK | A98 Pro 键盘（VIA） | `373B:1152` | [atk.md](brands/atk.md) §7 | 贡献者声明 |
| HyperX | Cloud Flight 2 飓风炫彩版 | `03F0:0AC1` | [hyperx-cf2.md](brands/hyperx-cf2.md) | 纯被动，默认开；维护者未复测 |
| 雷蛇 RAZER | 毒蝰 V4 Pro（接收器 / 本体） | `1532:00E6` / `00E5` | [razer.md](brands/razer.md) | 贡献者真机 100%；充电态 Unknown |
| 雷蛇 RAZER | BlackShark V2 Pro (2023) / Viper V3 Pro SE | `1532:0555` / `00DF` | [razer-headset.md](devices/razer-headset.md) · [razer-viper-se.md](devices/razer-viper-se.md) | 贡献者真机 77% / 58% |
| 雷蛇 RAZER | Kraken V4 耳机（接收器） | `1532:056C` | [razer-kraken.md](devices/razer-kraken.md) | 贡献者声明 |
| 雷蛇 RAZER | Basilisk V4 Pro（接收器） | `1532:00E3` | [razer.md](brands/razer.md) §8 | 仅实现待验，电量查询单独许可 |
| 雷蛇 RAZER | 批量鼠标与键盘 | 93 个新增 PID，详见[支持矩阵](support-matrix.md) | [razer.md](brands/razer.md) §8.4 | 已适配、待验证，分项许可 |
| 雷蛇 RAZER | R3 音频与共享接收器 | 21 个新增 PID，详见[支持矩阵](support-matrix.md) | [razer.md](brands/razer.md) §8.6 | 已适配、待验证；V3 五分钟限频 |
| 华硕 ASUS ROG | Strix Scope II 96（Omni 接收器） | `0B05:1ACE` | [asus-rog.md](brands/asus-rog.md) | 贡献者真机 95% |
| 前行者 EWEADN | X87 键盘 / S9 鼠标 | `0C45:FEFE` / `372E:1026` | [eweadn.md](brands/eweadn.md) | 贡献者真机 |
| 黑爵 AJAZZ | AK870 | `3151:4011` | [ak870-ml903.md](devices/ak870-ml903.md) | 贡献者真机 |
| 机械师 | L7 Arctic / L7 Mix | `248A:FF4C/FF4E` | [机械师](brands/machenike.md) | 接收器缓存过滤 |
| 游狼 | VUK、HTX Mini 等 | `33E4` | [游狼](brands/gwolves.md) | 仅离线按 PID 分流 |
| 乌龟海岸 TURTLE BEACH | Stealth 600X Gen 3（600 MAX） | `10F5:2275` | [turtlebeach.md](brands/turtlebeach.md) | 本机验证（RACE 查询型，控制传输） |
| 雷神 THUNDEROBOT | ML903 NearLink Se | `369B:0234` | [ak870-ml903.md](devices/ak870-ml903.md) | 贡献者真机 |
| 弱水时砂 ROSE | FIRST ANGEL | `38FF:0001` | [rose.md](brands/rose.md) | ❌ 2.4G 无电量通道，不再投入 |
| 飞智 FLYDIGI | APEX6（型号 ID 150） | `37D7:2502` | [flydigi.md](brands/flydigi.md) §7 | 见支持矩阵 |
| 飞智 FLYDIGI | APEX5 2.4G 接收器 | `37D7:2501` | [flydigi.md](brands/flydigi.md) | 贡献者真机，维护者未复测 |
| ATK | N9 系列耳机（dongle） | `373B:1204` | [atk-n9.md](devices/atk-n9.md) | 协议已记录，**未实现**（电量走 CDC-ACM 串口） |
| ilovbee | b98 键盘 | `258A:01BB` | [ilovbee.md](devices/ilovbee.md) | 贡献者采集包（issue #68），维护者未复测 |
| 索尼 SONY | INZONE H9 II（WH-G900N2） | `054C:0FA8` | [inzone-h9.md](devices/inzone-h9.md) | 会写帧，默认关闭；维护者未复测 |
| 狼途 LANGTU | T87 | `0C45:FEFE` | [langtu.md](devices/langtu.md) §4 | 见支持矩阵 |
| 狼途 LANGTU | T98 键盘 | `1A2C:8FFF` | [langtu.md](devices/langtu.md) | 贡献者真机（issue #40） |
| 墨将 MOJHON | 烈风2 / GALE2 手柄 | `E2B7:122C` | [mojhon.md](brands/mojhon.md) | 贡献者真机，应用内复看待做 |

### 1.1 设备目录与逆向资料

厂商软件里逆出来的静态资料（型号表、命令表、档位表），不是某台设备的实时协议：

- [mchose-catalog.md](reference/mchose-catalog.md)：迈从设备全景（99 条记录）、鼠标 `0x4D` 命令表、DPI/回报率取数口径。
- [rapoo-catalog.md](reference/rapoo-catalog.md)：雷柏设备目录（109 台 / 195 个 VID:PID / 12 套协议族）、设备图 URL 与档位。
- [mchose-dpi-report-rate-audit.md](reference/mchose-dpi-report-rate-audit.md)：迈从 `0x4D` 的 DPI / 回报率只读协议证据审计。

## 2. 共用号段的陷阱（认领前必读）

- 御斧 R87 的 `25A7:2420` 也见于[其他键盘](https://github.com/battery-hub/battery-hub/issues/456)。[实录](https://github.com/s0ng1v/Octans/issues/142)为 FB，[后续实现](https://github.com/s0ng1v/Octans/blob/75248a1fb9c81a87fe3dc4f0b968c84eb89c3fee/engine/family_request.c#L3256)为 83 加校验。放电、充电、休眠前缀分别为 `00 01 5A 00 01 00 01`、`00 01 5F 01 01 00 01`、`00 00 55 00 00 00 00`。休眠仍保留旧电量。不能依次尝试两条命令来辨认型号。
- `0C45:FEFE` 同时见于前行者、狼蛛和狼途。T87 必须匹配完整产品串和 MI_03，前行者排除狼途产品串。
- `3554:F503` 和 `3554:F58E` 分别对应 VGN 与 VXE 的已登记接口，不能因某一品牌关闭而改用派世查询。
- **`3554` 是 Compx 共用号段**：AULA F99 Pro（`FA09`）、派世 X2 V2（`F508`）、VGN 蜻蜓 F2（`FB56`/`FB57`）都在这里。
  按 VID 猜协议族一定错，判据必须带 usage + 报文长度；`3554:FA09` 上还叠了 AULA F99 Pro、凌豹 K98 与迈从 G75，三者指纹完全一致，
  只能靠会话 ACK 里的型号码分流（[aula.md](brands/aula.md) §1.1、[lingbao.md](brands/lingbao.md) §2、[mchose.md](brands/mchose.md) §5）。
- **`05AC:024F` 是借用苹果号段**：GANSS GS3104T-Pro、GS3108T-PRO、瓦尔基里 VK99 与狼蛛 F108 Pro 的五条接口判据逐条一致，HID 层分不出品牌，
  唯一可用证据是产品名。
=======
- **`05AC:024F` 是借用苹果号段**：GANSS GS3104T-Pro、狼蛛 F108 Pro 与瓦尔基里 VK99 的五条接口判据逐条一致，HID 层分不出品牌，
  唯一可用证据是产品名。VK99 实测自报 `VK99Pro Wireless Receiver` 且自发推送电量帧（GANSS 需写查询），
  两插件按产品名互斥（GANSS 排除 `VK99/VALKYRIE` 名，Valkyrie 要 (注册乌龟海岸/瓦尔基里插件并接入设备支持矩阵与文档索引)
- **`1D57:FA65` 被两个品牌共用**：英菲克 ZHEN 读被动 `0x03` 帧，DELUX M900 Pro 读 `0x000A`，靠长度与块结构区分。
- **`248A` 是 Telink 通用号段**：英菲克 IN9（`5B2F`）与不少键鼠共用它，按 VID 猜协议一定错；
  判据必须带 usage（`0xFF00/0x0001`）与 feature 报文长度（33），见 [inphic.md](brands/inphic.md) §2.1。
- **会写帧的插件默认关闭**，开关本身就是写入授权；别在认领判据里放宽到「同 VID 就试」。


## 3. 官方资料地图（抓包/查协议用）

- M HUB WEB（网页驱动）：https://www.mchose.com.cn/#/home → `#/connectDevice`，支持列表明确含 **G87 Series**
- CZ 键盘驱动 SPA：`https://www.mchose.com.cn/cizhou/CZ_SHARED_DATA/asset-manifest.json`（内含 layout-g87_v2.js）
- 配置中心版本清单：`https://cdn.mchose.com.cn/configCenter/config/global.json`（base64 zip，内含 keyboardConfig 哈希）
- 桌面版 MCHOSE HUB：`https://cdn.mchose.com.cn/MCHOSE_HUB_installer.zip`（Electron，未验证是否支持 41E4 老款）
- 官方设备表（打包在主 JS 里）：G87 V2 有线 = 0x3837:0x2015，官方通用 dongle = 0x3837:0x3033；0x41E4 世代 = Ace60/Ace68/Jet75/Mix87/Zero75 等有线型号 + 老款 dongle（0x41E4:0x2001 不在官方表里，但协议同代）；K7 Ultra = `3837:1001/4150`、`5253:1021`（`5253:1020` 与 A7 共用，需产品串确认），走 Feature `0x11/0x06`
