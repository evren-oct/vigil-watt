# 变更历史（changelog）

> 只留「改了什么 + 为什么」。协议、坑、流程在专题文档，这里不抄第二份。
> 新会话不必读。每条一两句；单日新增超过 15 行就是写长了。发版只在文末版本表加一行。构建结果、打包耗时、文件清单不记（`AGENTS.md` §3）。
> **只保留当月条目**，跨月时跑 `python scripts/archive-changelog.py` 把整月搬进 `archive/`；全文上限 250 行（`check-doc-health.py` 会拦）。

> 更早的条目见 `docs/project/archive/`：`changelog-2026-10.md`、`changelog-2026-11.md`

## 2026-12-21

- **北通主动查询许可与能力分离**：目录新增独立 `activeOperations` 许可，仅 `5158` 获电量查询授权；`5159` 保留能力与广播解析但静默零发送，`5191` 继续不主动查询。
- **Pulsar 不再越过 VGN y2 身份**：派世宽候选精确排除 `3554:FB56/FB57` 的 y2 接口，VGN 关闭时保持无人认领，不按插件顺序或竞态回退发送。
- **HECATE 安全文档对齐代码**：区分 G5M Pro `D00B` 的 64 字节查询路径与 G3M/Wireless `D3FB` 的 17 字节查询路径；两者各有默认关闭的独立插件开关，不再把 `D00B` 误记为纯被动。
- **统一重叠身份裁决**：新增纯 `DeviceOwnershipSnapshot`，VGN 精确接口与 FA09 共享指纹均按开关和已确认 ACK 路由；FA09 取消 2 秒等待与竞态，单一持有者确认前不发布电量，正确品牌关闭时不回退。
- **主动操作许可与能力分离**：`ProtocolEngine` 默认不再允许主动查询；迈从逐型号/传输登记 `activeOperations`，DPI/Rate 无独立许可时零发送，Pending 身份查询先过 `CanWrite`，北通 `5159` 静默零发送。
- **HID 写终态与旧会话保护**：`HidDeviceHandle` 新增提交前失败/成功/在途未知/隔离终态，超时后禁止二次写；ATK 仅在确认提交前失败时回落控制传输，VGN 不再盲切 report ID，释放后的旧句柄探测结果不得提交。
- **17 字节查询公共构帧**：Pulsar、VGN y2、ATK 的固定电量请求共用 `Vendor17Frame` 构帧/校验，保持字节与各自响应规则不变；Pulsar 与 HECATE Wireless 复用受限 `Pulsar17Query` 收发序列。
- **自报身份变化清理能力缓存**：迈从 0x4D 传输通道切换自报型号时清除旧协议/型号缓存并重算状态能力；未收录身份回到 Unverified，不继承旧型号能力或许可。
- **协议治理结项**：S6 完成重试路径审计、下一厂商接入演练、最终追踪与全量离线回归；未迁移直接 HID 操作许可和真机待验项见 [执行追踪](../reviews/2026-12-21-protocol-governance-trace.md)。

## 2026-12-20

- **主列表补回设备详情**：设备卡片恢复 DPI / 档位 / 回报率指标行与「协议 · 剩余时间 · 更新时刻」副行；详情页与任务栏悬停的剩余时间改用 `FormatWithTotalHours`（超过一天补总小时数），修复界面重做时丢失纯小时估算。
- **小组件右键菜单**：新增「刷新」（全量匹配并重画）与「关闭小组件」（等同关闭设置开关并落盘）。
- **日志写入保护**：`Log.Emit` 加 80 行/秒令牌桶（突发 160）、相同消息 1 秒去重、单文件 32 MB 上限与 WARN 摘要/收尾提示，防止异常循环刷盘。
- **后台只匹配已登记设备**：设备入库时登记认领接口 `VID:PID`；后台稳态扫描默认只把已登记设备交给插件，手动刷新 / 保存设置 / 解除屏蔽 / 启动首轮 / HID 接口集合变化（插拔设备）时才全量匹配，避免新设备被过滤挡住；设置页新增「仅刷新时全量匹配」开关（默认开）。
- **自定义设备图标支持内置裁剪**：选图后立即在对话框内进入独立裁剪步骤（应用裁剪后才回到上传页预览/着色），生成 256 规范化 PNG；裁剪在导入时烘焙进资源，设置结构不变，已有上传图标只保留规范化 PNG 无法重裁、只能重选图。
- **自定义图标源图上限放宽**：单边上限 1024 → 4096、总像素 1024² → 4096²，长边超过 2048 的源图解码时缩到 2048 作为裁剪工作图；裁剪最大放大 8× → 64×，修复常见 1280×720 / 2048² 图片直接报“图片尺寸或像素数量超限”。

## 2026-12-15

