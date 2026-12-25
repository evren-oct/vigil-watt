# VGN R1 驱动目录核验

2026-12-24 · 基线 `dev@83dc2b93` · 仅供调研。未修改运行目录、主动查询许可、设备能力或验证状态。

## 结论与桌面端依据

[桌面端快照](vgn-desktop.json) 包含 170 条定义、157 组 VID/PID、18 个协议族。按下述四项规则，[第三方表的 155 条记录全部可对应](vgn-desktop-diff.tsv)。另有 15 条桌面记录，分别属于 rongyuan 3、vgn-byMs 2、vgn-ry-mouse 2、cmedia 3、lx 5。原资料能用于目录研究，查询帧、读数、能力和真机声明仍需逐项核验。

[双端索引](vgn-cross.tsv) 按 VID/PID 列出两份快照的行号（从 1 起）。合计 171 组，147 组共有、14 组仅网页、10 组仅桌面。共有 ID 的协议族集合均相同，目录 Report ID 集合仅下述 V87Pro V2 两组不同。旧表仅在网页缺失的两条 yongjiaxin 记录在桌面端均存在。共享 ID 不宜折叠为单一产品。

[官方站点接口](https://www.vgnlab.com.cn/api/drive/sites) 的 type 4 指向 [V HUB 4.0.11 ZIP](https://cdn.vgnclub.com/vgn/driver/vhub/VGN_VHUB_4.0.11.zip)。只解包，不运行安装程序。依次提取 VGN_VHUB_installer.exe、$PLUGINSDIR/app-64.7z、resources/app.asar、dist/renderer/assets/index-CiSECbgR.js。读取 deviceList 和 deviceEarphoneList。快照 bundleSha256 指向相应 JS。

- ZIP SHA-256 为 `cd38ee2f45985be4b7250fadc1443fb14ab43b001746743578acb03674c35957`
- app.asar SHA-256 为 `15c0b7dba51594cd50e64c4a0cef9ec49f1b83ca7bb69ab26ef2fbf4037c305f`

桌面 renderer 第 112521 行的 Command.BatteryLevel 分支读取 receivedData[5]，以 [6] 等于 1 判充电，随后在特定条件下使用 Battery.getDisplayLevel() 更新显示。测试应分别记录设备原始百分比与官方界面显示值。此处没有验证优化算法或其他协议族。

## 网页版与第三方资料

从 [V HUB 网页版](https://drive.vgnlab.com.cn/) 的 [固定 JS](https://drive.vgnlab.com.cn/assets/index-BGKFYZCo.js) 提取 deviceList 与 deviceHeadphonesList，保留原始字段和顺序。 [网页快照](vgn-web.json) 包含 108 条鼠标、65 条键盘、1 条耳机记录，合计 174 条，161 组 VID/PID、17 个协议标识。缺失的 receiver 保持缺失，空名称保持为空。产品记录、本体和接收器均可能重叠。

对照 [#125 导入表](vgn-official.json) 的 records，不混入单列的 runtimeExceptions。[逐行差异](vgn-web-diff.tsv) 中 row1Based 从 1 开始。按 VID/PID 及名称配对，忽略大小写、空白、旧表 RX 前缀和未命名占位。仅在双方该 ID 唯一时按 ID 提供异名候选。旧表没有足够的接口信息，匹配不证明设备身份、读取能力或连接方式。

| 类别 | 行数 | 处理 |
|---|---:|---|
| matched | 121 | 规范化名称、ID、协议族和目录 Report ID 相同 |
| name-review | 30 | 核对不同命名、通用接收器名及版本差异 |
| matched+report | 2 | V87Pro V2 的 391D:2015 / 2A06 在旧表为 9，网页表为 0。等待调用点与实帧核对 |
| old-only | 2 | 391D:1018 / 1A15 留存，不据此删除 |
| source-unpaired | 21 | KC2 11、byMs 4、rongyuan 3、ry-mouse 2、KT 1。保留为调研数据 |

## 交叉验证与下一批范围

- **共享键盘身份**。320F:5055 有 8 条，320F:5088 有 7 条。后者同为 FF1C/0092、Report ID 4。旧表已有七个名字，但 [VgnPlugin](../../../src/VigilWatt.Core/Plugins/Vgn/VgnPlugin.cs) 依然固定显示 V98 Pro。网页 weisheng 处理类还读取 productName。[BatteryMonitor](https://github.com/JKWTCN/BatteryMonitor/blob/25c221326391e26b62ae2b7db8e72ce8538ff909/src/providers/hid/VgnHidProvider.cpp) 仅映射为 S99。应先验证产品串、共享接口与冲突处理，证据不足时保持型号未知。
- **KC2**。网页表 391D:1A23 的 reportId 为 0，实际 getDeviceInfo 使用 179 (B3) 和命令 06，电量取载荷第 19 号字节低七位。[PhoneBox](https://github.com/ersinkoc/phonebox/blob/f5b32cde5757855e5f9051d9ff01dfa553249e26/agent/PhoneBox.Agent/BatteryMonitor.Vgn.cs) 含 Report ID 的索引为 20，仅自述实测 1A21。不能据此确认高位充电语义。
- **Y2 / F1-PM**。网页共享处理器，BatteryLevel 命令 04，载荷索引 5 为电量，索引 6 与 1 比较。[mouse_tray](https://github.com/Fan4Metal/mouse_tray/blob/65ec0db3feca67c5d114743f85c58b79c228edbd/mouse_tray/drivers/chipset/nordic52.py) 的整帧索引为 6、7，将后一字段按有线状态解释。3554:FB3E 在网页标 Y2 Ultra，在该项目标 F2 Pro Max。复用解码前先验证路由、归属和状态语义。
- **蜻蜓 3 Ultra**。网页与 BatteryMonitor 均指向 391D:1A25、vgn-ry-mouse，网页接口 FFFF/0002。[#109](https://github.com/evren-oct/vigil-watt/issues/109) 仍需实帧核验。
- **耳机**。391D:0004 属于 deviceHeadphonesList 的 VGN Mo，vgn-kt 单独评估。网页缺少的 cmedia、lx 保留原账本状态。

外部项目可能共享上游资料，代码相符只用于交叉检查。R2 优先核对 KC2、Y2 和 F1-PM 的 61 条记录，按型号、链路与接口逐项判断。未进行真机通信。

## 离线复现

使用 Python 3.10+，在仓库根目录执行。脚本校验固定 JS 的 SHA-256，只读解析字面量，不执行厂商脚本。不带 --check 时只重建两个快照、两份差异表和双端索引。

```sh
python scripts/audit-vgn-vhub.py /path/to/index-BGKFYZCo.js /path/to/index-CiSECbgR.js --check
```
