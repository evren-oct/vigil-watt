# VGN 鼠标、键盘与耳机

> 2026-12-24 · [双端目录核验](../reference/vgn-r1.md) · [运行目录](../../../src/VigilWatt.Core/Plugins/Vgn/vgn-catalog.json) · [支持矩阵](../support-matrix.md)
>
> 网页 174 条、桌面 170 条，去重后 171 组 VID:PID，19 个协议族。14 组可在身份匹配且授权后主动查电量，91 组仅接收，66 组只登记。这是接口覆盖，不能换算为已实测产品数。下文第 6 节列出本轮新增查询和验证边界。
>
> [原始协议账本](../reference/vgn-protocols.json) 保留 #125 当时的分类。运行范围用双端快照与独立实现重新核对，共用号段另见 [protocols.md](../protocols.md) §2。

## 1. F1 V5 Turbo+（`kc2`）

### 1.1 接口与来源

官方网页驱动 `hub.vgnlab.com.cn` 的前端 bundle：设备表 `{vendorId:14621, productId:6691/4134, usagePage:65473, usage:1, customDeviceType:"vgn-kc2"}`，
控制器 `serveProvider:"kcMs2"`、`reportId=179(0xB3)`。本机在 `391D:1A23`（2.4G dongle）与 `391D:1026`（插线）上验证。

厂商接口 `usagePage 0xFFC1 / usage 0x0001`，进/出各 64 字节。

### 1.2 帧

WebHID 数据层 63 字节、**无校验字节**（官方驱动 `sendHidBuffer` 直接 sendReport）：

```
[0]=命令(0x06)  [1..62]=0
```

Windows 的 WriteFile 缓冲首字节是 report ID，故缓冲 64 字节、数据层整体右移一位：`buf[0]=0xB3 buf[1]=0x06 …`。

应答是"配置帧"（命令回显 `payload[0]==0x06`），电量不占独立命令，打包在其中：

```
payload[19]  bit0-6 = 电量 %   bit7 = 充电中
```

真机样本（插线充电中）：

```
B4 06 00 20 20 60 90 01 20 03 40 06 80 0C 00 19 01 06 00 05 A4 50 C3 ...
│  └ 命令回显                              └ payload[19]=0xA4 → 36% 且 bit7=1 充电
└ 应答 report ID (0xB4)
```

这一帧是"设备配置"整帧（回报率、灯效、`payload[20..21]=50 C3` 等数值都在），只有 `payload[19]` 的语义能直接对上官方驱动源码，所以只取它。
同一只鼠标另有一个可写 report ID `0xB5`（真机实测同样可用），插件按 0xB3 → 0xB5 顺序试，写失败即换下一个。

### 1.3 验证边界

同一只鼠标插线后会换 PID（`1A23` → `1026`）并少掉那个 33 字节接口，**两个 PID 都要认**，否则充电期间设备会从列表里消失。
本机验证到电量与充电位；不同固件、其它蜻蜓型号未验证。

### 1.4 R2 鼠标身份目录与蜻蜓 3 Turbo+

[鼠标目录](../../../src/VigilWatt.Core/Plugins/Vgn/vgn-mice.json) 按 [R1 网页快照](../reference/vgn-web.json) 收录 KC2 23、Y2 29、F1-PM 9 条。旧鼠标表与新路由表分别核对，F503、F505、F506 只在新路由表启用查询，另有明确 listen 规则时可只读接收，不按名称或接收器继承能力。五条查询路径仍受插件开关、会话许可和接口判据限制。仅登记的 Y2 / F1-PM 身份若命中 3554、FF02/0002、17/17，也不应由 Pulsar 兜底查询。未覆盖 3554 下的其它产品。