- **迈从显示名回归官方名称**：设备名只取官方型号或官方 HID `Product`，不再加「迈从 」前缀或「（接收器）」后缀；接收器体系标签不再复用型号名。

## 2026-12-14

- **迈从 V3 真机证据接入**：PR #138 的 G87 V3（`0x2029`，flags `0x03`，89%）与 PR #121 的 G98 V3（`0x2025`，flags `0x01`，92%）已写入 identities/golden；两型号升 active，K87 V3 继续 candidate。0x4D builder 对 flags `1/3` 都写 XOR 校验；`0x1015` Pending 依次试 `1/3`。见 [基线报告](../reviews/2026-12-13-mchose-identity-baseline.md) §5。

## 2026-12-13

- **迈从身份账本与协议族切换**：新增 `specs/mchose.identities.json`、`MchoseIdentityResolver`、`MchoseProtocolRegistry` 与 `Mchose0x4DFrame`；`Probe` 不再按接口 kind/型号路由，共享 transport 单独出现只 `Pending`，未收录零写入。目录把 `41E4:2001` / `3837:100C` / `3837:4245` 收为 transport，`5253:1020` 降 candidate；见 [mchose-identity-baseline](../reviews/2026-12-13-mchose-identity-baseline.md)。
- **keyboard-v3 与 A5 数据化**：新增 G87/G98/K87 V3 candidate、`0x1015` 共享 transport 与 `keyboard-v3` 0x0900 解析；`flags` 保持 `null` 待真机，不写 `0x03`。A5 的 VID/PID/reportId/码表迁入 `mchose.protocols.json`。按用户要求未构建、未跑测试。

## 2026-12-08

- **迈从协议族兼容矩阵**：新增 [mchose-compatibility-matrix.md](../hardware/reference/mchose-compatibility-matrix.md)，把 BY、CZ、0x4D、V2、Gmouse、A5、K7、V9/X9、WCH 和音频设备拆成协议族；同时落 `MchoseProtocolFamily` 映射、目录族属性、已知协议分派与完整性测试，后续按族补证据，不按型号追加 C# 特例。未改帧、探测顺序或审计脚本。
- **迈从收尾**：A5/K7 `ProbeCooldown` 改为 30 秒；K7 查询拆出 `ReadWindowAsync` 并补 echo→有效帧/只有 echo/无帧三条单测；`probe-mchose-k7-ultra.py` 同步窗口等待；`DeviceCapability` 证据口径对齐 S1/S2/S3。未改协议帧。
- **K7 合并进迈从主插件**：删除独立 `MchoseK7UltraPlugin`，K7 的认领、探测、轮询、SN 归一、能力与显示名全部并入 `MchosePlugin`；协议族仍是独立的 `K7Ultra` 分支，不再按型号单独成插件。
- **A5 合并进迈从主插件**：删除独立 `MchoseA5Plugin`，A5 的 Feature 查询、轮询、冷却和能力并入 `MchosePlugin` 的 A5 族；同品牌不再保留按型号拆分的插件类。

## 2026-12-05

- **K7 Ultra 数据边界与回显修正**：固定帧、偏移、码表和窗口迁入 `specs/mchose-k7-ultra.protocols.json`；查询窗口内不再把回显提前当成离线，补齐数据硬编码门禁。
- **覆盖账本纠正**：迈从共享 PID 不再复制运行态，99 条账本改为 5 运行态/56 被动/38 candidate，另记 7 条运行目录例外；VGN 明确为 18 类官方协议 + 1 条项目例外。

## 2026-12-03

- **迈从 K7 Ultra 官方 Feature 路径**：新增 `MchoseK7UltraCodec` / `MchoseK7UltraProtocol`，按官方 `0x11/0x06` 读四个身份（`3837:1001` / `4150`、`5253:1020` / `1021`）；分类器、目录与 `0x5253` 白名单已接。K7 后续已合并进 `MchosePlugin`，不再单独成插件。官方客户端完整实现经维护者认可作为 S3 证据，`batteryRead` 已标 `supported`；真机复测待做。账本更新为 7 运行态 / 53 被动 / 39 candidate。
- **纠正 K7 Ultra 旧结论**：仓库此前处理的是 K7 V2 Ultra+（`0x4028` / `0x1018`），不是 K7 Ultra；官方 `mouseDeviceReadOrder` / `mouseDeviceReadParser` 一直有 K7 Ultra 数据，缺的是 VigilWatt 实现。见 `hardware/brands/mchose.md` §7。
- **K7 Ultra 校验按官方代码对齐**：官方 `readState` 只用 `pid==0` / `batteryLevel<=0` 判未连接，`chargeStatus` 未知值不丢整帧；代码改为自报 VID 仅记录、PID 为 0 拒绝、未知充电码保留读数，避免把本体身份或新枚举误判掉。

## 2026-12-01

- **厂商覆盖审计落地**：新增只读 `scripts/check-vendor-coverage.py` 与 `vendor-coverage.json`，从现有 Rapoo/Betop 目录计算官方/运行身份差集、未实现协议和 BLOCKED 品牌；北通 6 PID / 8 身份已记 candidate，雷柏 195 PID / 109 型号、11 台未实现已记状态，现有 supported 能力证据已补。另从官方软件/Issue #125 导入 VGN 155 条设备账本（5 运行态 / 151 candidate）、18 类协议族账本（3 运行态/2 SDK-only/14 candidate）和 MCHOSE 合并账本 99 条（6 运行态/53 被动/40 candidate）；`--all --strict` 已通过。严格目录开关与测试已加但暂未启用。
- **产品图下载失败会提示**：详情页顶部加 `InfoBar`，只在远端真的失败时弹一次（关联网、本机没图都不弹），带「重试」（清掉该图 5 分钟失败冷却）与「打开设置」；`DeviceImageService` 新增 `LoadAsync` 返回失败原因，原 `GetImageAsync` 语义不变。此前失败完全静默，用户分不清“下载失败”和“这台设备本来没图”。
- **Debug 默认不再带本地产品图**：`*.png` 只在显式 `-p:DeviceImagesLocal=true` 时复制，默认构建与 Release 一样走按需下载，否则本地命中就永远验证不了下载链路。
- **详情页电量环修正为同心**：轨道与满格原来用 `Ellipse`（描边画在边界内），圆弧用 `Path`（描边居中），两者半径差半个线宽 3.25px，中间百分比时看着像两个错开的圆；现在整圆也走 `Path + EllipseGeometry`。

## 版本

发新版留着上一版全量包才有 delta；清空 `dist/` 再打同版本就没有。见 `dev/build.md` §8。GitHub Releases 为主下载源，Gitee Releases 为镜像备份；上传由维护者手动完成，AI 不代传。**1.0.11 是首个上传 Gitee Release 的版本**（1.0.10 及以前只在本地 `dist/`，故 1.0.11 的 delta 是拿本地留存的 1.0.10 全量包做基准算出来的）。

| 版本 | 日期 | 相对上一包多了什么 |
|---|---|---|
| 1.3.1 | 10-28 | 5 款新设备（墨将烈风2、ATK A9 Air、VXE R1 星闪、华硕棱镜2 / Delta II）；设置页改弹窗、贴片选设备；组合识别与雷柏充电态等 8 处修复；本机试装 |
| 1.3.0 | 10-25 | 8 个新品牌、约 29 台设备；设备诊断页、忽略设备、列表崩溃修复；本机试装 |
| 1.2.3 | 10-21 | 9 款社区设备适配；删除离线设备与永久屏蔽、贴片拖动/选屏/尺寸三处修复、失败不再静默；本机试装 |
| 1.2.2 | 10-19 | 8 款社区设备适配（会写帧的默认关）、更新说明与贡献者页；本机试装 |
| 1.2.1 | 10-18 | 剩余时间估算及原因提示、设备右键重命名简介；本机打包 |
| 1.2.0 | 10-16 | 关于页（介绍 + 检查更新从设置迁出）；本机打包 |
| 1.0.12 | 10-15 | 任务栏贴片悬停显示设备名 |
| 1.0.11 | 10-14 | 更新源换内置 GiteaSource；启动弹窗与进度修复；**首个 Gitee Release**；相对 1.0.10 的 delta 约 68KB |
| 1.0.10 | 10-14 | 历史曲线断档不连线；相对 1.0.9 有 delta |
| 1.0.9 | 10-14 | 历史设备名取最新非占位；曲线悬停气泡稳定 |
| 1.0.8 | 10-14 | Win10 任务栏耳机图标扶正；相对 1.0.7 的 delta 约 80KB |
| 1.0.7 | 10-14 | 版权信息与文件头；相对 1.0.6 的 delta 约 97KB |
| 1.0.6 | 10-13 | 分辨率往返后的贴片位置；有 delta |
| 1.0.5 | 10-12 | 右键菜单 Win32 化。当日又重发两次（真子窗口、CR-65），那两次 dist 是空的，无 delta |
| 1.0.4 | 10-12 | Win10 透明修复；留下 1.0.3 全量包，delta 约 97KB |
| 1.0.3 | 10-11 | 清空后重打，无 delta；同日重发含 CR-53 |
| 1.0.2 | 10-08 | 本机电量。Release 必须 `AllowUnsafeBlocks`（build.md §4） |

### 本机试装（非发布）

| 版本 | 日期 | 说明 |
|---|---|---|
| 1.0.1 | 10-16 | 本机试装包（含更新进度 UI）；版本回落便于测升级，非正式发版 |
| 1.0.2 | 10-16 | 更新进度高水位（多文件不倒退）；本机试装，非正式发版 |