新增 391D:1A21 在桌面与网页表均为 Dragonfly 3 Turbo+，接口 mi_01。与 [PhoneBox 真机记录](https://github.com/ersinkoc/phonebox/blob/f5b32cde5757855e5f9051d9ff01dfa553249e26/agent/PhoneBox.Agent/BatteryMonitor.Vgn.cs) 交叉核对。只接受 FFC1/0001、64/64 的目标集合，已知输出 ID 必须是 B3。只发一次 B3 06，禁用 F1 V5 的备用 ID。仅接受 64 字节 B4 06，整帧偏移 20 取低七位，按上游保守接受 1–100，0 暂无读数。充电状态保持未知。1024 有线身份不继承。所有 VGN 设备不再按连续读失败次数标离线，保留接口拔除处理，静默时旧值可能继续显示。

**指针遥测边界**。网页 KC2 的 06 应答按有线或无线读取载荷 [2] 或 [3] 的高四位，属于回报率编码。E2 事件 [5] 和 [6] 是当前 DPI 索引及回报率码。Y2 / F1-PM 的 updateMouseInfo 读取 flashData 的 CurrentDPI，并对 flashData[0] 做回报率转换，未包含在 BatteryLevel 中。未核实型号码表、会话条件和档位对应值，本轮不增加配置区读取，不把索引当 Hz 或 DPI。

## 2. F2 大师+（`y2`）

### 2.1 接口与来源

官方 VGN VHUB（Electron）`app.asar` 里的 `JmServe` 类：设备表 `{vendorId:13652, productId:64342, path:"mi_01&col05", customDeviceType:"vgn-y2", reportId:8}`。
本机在 `3554:FB56`（自报 `Dragonfly F2 Master+`，厂商串 `Compx`）上验证。

**这颗 dongle 不是 `0x391D`**——`0x3554` 是 Compx 共用号段，狼蛛 F99 Pro（`3554:FA09`）也在这段里，
所以不能按 VID 认领，必须带 usage 与长度：`0xFF02 / 0x0002`，17 字节双向，report ID 固定 `0x08`（写别的 ID 会被驱动直接拒）。
Pulsar 的宽候选会与这条精确身份重叠，因此 Pulsar 侧显式排除 VGN y2；VGN 关闭时该接口保持无人认领，
不得回退到派世查询。对应离线验收见 `PulsarVgnCandidateConflictTests`。

### 2.2 帧

payload 16 字节，report ID `0x08`，Windows 侧缓冲 17 字节：

```
[0]=命令  [1..14]=参数/数据  [15]=校验
crc = (85 - sum(payload[0..14])) & 0xFF
payload[15] = (crc - reportId) & 0xFF
```

应答（WebHID 的 data 不含 report ID，Windows `ReadInput` 含，前者即后者去掉首字节）：

```
[0]=命令回显  [1]=0 表示成功  [5]=电量%  [6]=1 表示充电中  [7..8]=电压 mV（大端）
```

真机样本（2026-10-21 本机，未插线）：

```
发 08 04 00 00 00 00 00 00 00 00 00 00 00 00 00 00 49
收 08 04 00 00 00 02 50 00 0F C8 00 00 00 00 00 00 20
    └ 命令回显        └ [5]=0x50=80%  └ [6]=0 未充电  └ 0x0FC8=4040mV
```

同一次会话里 `DeviceOnLine(0x03)` 的应答 `08 03 00 00 00 01 01 35 D9 …` 电量位不在同一下标，
所以解析必须卡命令回显，不能只认长度。

### 2.3 验证边界

有线形态 `3554:FB57` 来自 VHUB 设备表，同族同协议，**本机未复测**；低电量、充电切换未验证。

## 3. V98 Pro 键盘（`320F:5088`）—— 贡献者声明，本机未复测

**身份限制**：官方网页表有七个型号共用此接收器和集合。仅当产品串对应 VGN V98 PRO（可带 2.4G Dongle 后缀）、MI_01&Col01、输出 ID 04、输入输出同为 17 或 64 字节时查询。通用产品串可能因此不显示。S99、V98pro V2、Rainy75 与空字符串均不继承。

厂商集合 `0xFF1C / 0x0092`，输出 ≥17 字节；键盘不发心跳，必须主动查。

```
发  04 00 00 1A 06 00 00 00 …        # report ID 0x04 + 7 字节查询帧，无校验
收  04 …  [3]=0x1A（电量帧标志）  [8]=电量%  [9]=充电标志
```

运行时要求完整 04 00 00 1A 06 前缀并排除请求回显。参考 MyFinder 的慢响应记录，等待上限调到 2.5 秒。
会写帧，与蜻蜓共用 `PluginEnabled["Vgn"]`、默认关，只在 60 秒主轮询里查。

[V98 Pro 多连接反馈](https://gitee.com/YGWG-LX/vigil-watt/issues/IKPQCO) 另涉及有线与蓝牙。当前[序列号配对表](../../../src/VigilWatt.Core/Plugins/Vgn/VgnDevicePairing.cs)仅含下节两组鼠标，不能据此认定 V98 Pro 的有线、接收器和两个蓝牙通道已统一。

## 4. 插线后的双接口去重

以下只适用于 F1 V5 和 F2 大师+。同一只鼠标插线时接收器与本体两条接口同时在场，两条都认领会变成两行互相矛盾的读数（一行充电中、一行还是插线前的旧电量）。
`VgnDevicePairing.WirelessPathsToSkip` 按**序列号**配对（同一只设备的两条接口报同一个 SN），只保留插线那条——只有它带充电状态；
用户真有两台同型号鼠标时 SN 不同，不会被误合并。基类通过 `SkipPathsForThisPass` 钩子把这些路径从本轮摘掉。

## 5. 写入与开关

插件默认关闭。启用后，主动路径仅允许 BatteryRead，新路径在发送前再次核对句柄报告类型、ID 与完整位数。Feature 的 Set 和 Get 分别经过会话授权。无自动切换设备模式、写配置、递归重试或蓝牙探测。静默、休眠、错误及授权撤销均不作为离线证据。

被动路径用 OpenRead，探测期最多读取四次，每次 100 ms。收到有效帧才认领，之后由监听线程读取。主轮询不抢读。若设备只应答官方驱动查询，单独运行 VigilWatt 可能一直没有读数。共享型号不继承充电、连接方式、DPI、回报率或其他能力。

## 6. 新增查询与依据

[桌面包](https://cdn.vgnclub.com/vgn/driver/vhub/VGN_VHUB_4.0.11.zip) SHA-256 与 R1 相同。解包读取 dist/renderer/assets/home-BDI0GBuB.js，SHA-256 为 `6f7520672840a854e638b6e37caa21846ad3b443f3fb10839d5237e937fd62c2`。以下下标均含 Windows Report ID。三种 Feature 均为 65 字节、ID 0，命令在 [1]，校验在 [8]，余位补零。未执行安装程序，未在本项目连接真机。

| 型号与 VID:PID | 查询及解析 | 独立证据 |
|---|---|---|
| Dragonfly 3 Ultra 391D:1A25、1028 | F7 读接收器 [3]，休眠 [5] 非零时丢弃。8A 读有线 [2]。官方 23474、23591、24455 行 | [Linux 项目实测表](https://github.com/hoangtl2/vgn-hub-linux/blob/2b93e8706c08d1a909a7ed03f47a6b435df7d2e2/README.md)、[解析](https://github.com/hoangtl2/vgn-hub-linux/blob/2b93e8706c08d1a909a7ed03f47a6b435df7d2e2/vgn_hub/protocols/ry_mouse.py)、[X-Battery](https://github.com/youmikk/X-Battery/blob/7eec9f8e0256be766cbb644179c56d3dd5496b42/src/backends/vgn_ry.rs) |
| Dragonfly 3 Pro Max 391D:1A04 | F7，状态、百分比和休眠按接收器判断 | [MyFinder 贡献者对照 91–92%](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/vgn_ry_ms.py) |
| Neon75 Air 391D:2A05 | F7 读 [2]，要求已配对键盘、在线且不在更新。官方 17328 行 | [BrimDeck 转引实测](https://github.com/MoFeng2223/BrimDeck/blob/5b2deaef870b5387518df7e44d2f7468b61e68f5/src/BrimDeck.Core/Brands/RongyuanStatus.cs)，插线可能跳至 100%，不推断充电 |
| Falcon 3 Extreme 391D:1A2A | 仅 REV_0129、产品串 Falcon 3 Extreme、MI_00&Col03、FFA0/0002，64 字节 A0 02 25 → A1 02 25 [3]。官方 37611、38406 行 | [#912](https://github.com/wushuai0802/myfinder-device-battery/issues/912) 87% 实测，排除 33 字节变体 |
| F1 MOBA 有线 F506 / Dragonfly 4K 接收器 F505（3554） | 目录 MI_01&Col05，FF02/0002、17/17、ID 08，分别要求产品串 VGN F1 MOBA / VGN Dragonfly 4K Receiver | [#172](https://github.com/evren-oct/vigil-watt/issues/172) 的 08 04 应答与 F503 共用解析。偏移 6 为百分比，7 为充电位，8–9 为大端电压。省略字节补零仅用于合成测试。保留原值，不按 PID 配对，不从超时推断离线 |
| F1 Pro 3554:F503 | MI_01&Col05，FF02/0002，17/17，输出与输入 ID 08。只发 `08 04`、14 个零及 `49` | [#103](https://github.com/evren-oct/vigil-watt/pull/103) 应答 `0804000000025F001005000000000000D3`，95%，4101 mV。未验证有线、充电切换或休眠恢复 |
| V98 Pro V3 258A:024F | 20 字节 13 4A 01，校验前 19 字节和，[5] 电量，[6] 高半字节 0/1 区分充电。官方 16070、16225 行 | [#190](https://github.com/wushuai0802/myfinder-device-battery/issues/190) 99% 插拔对照，测试含实帧 |
| V98 Pro V4 391D:2A03 | 64 字节 09 87 直接查询，[7] 电量。官方 35657 行。无 66 分包回退 | [#530](https://github.com/wushuai0802/myfinder-device-battery/issues/530) 57% 反馈、[上游解析](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/vgn_v4_keyboard.py) |

[项目 #109](https://github.com/evren-oct/vigil-watt/issues/109) 的 1A25 采集是 MI_01&Col04、FFFF/0001、输入/输出/Feature 为 4/0/0，无法验证电量。目标为 MI_01&Col01、FFFF/0002、Feature 65。采集摘要会提示目标集合，绝不在错误接口发包。未纳入用户原始日志。

[V98 Pro V4 的 Gitee 反馈](https://gitee.com/YGWG-LX/vigil-watt/issues/IKRB2T) 记录了 8 条报告号 09、长度 64 的输入，未附可定位电量字段的原始包。当前 `391D:2A03` 查询要求 MI_03、FF60/0061、输入输出均为 64 字节且输出报告号为 09。上表的外部读数不能替代本项目实测。

## 7. 只接收与仅登记

[蜻蜓 3 Pro 反馈](https://gitee.com/YGWG-LX/vigil-watt/issues/IKX47T) 中的 `391D:1A03` 和 `391D:1003` 在[运行目录](../../../src/VigilWatt.Core/Plugins/Vgn/vgn-catalog.json)均为 `listen: yjx`。需匹配 MI_02、FF01/0010 和 65 字节输入。仅监听，未授权主动查询。1A03 也有通用接收器名称，不能单凭 PID 确定配对型号。复测时请记录是否运行官方驱动、设备是否主动发帧及同刻官方电量。

KC2、Y2、F1-PM 复用前述规则。另核对桌面端 King（21844）、LD（37611）、永嘉信（25551）、N87（41575）、微胜（9179）、ZHOU（22918）、Siren V2（28118）及 V3/V4 接收器。耳机分别为 372E:10BB 和 391D:0010，ZHOU 排除请求回显，Siren V2 按十档显示。详见 [MyFinder 的对应实现](https://github.com/wushuai0802/myfinder-device-battery/tree/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers)。被动规则包含根据官方实现构造的测试样例，不能据此认定所有固件能自发上报。

vgn-byMs、flash75、flashextreme、arbit、vgn-kt 五族全部仅登记。缺少可独立核验的读取路径、SDK 交互或分包响应，未试发。其他族未开放的身份包括共享冲突 3554:FA09、报告编号不一致的 391D:2A06、没有型号级实测的 Feature 接口等。新证据须区分接收器和本体，记录 VID:PID、产品串、MI/Col、Usage、报告类型、ID、长度、固件版本与官方读数。

运行 `python scripts/build-vgn-routes.py --check` 校验目录，`python scripts/check-vendor-coverage.py --all --strict` 对照双端身份与证据。原始表和解析规则变更须一起审查，不能仅凭出现于设备表添加查询。
