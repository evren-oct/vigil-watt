# 变更历史（changelog）

> 只留「改了什么 + 为什么」。协议、坑、流程在专题文档，这里不抄第二份。
> 新会话不必读。每条一两句；单日新增超过 15 行就是写长了。发版只在文末版本表加一行。构建结果、打包耗时、文件清单不记（`AGENTS.md` §3）。

## 2026-11-25

- **`0xB5` 长寄存器加会话级负缓存**：`ReceiverSession.ReceiverInfoUnavailable` —— 一次超时后本会话不再为它的其他子寄存器白等。C548 对 `0xB5/0x03`（槽位容量）和 `0xB5/0x51`（Bolt 配对）都不回包，此前每次启动白等 **1.73 秒**（877 + 856ms）；改后 `0x83B5` 超时 2 次→1 次，设备出现 5.72→**3.70s**。重开句柄时连同 `SlotCountProbed` 一起复位。回包但解析不出**不**记负缓存（说明接收器答了，只是布局不同）。
- **HID++ 被动监听不再独占 I/O 锁**：`HidppIO.PumpNotifications` 原来在 `_ioGate` 里读满整个 500ms 窗口、无间隔重入，等于长期占着锁，**每个 `Request` 都要排队约 500ms**（埋点实测 20+ 次，含 `0x83B5` 探测 1346ms、空槽 ping 910ms/400ms 预算）。改成 50ms 切片、每片放锁后再取。整轮发现扫描 **10713→5651ms**，设备出现 10.05s→5.72s，等锁记录归零。剩余项见 CR-181。
- **`进程身份` 日志不再拖慢启动**：`管理员=` / `沙箱组=` 两项改成只在 `LogLevel=Debug` 时计算。实测这一行曾占启动关键路径 **0.95 秒**（组名翻译逐个问 LSASS/AD，域账户二三十个组）；`用户=`/`会话=`/`完整性=` 保留常打——`完整性` 才是 §20 那次事故要看的东西，而且只要一次 `GetTokenInformation`。
- **删掉设置页预热**：`PrewarmSettingsPage` 整段移除，启动基线提交 127.7→100.1MB、专用工作集 ~120→74.7MB。**注意这是"推迟"不是"消除"**：第一次切页要一次性补回 ~30MB（图形/文字栈 + 设置页树），点完所有页面后与预热版持平（153.6 vs 153.3）。
- **页面常驻保留（试过拆，不划算）**：去掉 4 个页面的 `NavigationCacheMode.Required` 后重测，第一轮持平、**重复访问每轮 +28MB 且不回收**，手感却几乎没差别（用户实机判断）。数据与结论见 `dev/runtime-pitfalls.md` §27。
- **`AboutPage` 订阅归位**：原先是构造函数订阅 `App.UpdateStatusChanged` / `UpdateDownloadUi.ProgressChanged` 且从不解绑，靠"页面永不销毁"侥幸成立；改成 `Loaded` 订阅 + `Unloaded` 解绑 + `_hooked` 守卫（§19 的形态）。
- **设备图片清单改懒加载**：`DeviceImageService` 的两个清单改 `Lazy<>`，首次打开详情页才解析。315 个 `manifest.json` 常驻只有 ~0.6MB（667 配色 / 4129 条字符串），**这不是内存优化**，只是把启动期 315 次读盘挪走；日志行随之改成按需输出的「设备图片包（内置）: N 个型号」。
- **隐藏到托盘后修剪工作集**：`MainWindow.HideToTray()` 在 `AppWindow.Hide()` 之后延迟 1.2 秒调 `SetProcessWorkingSetSizeEx(-1,-1)`，`TrayService.ShowMainWindow()` 先取消。起因是用户实测"隐藏半小时仍占 148MB，要等系统内存紧张才掉到 29MB"——非专业用户看的就是任务管理器那一列，而主窗口通常只开一次配置。**只裁驻留页、不改提交**（同期提交 183.8→187.8），口径与取舍见 `dev/runtime-pitfalls.md` §26。

## 2026-11-24

- **Beta 打包通道**：`build-installer.ps1` 增加 `-Version` / `-Channel` / `-OutputDir`；预发布构建只查 `beta` 通道与 prerelease 源，正式版仍走 `win` 稳定通道并在运行时忽略预发布目标。本机已打 `1.4.0-beta.1` 到 `dist-beta/`，未上传。
- **迈从主动查询白名单**：未登记/未验证接口不再发 0x4D / 0x11 / 键盘会话帧；已验证 G87、G87 V2、CZ、0x4D、Gmouse、V9/X9、G75 Pro 保持查询。新增 `MchoseActiveQueryPolicy` 与 Fake Handle 零写入测试，见 `hardware/safety.md` §3。
- **手动目标探测设计**：补充 `TargetSelection` / `DeviceIdentity` / `ProbeResult` 的分离，明确插件预登记 `ProbePlan`、一次性只读授权、`ProbeVerified` 仅作实例级证据、失败保持 `unverified`；不新增通用 `ActiveQueryPolicy`。见 `reviews/2026-11-24-manual-target-probing-design.md`。
- **M2 方案修订**：自动查询与手动探测分离；自动门控按插件逐点补齐，手动探测复用现有插件/解析器/门控，不新增独立协议框架。能力覆盖审计见 `reviews/2026-11-24-active-query-capability-coverage.md`，当前未提交、待审查。

## 2026-11-23

- **协议引擎治理文档体系**：新增治理路线图与协议定义、主动查询安全、身份与能力、回归测试、统一遥测五份专项规范；M1 文档收尾完成，M2 主动查询安全治理列为下一阶段，现有 `protocol-json.md`、`plugin-standard.md` 与 `safety.md` 继续承担原职责。
- **M2 写入点盘点**：静态审计所有 `WriteOutput` / `SetFeature` / `SendOutputReport` 与 ATK 原生后备路径；确认目前只有北通有设备级能力门控，矩阵与风险见 `reviews/2026-11-23-active-query-write-audit.md`。未改代码、未向设备发帧。
- **M2 门控方案定稿**：统一授权顺序为插件开关 → 操作类型 → 设备能力 → 身份/接口 → 熔断；`ProtocolEngine.activeAllowed` 改为调用方显式传值，直接 HID 使用同一策略。因能力声明只覆盖少量型号，先补证据再逐插件启用，方案见 `reviews/2026-11-23-active-query-gate-design.md`。
- **设备状态收口**：新增 `docs/hardware/support-matrix.md` 作为逐台验证状态、默认开关与文档入口的唯一载体；`README.md` 只留本机已验证的 10 台，`handoff.md` §2 与 `protocols.md` 改为链接，不再维护第二份状态表。
- **文档归位与坏链修复**：`vendor-plugin-standard.md` 从 `docs/architecture/` 移到 `docs/dev/plugin-standard.md`；修掉 logitech 源码链接、`capture.md` §8 顺序、`atk.md` 缺失的 §3 与 4.1/4.2 顺序；补 `reviews/archive/README.md` 归档索引。
- **发布口径**：GitHub Releases 为主下载源，Gitee Releases 为镜像备份；上传由维护者手动完成，AI 只做本机打包、不代传。`AGENTS.md`、`dev/build.md`、两份 README 与打包/发布脚本同步标注。
- **文档一致性**：英文 README 缩成 10 台本机已验证 + 矩阵链接；设备图统计改为当前 315 型号 / 667 配色 / 25.8 MB；changelog 与 contributions 按日期排序合并；插件选型表/检查清单收口到 `plugin-standard.md`；新增 `docs/INDEX.md` 生成器与 `check-doc-health.py`。
- **BACKLOG 核查**：代码核对后把 CR-163/164/165/107/66/67/178 改为 `doing`，CR-69 关闭归档，CR-93 摘要按实际代码更新；撞号条目重编号为 CR-172~CR-179；按分诊表把 7 条 WONTFIX 归档、11 条 SOMEDAY 降为 P3。

## 2026-11-19

- **协议 JSON 严格加载**：`ProtocolSpecLoader` 对协议/设备/嵌套/`override` DTO 开启 `JsonUnmappedMemberHandling.Disallow`；设备反序列化错误带资源、条目序号、VID:PID 与 JSON Path。见 `dev/protocol-json.md` §2.1。
- **目录数据清理**：雷柏移除 195 条设备级 `brand` / `caps`（历史证据留在 `hardware/reference/rapoo-catalog.md` §6.1）；北通 110 条、迈从 2 条 `devices[].note` 迁到顶层 `deviceNotes`，`transports[].note` 不动。

## 2026-11-18

- **北通 P2 协议数据化**：鲲鹏 `0x15` 与宙斯 `0x04` 的偏移/掩码/五档表/充电/链路全部搬进 `betop.protocols.json`，`BetopCodec` 删除；通用 schema 新增 `percent.map`、`link.table`、`requirePercent`、`chargeWhenMissing` 与动态查询模板。目录扩到 110 条 / 86 个 `VID:PID`（24 low4 + 26 nocharge、9 个宙斯 PID、26 个 20DD），能力声明不变。见 `hardware/reference/betop-catalog.md` §10。
- **北通产品图补全**：从 BetopGame 2.6.2 的 `handle_kp*`、`t6pro_*`、`t9*` 抽 21 款 / 34 色缩略图，脚本 `scripts/import-betop-images.py`；`5125/5127/5145/5146/5074` 型号留空，继续回退几何图标。见 `project/device-images.md` §7.7。

## 2026-11-16

- **北通 P1 品牌目录与身份**：新增 `betop-catalog.json`（33 条 PID）与 `specs/betop.protocols.json`，接入现有 `ProtocolEngine`；身份归一只认目录显式 `group`（当前仅 5158/5159 → `betop:kunpeng20`），显示名目录优先、歧义 PID 由产品串分流。协议解析、轮询与离线策略未改；T9、鲲鹏20 2.4G/有线是唯一已验电量项，见 `hardware/reference/betop-catalog.md`。
- **罗技充电状态码拆成两套（CR-164）**：`0x1004` 与 `0x1000` 是两套枚举，此前共用一张表——`0x1004` 的 4（充电故障）被报成"充电中"，`0x1000` 的 5/6/7（无效电池/过热/错误）被报成"放电中"。改为 `TryParseUnifiedBattery` / `TryParseBatteryStatus` 两个解码器，未知码一律 Unknown。
- **去掉 `0x1004` func 0 电量回退（CR-164）**：func 0 是 GetCapabilities，func 1 超时一次就会锁到档位数上并长期报错值（注释自己记过 15% 误读）。只用 func 1，`UnifiedWorkingFunc` 状态随之删除。
- **feature 下标不再一次超时就存死（CR-165）**：解析回 0 先留空、下轮再试，连续 3 次才认定不支持（`HidppFeatureProbe`）。此前一次超时即永久禁用该电量路径，直到接收器重插。
- **罗技设备名读不到（G304 显示「罗技设备 1」）**：`0x0005` 的 func 1 是**按块**回正文，旧实现一帧取一个字符、还把字符数上限写成 32；G 系自报长营销名（G304 = 37 字符）整条被丢弃，列表只剩占位名、详情页无型号无图。改为按 16 字符分块读、上限放到 64（仅防坏字节），拼完拒不可见字符。37 次往返降到 3 次。见 `hardware/logitech.md` §1.2。
- **32 字节扩展集合不再抢会话**：C53F 同时暴露 7/20/32 字节三个 HID++ 集合，`ShouldSkipInterface` 只分短/长，20 与 32 都被认领成独立会话，而 32 字节那条零回包，每分钟重开一次句柄白等三次超时。改为 `PreferLong` 下扩展集合只在没有 20 字节同伴时才认领（C548 无此集合，此前未暴露）。
- **G304/G305 产品图补长名变体**：`DeviceImageCatalog` 是整串归一化精确比较，`G304` 匹配不到 `g304lightspeedwirelessgamingmouse`。其余 G 型号仍待真机核对（CR-160）。
- **雷柏插线双行已修（CR-150）**：同一只鼠标的有线/无线两条枚举按「目录型号 + 序列号」归一到同一 ID，同轮 `SkipPathsForThisPass` 优先保留有线；目录 172 条配对记录补 `wired`，加载期校验每组恰一条，黑名单也改用同一把 ID 钥匙。VT2S Air MAX V2 真机同 SN 已验证，其余配对组待真机复看。
- **雷柏全系 DPI/档位/回报率遥测**：`[2]`/`[3..6]`/`[11]` 从 `0x1412` 的设备级 override 提到 `status-report7` 协议本体，`lm20rt` / `vt-ch584` 一并继承；能力声明仍按设备三态，只有 VT3 / VT2S 有真机证据。DPI 上限放到 60000，未知回报率码不冒充有值。
- **雷柏产品图全量**：新增 `scripts/import-rapoo-images.py`，从官方 AHUB 2.0 主包按 `productId` 取 `assetsDir/colors`，下载 96 款 / 296 个配色的缩略图（11.1MB）。Ace 68 Turbo 官方缩略图 404、V700diy-75 LRV 无配色，均跳过；底座/OHID/telink-3228c 不产生设备条目不导。

## 2026-11-13

- **罗技办公线产品图全量**：新增 `scripts/import-logitech-images.py`，读本机 Options+ 的 `devices.json` 与 `depots/*/logioptionsplus/thumbnails`，按 `displayName` 归一化分组，生成 151 款 / 151 张缩略图（原始 22.1MB，300px 重采样后 6.7MB）。每型号只取一张官方主图，不做配色切换——罗技的 `derivatives` 只有 `ext1/ext2` 编号，且混了 for Mac/for Business SKU 与重复引用。`productIds` 写设备 WPID 并排除接收器 PID（C548 是所有 Bolt 设备共用的传输通道）。
- **修改名设备离线后丢产品图**：`DeviceCustomization` 加 `OriginalName`，改名时记下协议原名，`RestoreOfflineTombstones` 优先用它作 `Name`。在线设备本来就没事（详情页用 `Manager.Find` 的原始实例匹配，改名只写设置），只有墓碑从历史库取名字时才会拿到改名后的值，而墓碑不带 `Usb`/`Reported` 身份。顺带修列表改名时新建 `DeviceCustomization` 会把详情页选过的 `ImageKey` 清掉。
- **G 系列产品图补上（OpenMouse 图床）**：新增 `scripts/import-openmouse-images.py`，从 `img.openmouse.app` 取 16 个 G / PRO 型号（G502 / G502 X / G502 X Plus / G703 / G903 / G PRO / G PRO 2 / G203 / G303 / G305 / G309 / G402 / G403 / PRO X SUPERLIGHT / PRO X2·X3 SUPERSTRIKE），裁掉透明边距后统一 300 长边，共 0.63MB。`displayNames` 是从它的名字正则反推的，需真机核对 G 系列 `0x0005` 自报名后补变体；图不在其仓库内、不在 AGPL 范围，版权处理同其它产品图。
- **G 系列未覆盖**：Options+ 只管办公线（180 条里 0 条 G/PRO），G HUB 安装器是自研封装、payload 加密，7-Zip 解不出资源；开源侧 OpenLogi 只有动作图标。要做得先装一次 G HUB 再读它的 resources，见 `reviews/BACKLOG.md`。

## 2026-11-12

- **详情页 Hero 接入本地产品图**：新增 `DeviceImageCatalog` 读取 `device-images/<品牌>/<型号>/manifest.json`，按显示名或「自报型号 + VID/PID」匹配，不按设备 ID；无图/清单损坏回退 `DeviceIconFactory`。只改详情页，列表/托盘/贴片/小组件不动，格式见 `project/device-images.md`。
- **迈从 G87 图片包**：从 MCHOSE HUB 的 `webIndexList.colorList` 与官方 CDN 整理 11 个配色的缩略图/整机图，最初放在本机数据目录；随后缩略图改为项目资源（见下条）。新增清单匹配、路径越界与配色覆盖单测。
- **产品图配色可覆盖**：官方 HUB 只用 `checkIndex` 记录用户选择（本机默认 0 = 白），不从设备读颜色；因此详情页 Hero 悬停时显示调整按钮，选中的配色按设备 ID 存 `ImageKey`，详情页优先用户选择。新增配色覆盖与设置序列化单测。
- **迈从键盘产品图铺全量**：新增 `scripts/import-mchose-images.py`，从官方 `cardList.json` 按型号/PID 分组下载缩略图，生成 30 款 / 159 个配色；加上原有 G87 V1，共 31 款 / 170 个缩略图（压缩后约 4.5MB）。缩略图作为项目 `Assets/device-images` 随包分发，整机图可选写本机数据目录。
- **产品图接入手册**：`docs/project/device-images.md` 扩成完整流程（官方源、解包、分组、manifest、压缩、校验、已知坑），并新增 `scripts/check-device-images.py` 校验文件缺失与显示名冲突。未来接新品牌照此执行，不再从零设计。

## 2026-11-11

- **设备列表收窄为摘要**：删掉 DPI/档位/回报率那行与「协议 · 状态 · 剩余时间 · 更新于」那行，行高 98→58（800×600 一屏从 5 台变 8 台），这两类信息移交详情页；`DeviceRowModel` 随之删 7 个属性与 `ApplyMetrics`，`Update` 不再要 `remainingTime`。`PointerTelemetryFormatter` / `GetRemainingTimeEstimate` / `ChargeSuffix` **没有删**——贴片悬停提示、桌面小组件与详情页还在用。
- **新增设备详情页（M4-4）**：Hero（设备牌 + 22 号设备名 + 电量环 + 状态行）加性能 / 连接 / 身份三卡；列表单击整卡或右键「查看详情」进入，`Esc` / 「← 设备电量」返回。离线仍展示最后已知值并逐项标注时刻，为此新增 `PointerTelemetryFormatter.DetailMetrics`（列表口径 `Metrics` 不动）。新增 `Controls/BatteryRing`（ArcSegment 自绘，不用 ProgressRing）、`DeviceIconFactory.Hero`（独立名义框，避免 34px 下描边过粗）、`Models/DeviceKindInfo`。身份卡没有「品牌」——`DeviceStatus` 无此字段，协议串里才带品牌名，按前缀截取等于猜，改用「协议 + 设备 ID」。
- **修详情页缓存复用残留**：页面 `NavigationCacheMode=Required`，`ApplyMetrics` 用「指标指纹」跳过重建，而空指标列表的指纹是空串、正好等于 `OnNavigatedTo` 复位后的值，于是新设备没有指标时提前返回，上一台设备（雷柏）的 DPI/回报率单元格留在屏幕上（用户发现：迈从还没连上却显示着雷柏的 DPI）。改为空列表走显式分支 `ResetMetrics()`（清子元素 + 收起卡片），换设备时先清空再重绑。
- **C548 真机验证**：`0xB5/0x03`、`0x51`、`0x61` 均无回包，确认设备不提供该寄存器读；容量走目录 6 槽，连接仍 `Inferred(Wireless24G)`，DPI=1000、回报率 Unknown。证据与原始响应见 `hardware/logitech.md` §1.1。
- **设备列表离线徽标**：离线改用 `DeviceConnectionInfo.Badge`（最后 X / 离线）并统一灰色，不再把历史链路显示成当前连接；新增 2 条展示测试。
- **修 BACKLOG 表格渲染断裂**：`CR-124` 起有四条记录前面各夹了一个空行，空行会终止 Markdown 表格，导致后 4 段没有表头、在页面上渲染成普通段落；「重构候选」表则是表头加到 4 列、**分隔行还留在 3 列**，列数以分隔行为准，最后一列被吞掉（两处均由用户发现）。删掉 4 处空行、补上分隔行后，主表恢复为一个连续块。同一轮给 `check-doc-links.py` 加表格完整性检查（被空行截断的残段、分隔行列数、数据行列数），扫出 `review-standard.md` 的 R 清单被一段 R2 例外引用块截断，已把那 8 行引用块搬到表格之后。检查跳过围栏代码块、并认 `\|` 转义，否则 `|| a.includes()` 与单元格内的管道会误报。
- **文档目录整理**：`docs/hardware/` 43 份平铺拆成 `brands/`(23) / `devices/`(13) / `reference/`(3)，规则层 4 份留在本层。判据是「文件名 = 品牌名 → `brands/`」而不是「型号数 ≥ 2」，这样品牌出第二个型号时只加章节、不搬文件。新增 `hardware/README.md` 承载放哪判据，`protocols.md` 品牌表补 4 份漏项（ilovbee / inzone-h9 / langtu / mojhon），`docs/README.md` 硬件段从 20 行清单改成指向三个子目录——原清单只列了 20/43 份，手写索引已经漂移。全库 706 处路径引用（含 141 处 C# 注释、152 处 hardware 内部相对链接、13 处脚本）用脚本机械改写，新增 `scripts/check-doc-links.py` 兜住「Markdown 坏链不报错」。
- **补两份文档**：`docs/dev/ui-style.md` 把视觉规则从 `UiPalette.cs` 类头和口头约定里捞出来（颜色只表达电量状态、四档状态色与阈值、图标形状承载身份、字号与卡片）；`docs/user/user-guide.md` 是逐页逐开关的使用说明，此前 README 只覆盖了功能概览。`AGENTS.md` 加 §0「先读什么」，`docs/reviews/BACKLOG.md` 加优先级列（P0/P1/P2，按影响面不按工作量，首轮评估待维护者确认）。
- **顺带修掉 4 处既有文档错误**：`atk.md §3`（VIA 实际在 §7）、`mojhon.md §2.1`（型号目录实际在 §4.1）两处代码注释锚点失效；两份归档报告指向 `docs/reviews/` 的路径没跟着归档更新；README 写「主窗口第 5 项设备诊断」，实际导航里是第 4 项。
- **槽位容量改读接收器自报值**：`0xB5/0x03`（RECEIVER_INFO）参数区 `[6]` 是配对槽位容量，`ProbeSlotCount` 每开一次句柄读一次，成功就覆盖目录 `maxSlots`、失败或越界（只收 `1..6`）才退回目录。起因是目录把 Nano / LightSpeed 多半登记成 1 槽，若真实接收器有更多槽位，靠目录就永远扫不到；目录是静态表、自报值是固件事实，判据同 Solaar `extract_max_devices` 与 OpenLogi `get_receiver_info`。只对目录登记过的接收器 PID 探（设备本体 PID 对 `0xFF` 读 `0xB5` 只会白等超时）。解析额外校验 `resp[2]` 是子寄存器回显，偏移不符时宁可读不到。测试 +6（解析 1 条、门控 C17~C19）。**局限**：`PreferShort` 的 Unifying / Nano 走短报文句柄、凑不出 9 字节响应，这两族实际仍以目录值为准；要改得换到长同伴接口上发，代价大于收益。
- **连接推断放开到全 2.4G 族**：`LogitechConnectionPolicy` 不再只认 Bolt——Unifying / LightSpeed / Nano 与 Bolt 走同一套判据（非 Direct + 目录族属 2.4G 体系 + 槽位在该族目录 `MaxSlots` 内），满足即 `Inferred(Wireless24G)`。理由是这几族的证据完全同源：判据只有"目录族 + 槽位范围"两项，族本身不参与证据强度；原先"要真机确认配对布局才能开"把 `0xB5` 配对寄存器（设备类型 / WPID）误当成了链路前提，而这段代码从来没读过它。27MHz 与 Unknown 族仍排除——前者不在 2.4GHz 频段、`ConnectionKind` 无对应值，后者目录没定性。门控测试扩到 16 条（新增"越界不借别族容量"、"各族都不升级为 `DeviceReported`"）。仍缺 Unifying / LightSpeed / Nano 的真机槽位枚举，见 CR-156。
- **接收器身份全量开放**：`LogitechReceiverIdentityPolicy` 不再只放行 Bolt——目录里带 `familyDisplay` 的接收器族（Unifying / LIGHTSPEED / Nano / Legacy27Mhz）都填体系名与图标，未收录 PID 与 Direct 路径仍为 null。身份是"这颗 PID 属于哪一族"的目录事实、不是链路结论，`LogitechConnectionPolicy` 是另一个独立策略、各自读目录（其门控同一天一并放开，见上条）。原判定「只有 C548 才配显示体系」把身份与链路混成了一件事。
- **罗技连接推断边界收紧（M4-3B-2B2-R）**：`LogitechConnectionPolicy` 改收 `HidppCatalog.FindReceiver` 的目录记录，只有 Bolt（当前仅 C548）+ 目录记录内有效槽位才 `Inferred(Wireless24G)`；Unifying / LIGHTSPEED / Nano / Legacy27Mhz / 未知族 / 未收录 PID / PID 缺失一律 Unknown，未知 PID 不再借默认 6 槽当证据。Direct 路径不推断 Wired。门控测试重写为 14 条（含不覆盖 `DeviceReported` 回归）。
- **设备列表显示接收器体系**：`ReceiverIdentity` 增加 `DisplayName` / `IconKey`（均来自目录 `familyDisplay` / `familyIcon`），设备列表在链路徽标右侧显示「Bolt」这类体系标签与对应图标，ToolTip 补「2.4G（Bolt）」。展示层只读目录给的展示名与语义 key、不做品牌映射——新体系只改 JSON；罗技插件代码里的 `"bolt"` 字面量随之收进目录。图标只用通用几何（信号弧 / 闪电 / 多设备），当时未做厂商标志，见下条。迈从通道暂无体系名（与「2.4G」重复），故不显示。
- **接收器图标改用官方 path**：`bolt` / `unifying` 不再手绘近似，直接复用 OpenLogi（MIT / Apache-2.0）`action-icons/` 的 path 原文，工厂内加一个只支持 M/L/H/V/C/Z 的私有解析器（WinUI 没有 WPF 的 `Geometry.Parse`）。2026-11-11 用户明确授权推翻「不复刻厂商商标」的旧决定（`architecture.md` 连接章节已改写），范围限于设备列表的小尺寸体系标签。实测官方 Unifying 的星形镂空在 11px 会塌成「方块 + 白十字」，图标边长 11→14 才立得住。`nano` / `lightning` / `multi` / `wireless` 仍为自绘几何。

## 2026-11-10

- **迈从键盘显示真实链路**：`41E4:2001` 是 G87 的 dongle（`mchose.md` §1），登记进目录 `transports` 后，认领到它即把链路推断为 2.4G，来源记 `Inferred`——主机读的是接收器通道，有线数据不会经过 dongle。键盘本体 PID 未登记，插线场景仍显示未知。`ConnectionOfProbe` 改为返回遥测值，来源由插件自报（探测帧 `DeviceReported` / 结构推断 `Inferred`），基类不再一律当成设备上报。
- **连接遥测的 Unknown 加固（M4-3B-1R）**：`TelemetryValue.HasValue` 只校验"有没有来源"，所以 `Reported(Unknown)` 也算有效，合并时能压掉已知链路。连接专用合并与徽标判据统一改成"Unknown 值不算链路"（`DeviceStatusMerger.MergeConnection`、`DeviceConnectionInfo.IsKnown`），`HasConnectionChanged` 同样忽略它。现有写入点（`SetConnection` / `SeedConnection` / 两个蓝牙 watcher）本来就有守卫，这次是堵住模型层可被误用的口子，未改通用 `TelemetryValue.Merge`，Battery / Pointer 行为不变。测试 +7（`M13`~`M15`、`C16`、`D8`、认领落地两条）。
- **罗技 C548 ReceiverIdentity（M4-3B-2B1）**：`AddDevice` 只在非 Direct、目录 Family 为 Bolt 时填 `ReceiverIdentity(null, "bolt")`；当前目录只有 C548 为 Bolt，C52B/C532 等其它接收器保持 null。`Connection`、DirectDevice、认领/去重与配对读取均未改；新增纯策略与身份回归测试 9 例。
- **罗技接收器槽位连接推断（M4-3B-2B2）**：`AddDevice` 只在非 Direct、Ping 成功且槽位在 `1..MaxSlots` 时填 `Inferred(Wireless24G)`；Direct `0xFF`、空槽和越界槽位保持 Unknown。接收器存在不等于设备当前连接，Slot Ping 不升级成 `DeviceReported`。
- **罗技 DPI / 回报率只读接入（M4-3B-2C）**：`0x2201`（不支持时退回 `0x2202`）读 DPI、`0x8060`（退回 `0x8061`）读回报率，2 分钟一次，来源记 `DeviceReported`；读不到就留空，不按型号补默认值。C548 + MX Master 3S 真机读回 1000 DPI；回报率两个 feature 都不应答，故仍为未知。新增纯解析测试 15 例。

## 2026-11-09

- **设备身份快照（M4-2，补记）**：`DeviceStatus` 增加 `Usb` / `Reported` / `Receiver` 三个可选身份，分别表达"被认领的 HID 接口""协议自报的本体""接收器或传输通道"。三者都是 `readonly record struct`，`Clone` 按值复制，`DeviceStatusMerger` 按"空值不清洗"合并（轮询应答与离线墓碑都不带身份）；合并时先判身份再补子字段，VID+PID 变了就整体替换，不继承旧序列号 / 型号。填充边界：基类在认领构造处统一填 `Usb`（34 个子类零改动），迈从额外用 0x0900 自报身份填 `Reported`、用目录 `transports` 的 role 填 `Receiver`，罗技在 `AddDevice` 里补 `Usb`（会话型插件走不到基类路径）；罗技的 `Receiver` 仍为空，`HidppCatalog.Family()` 未接入。身份不参与认领、去重、设备 ID 与历史，也不进 `HasChanged`。
- **连接方式改成带来源与时刻的遥测（M4-3B-1）**：`DeviceStatus.Connection` 从裸枚举改为 `TelemetryValue<ConnectionKind>`，来源复用 `TelemetrySource`，新增 `MergePreferTrusted` 按证据强度合并（设备上报压过推断、反向不覆盖、无值不清洗）；`ConnectionKind` 补 `Bluetooth`，BLE 与经典蓝牙两个 watcher 直接声明链路，不再依赖来源兜底。见 `project/architecture.md` §6。
- **修徽标把接入栈当链路**：删掉 `BadgeLabel` 的 `Hid24G + Unknown → 2.4G` 回落（M4-3A 审计 P1/P3），改由新的 `DeviceConnectionInfo` 统一出文案与取色档——只有 BLE / 经典蓝牙 / 本机允许按来源兜底，未知单独一档用中性灰、不再借 2.4G 紫；离线设备显示"离线 · 最后已知：X"或"离线 · 未知"。设备列表、桌面小组件、删除确认框三处共用同一出口。
- **测试**：新增 `DeviceConnectionInfoTests`（7 例）与合并优先级 / 来源升级不触发变化 / Clone 保留遥测 / 离线保留最后已知用例，`DeviceSourceInfoTests.S4` 改为钉"来源不再冒充连接方式"；全量 1821 通过 / 1 跳过。
- **迈从 0x4D 取证准备修正（M2-4C-P1）**：两个 rate index **不一致时不发布**（语义未确认，不顶替也不清旧值，判定集中在 `MchoseRatePolicy`）；`0x0002`/`0x0003` 从"试一次就永久放弃"改为**最多 3 轮**重试，两项都成功才收工；DPI 在 `dpiHasY==1` 时补读 Y 轴（Y 失败不影响 X）；三条取证日志升到 Info 并带原始帧。仍无真机样本，DPI / Rate 能力保持 `Unverified`。见 `hardware/mchose.md` §3.4.1、§3.4.2。
- **M2-4 归档**：DPI / 回报率只读遥测阶段收尾，官方审计、代码实现、自动化测试三项完成，真机验证与能力开放转 M2-5。归档状态表见 `hardware/mchose.md` §3.9。

## 2026-11-08

- **迈从 0x4D 协议合并（M2-2）**：`qhw` 与 `mouse-k7` 原本是两套并行实现，帧构造、校验范围、应答定位各写一遍，且 QHW 那套的 `0x0904` 命令与 `flags=0x03` + 求和校验都是错的（设备只回显、不执行）。合并为唯一执行器 `Mchose0x4DCodec`，协议名统一 `mchose-0x4d`，删掉 `MchoseK7Codec` 及其测试；分类器 `MouseK7` 改名 `Mouse0x4D`，并为目录登记的通用 dongle（`0x1014/0x1016/0x101C/0x101D`）加「厂商页 + 双向 64 字节」的宽松判据，`0x1018` 仍只认精确指纹。见 `hardware/mchose.md` §2、§3。
- **迈从 `0x0900` 自报身份**：`payload[0..3]` 是配对**本体**的 VID/PID（不是 dongle 的），新增 `MchoseDeviceIdentity` 把 USB 身份与协议身份分开存，只用于显示名、**不参与认领**——dongle PID 被多款共用，不能反推型号。真机样本自报 `0x4026`（A5 V3 Ultra+），与当时记录的 K7 V2 Ultra+ 不符，型号身份仍未闭环（`hardware/mchose.md` §3.8）。
- **迈从 0x4D 接入连接方式与统一充电状态（M2-3）**：`0x0900` 的 `payload[10]` 一直是"解析后丢弃"，现在映射到 `ConnectionKind`（`1` 有线 / `2` 2.4G，其余 `Unknown`——官方只给了这两档语义）；`payload[11]` 的充电码表从插件搬进 `Mchose0x4DCodec`，与连接映射同处一个纯函数层，单测可直接钉住。连接方式**只刷徽标**：`Unknown` 不覆盖已知值、不参与在线判定、也不触发重新认领（认领只看 VID/PID 与接口描述符）。见 `hardware/mchose.md` §3.3。
- **能力声明补两项、只给有真机证据的通道**：`DeviceCapability` 增加 `ConnectionRead` / `ChargingRead`（原六项表达不了这两件事），`mchose-catalog.json` 的 `transports[]` 支持 `capabilities`；只有 `3837:1018` 声明三项 `supported`，四颗未验证的共用 dongle 与四条本体 PID 一律不声明——不从协议族外推。见 `dev/protocol-json.md` §2.1。
- **补测试**：`Mchose0x4DTelemetryTests`（连接/充电映射、未知值不落确定态、三字段索引隔离、能力声明与目录一致）+ `ConnectionTelemetryTests`（连接变化不碰在线状态/电量、失败轮询不重置遥测、不触发重新认领）。
- **迈从 0x4D 解析 DPI 档位事件与 `0x0003` 配置读取（M2-4B1）**：`TryParseStatusEvent` 原先要求 payload ≥13 字节，纯档位事件（3 字节）会被整条丢掉；改为**按实际带的字段判长度**，并把档位事件落到 `PointerTelemetry.DpiLevel`（存协议原值，不 +1）。新增 `TryParseDpi` / `TryGetActiveDpi`：`ActiveDpi = dpiX[usbDpiIndex]` 只在"读的配置档确实是活动档"时成立，而活动档来源（`0x0600` 的 `payload[6]`）只有 B 级证据，所以**不发布任何 DPI 值**，插件只在认领后读一次 profile 0 留样本。能力声明未改（仍无真机）。见 `hardware/mchose.md` §3.4.1、`hardware/mchose-dpi-report-rate-audit.md`。
- **迈从 0x4D 接入回报率只读遥测（M2-4B2）**：`0x0002` 只回 index（`[1]` 高半字节 USB / `[2]` 高半字节 2.4G），Hz 靠官方两张表换算，表与槽位进了 `mchose-catalog.json` 的 `rateTables` / `rateProfiles`（按"型号 + USB 枚举 PID"选槽，本体直连用槽 0）。发布 `ReportRateSettingHz` 并标 `Inferred`；`ReportRateMeasuredHz` 不填；型号不明 / 槽位缺失 / index 越界一律保持 Unknown，不默认 125Hz。见 `hardware/mchose.md` §3.4.2。

## 2026-11-07

- **设备卡片展示 DPI / 档位 / 回报率（PR-D）**：模型与解析在 PR-A/PR-B 就绪，界面此前一处都没展示。新增 `PointerTelemetryFormatter`（Core 纯函数）产出分段与单行文案，设备页只多一个 TextBlock；`DeviceStatus.Capabilities` 在认领落地时由插件写入，用来区分"能读但还没读到（未获取）"与"不支持（该字段不出现）"。离线与过期一律不渲染，实测回报率带 `≈` 与来源标记。见 `project/pointer-telemetry.md` §8。
- **指标行配色**：标签按类别上色（DPI 青绿 / 档位 琥珀 / 回报率 靛蓝，色值进 `UiPalette`），数值保持主题前景色；未获取的项整段灰显。三个色相避开来源徽标与电量状态色，免得卡片上三套颜色互相干扰。
- **修设备卡片刷新时整行闪一下**：`RefreshCore` 原来在内容指纹变化时执行 `_rows[i] = fresh[i]`，那是 `ObservableCollection` 的 Replace 通知，`ListView` 会回收容器、重建整行；而指纹里带着 `更新于 HH:mm:ss`，等于每次轮询全表重建。行模型改成可变 + `INotifyPropertyChanged` 原地更新，`x:Bind` 显式 `Mode=OneWay`，集合只在设备增删 / 换位时变动。见 `dev/runtime-pitfalls.md` §25。
- **修"在线设备百分比显示成灰色"**：原地更新用"旧值 == 新值就 return"省通知，而 `PercentBrush` 的字段默认值 `null` 恰好是正常态的合法值，首帧被判成"没变化"，刷子停在构造函数那个灰色——只有充电或低于 20% 才会自愈。改用透明色当哨兵。见 `dev/runtime-pitfalls.md` §25 规则 5。
- **小组件与任务栏贴片也展示指针遥测（PR-E）**：小组件在电量条下加第三行（有指标的行高 62 DIP，窗口高度改为按设备累加）；贴片横向塞不下（单格会从 60px 涨到 120px），只加进悬停提示。小组件顺带按内容指纹跳过无谓重建——心跳每 30 秒补推一次，原来每次都清空重建整棵元素树；缩放比例因此也进了指纹，并单独监听 `XamlRoot.Changed`，否则拖到不同 DPI 的屏幕后窗口尺寸不再修正。见 `project/pointer-telemetry.md` §8.1。
- **修 Capability 查询的设备匹配边界（PR-C1）**：`ProtocolEngine.CapabilityOf` 原本只按 VID/PID 取目录条目，同一只鼠标的鼠标集合、底座集合都会拿到 `supported`。现在判据与认领同源——先过设备 `interface` 指纹，接口不符 / `implementation: none` / 未收录一律 `unverified`，`data` 与 `code` 两种实现的正常行为不变。见 `dev/protocol-json.md` §2.1。

## 2026-11-04

- **新增设备能力声明（PR-C）**：`DeviceCapability` 六项 × `CapabilityState` 三态，声明挂在**设备目录**的 `capabilities` 上而不是协议上——同一套 `status-report7` 被 77 个型号（146 个 PID）共用，放协议层会让 VT3 的验证结果漏给同族。`CapabilitySet` 不可变、未声明一律 `unverified`、非法枚举值直接抛；加载期对未知能力名 / 非法状态 / 非法类型报错（带 `VID:PID` 与 `capabilities.<字段>`），不静默。查询入口 `ProtocolEngine.CapabilityOf` 是纯配置查询，不开句柄、不发帧、不动解析状态。见 `dev/protocol-json.md` §2.1。
- **只迁移有真机证据的三条设备记录**：VT3 `0x1412` 声明三项读取能力，VT2S Air MAX V2 两个 PID 声明 `batteryRead`；写能力一条没写（本应用没有写入实现）。旧 `caps` 全部保留、不自动映射——`dpi` 分不出 `dpiRead`/`dpiLevelRead`，`[]` 是"没验证"不是"不支持"。见 `hardware/rapoo-catalog.md` §6。
- **修 PR-C 审查两项（修复批次 A）**：VT3 `0x1412` 的 `rateRead` 由 `supported` 降为 `unverified`——`[11]` 只有单点观测，没验证过"改回报率设置后 `[11]` 随之变化"，`[17]` 的 sensor 模式只印证帧偏移对齐、不是回报率的直接证据；升回 `supported` 需先做这项对照实验（`hardware/rapoo.md` §1.1）。`ProtocolSpecLoader` 改为拒收协议对象（含嵌套层级）里的 `capabilities`：`ProtocolDto` 没有该字段、未知字段默认被忽略，写错层就是"加载成功但声明丢失"，现在加载期报错并指明必须写进设备条目；其余未知字段的忽略策略不变，设备条目的 `capabilities` 照常加载（`dev/protocol-json.md` §2.1）。
- **补 CR-148（批次 A 补充修复）**：`capabilities` 写进设备 `override` 原本会被静默丢弃——它先深合并进协议对象，再在 `ProtocolDto` 反序列化时丢掉。现在 `ReadDevices` 在合并前拒绝，报错带 `VID:PID` 与完整字段路径（含嵌套对象与数组元素），`map` / `mapValue` 的取值表不参与扫描。调查结论：拒绝逻辑确实被绕过，但能力到不了最终对象（`ProtocolSpec` 无该成员），危害是"声明静默丢失"而非注入；现有 7 条 `passive.fields` override 与设备顶层 `capabilities` 零影响。见 `dev/protocol-json.md` §2.1。
- **迈从通用 2.4G dongle（`0x3837:0x3033`，G87 V2 / G75 V2 / K87S / K99 V3 共用）打通电量**：这颗 dongle 不认 QHW `0x4D`（本机三条 65 字节通道全静默），官方 web 驱动走的是 **CZ 分块读**——`55 05 00 [off+size] size offLo offHi` 读 64 字节状态块的 `0..0x37` 段，应答 `AA 05 …` 的数据段从下标 9 起。协议写成 JSON 规格 `cz-block`（`specs/mchose.protocols.json`），协议名进 `MchosePlugin` 的探测/轮询/已知协议三处分派；电量与充电同在 `[0x20]`（bit7 充电、bit0..6 百分比）；规格只声明这两个位域，**不写 `fullAt`**——满电改由 `MchoseSpecs.ResolveFull` 在插件层按官方口径补判（100% 且设备不再报充电才是 Full，充电中不覆盖）。本机真机验证 90% / 98% / 100% 与充电三态，见 `hardware/mchose.md` §2.4。
- **协议 JSON 补位域 `mask`**：`percent` / `charge` 支持 `mask`（1..255，缺省整字节），用于"电量与标志位同处一字节"的设备；`mask: 0` 加载期直接拒。文档 `docs/dev/protocol-json.md` §3.0。
- **两条已证伪的路写进文档别再试**：QHW `0x4D`（`0x0904`）在本机全静默；官方 `audio.mc` 的单帧电量命令（`0xAA` 帧头 + `subCmd 11`）被 CZ 通道的真 NAK 拒掉（`00 AB AA … cserr`）。

## 2026-11-01

- **协议数据化：新增解释器，雷柏 12 套协议全部搬进 JSON**。`Plugins/Protocol/` 提供规格加载（`extends` 继承 + 设备级 `override` 深合并 + 加载期校验）、帧读取与查询执行；`RapooPlugin` 只留认领与转交，删掉 `RapooCodec`/`RapooFamily`/`RapooFamilies` 等 7 个文件（约 500 行）。**判断与状态仍留代码**：充电去抖、链路位→离线候选、握手与会话都在解释器或插件里。以后加机型改 1 行 JSON、加形态固定的协议改约 20 行 JSON。真机帧用例（R1–R26，含 VT3 断链帧与有线帧）全部改走解释器并通过。
- **新增 `docs/dev/protocol-json.md` 与 `AGENTS.md` §10 红线**：帧偏移、VID/PID、充电码映射、协议名只允许出现在规格与 JSON 里；只有"新的判断/状态逻辑"才写 `codeFamily`。
- **删掉迈从 `IsCandidate` 的 7 行品牌排除**（罗技/雷柏/北通/英菲克/HECATE/AULA）：分类器本身是正向 VID 白名单，这些行与白名单等价、纯冗余，删后行为零变化，同时解开对本插件对 6 个别家命名空间的依赖。
- **修 CR-145：同名双插件让认领互斥失效**。`DeviceClaimRegistry` 原来用插件名当 owner，`MchosePlugin` 与 `MchoseA5Plugin` 都叫 `"Mchose"` → 一个认领后另一个的 `IsClaimedBy` 也返回 true、`Release` 会互删。owner 改成 `ClaimOwner(Id, PluginName)`：Id 做互斥、PluginName 查设置开关；A5 覆写 `ClaimId = "Mchose#A5"`。A5 接收器 `3837:100C` 同时进目录，主插件按**身份**让路（新增 `MchoseInterfaceKind.MouseA5`），不再靠接口形态猜。
- **迈从 Gmouse / V9 / X9 也迁进解释器**：帧模板、应答窗口、重试次数进 `specs/mchose.protocols.json`，删掉 `QueryGmouse`/`QueryHeadsetV9`/`QueryHeadsetX9` 与对应 Try/Poll 共 9 个方法；三个 codec 改成**薄壳**（只留 `IsSupportedInterface` + 转发解释器），因此既有 35 条 codec 断言一条没删，现在钉的是 JSON 偏移。
- **修迈从的进程级静态状态**：`KnownProtocolByPath` / `KnownModelByPath` / `_seq` 从 `static` 改实例，`AttachAsync` 每轮清理已不在的路径（空扫描当枚举失败、不动缓存），`Detach` 全部清空。`"qhw-push"` 不再进设备协议名——协议名统一记 `qhw`，"只拿到被动推送"另记在 `_pushOnly`，UI 副标题不会再显示内部标记。

- **雷柏补齐 5 个协议族，覆盖 98/109 台（全部零写入）**：官方主包里每套族都有 `handleReport`，电量全来自被动上报——**不需要为键盘写查询帧**。新增 `telink-8273`（MT 系列，`0xBB`）、`gcome-ap`（`FA FB 07`）、`telink-keyboard`（含 V700diy 变体）、`ch585m` 四个族，并把 `LM20RT`/`VT_CH584` 并进 `status-report7`（三者帧布局逐字节相同，只差 report ID 7/7/8）。认领改成**目录优先 + 形态兜底**：收录过的设备只试它那一个族，底座在第一步就被挡掉。**除 VT3 外的族全部只有合成帧单测，无真机**，边界写在 `hardware/rapoo-catalog.md` §8。
- **雷柏插件改为「目录 + 协议族注册表」**：`rapoo-catalog.json` 接进内嵌资源，新增 `RapooDeviceCatalog` 与 `RapooFamily`/`RapooFamilies`，`RapooPlugin` 从 211 行降到只管认领与派发。显示名改由目录给官方型号（"雷柏 VT3"，不再是"雷柏 Rapoo Mouse"），图标按协议族给（`ResolveKind` 从 `Unknown` 变成 `Mouse`）。**行为零变化**：认领判据、探测窗口、充电去抖、离线两条腿全部原样搬进 `StatusReport7Family`，单测 64 项全过。以后加机型只改 JSON、加协议族只加一个类。见 `hardware/rapoo-catalog.md` §2.1。

- **雷柏心跳字段全部校准（纯文档 + 真机验证）**：官方 AHUB 2.0 的 `mC()` 解析器给出了 19 字节 `0x07` 的完整字段名，在 VT3（`24AE:1412`）上逐字节核对通过——DPI 档位与数值随 DPI 键变化（3200/6400/26000，顶档 = 官方声明上限）、`[13..14]` 报的是**本体** PID `0x4612`、`[11]` 是 Hz 值不是索引。此前只用了电量与充电位两个字节，现在 `[9]`~`[17]` 也都有出处了。见 `hardware/rapoo.md` §1、§1.1。
- **雷柏设备目录（纯数据，插件一行未改）**：逆向官方 Web 驱动主包，拿到 **109 台设备 / 195 个 VID:PID / 12 套协议族**（`VT_nrf54L` 一家占 77 台），补上了此前"不在官方表内"的 `1412`=VT3、`1B13/4B13`=VT2S Air MAX V2。落成 `Plugins/Rapoo/rapoo-catalog.json`，与迈从目录同构（多 `brand`/`kind`/`caps`/`pairedPid`），**未加进 csproj、没有加载器**。`caps` 只填真机验证过的三条，其余留空。见 `hardware/rapoo-catalog.md`。

- **狼蛛 F99（非 Pro，型号码 `0x00A4`）**：采集包显示它与 F99 Pro 共用 `3554:FA09` 和同一套 `0x13` 帧，只有会话 ACK 型号不同；`AulaPlugin` 的型号判断从单值改成集合、多认一个 `0x00A4`，编解码零改动。显示名仍是「AULA F99 Pro」——基类不动就拿不到型号码。见 `hardware/aula.md` §1.2。
- **新品牌 ilovbee（b98 键盘，`258A:01BB`）**：零写入被动插件，只听接收器推的 20 字节 `0x13` 帧；校验和（前 19 字节 8 位和）15 帧全中，关机帧判离线而不是 0%。充电位是插入瞬间的事件位、拔线无对应帧，故充电态一律 `Unknown`。默认开启。见 `hardware/ilovbee.md`、issue #68。
- **修罗技栈溢出（issue #55，唯一进程级崩溃）**：HID++ 通知不再在等包循环里同步回调——改为入队、出锁后派发，重入只入队（`HidppNotificationQueue`，200ms 时间预算 + 256 条上限）；通知里的未知槽位只登记 `PendingDiscover`，交监听线程补发现；写失败停写 30 秒。顺带修掉 `TryDiscoverSlot` 抹空槽冷却导致通知路径绕过 5 分钟负缓存。见 `hardware/logitech.md` §3。
- **罗技设备类型改用 `0x0005` func 2 的营销类型**（此前只认配对寄存器，触控板/轨迹球会被报成键盘鼠标）：判定顺序改为 营销类型 → 配对寄存器 → 按名猜；`0x0005` 的下标与名字读取共用一次 GetFeature。见 `hardware/logitech.md` §1。
- **修「设备重新上线后电量卡在旧值 5 分钟」（CR-124）**：离线期间电量可以大幅变化，但过滤器的基准还停在离线前 → 13%→73% 被判异常、要持续 5 分钟才采信。改为「离线→在线」那一拍用 `Reseed` 重建基准（无效值仍挡住，占位帧不会成为基准）。属基类行为，全部插件受益。
- **修「便携版数据落在 C 盘」（issue #81 / CR-121）**：`AppPaths` 增加便携版一档——Velopack 便携包解压根目录带 `.portable` 标记，命中就把 `settings.json` / `history.db` / `logs` 放在 `<root>\data`，不迁移旧数据（便携版就是干净一份）；解压到只读位置则退回用户目录。见 `dev/build.md` §3.1。

- **任务栏贴片加位置锁定**：拖动入口是常驻轮询全局左键，判据只有「光标在矩形内 + 左键按下」，单击手抖就把位置改掉并落盘。新增「锁定位置」（贴片右键菜单勾选项 + 设置页开关，默认关）；拖动加系统拖动阈值（`SM_CXDRAG`/`SM_CYDRAG`，默认 4px），锁定时停掉 20Hz 轮询表。见 `dev/runtime-pitfalls.md` §16.5.2。

- **迈从认领改为「目录驱动」**：新增内嵌 `mchose-catalog.json`（官方 cardList / Vb 逆向，62 条本体 VID/PID → 型号 + 协议族），分类器先查目录、未命中才回落接口形态判定，判据里不再出现具体 PID——迈从出新键鼠只要落在已知 6 套协议里就免适配。同时**修 QHW 通道不可达**：`Probe` 的 `MouseV2` 分支原先无条件 `return`，`0x3033` 这类 QHW dongle 永远走不到 `TryQhw`（单测里就把它判成了 `MouseV2`），现改为先试 QHW、握手失败立即返回不拖慢 E2。显示名多一路来源（目录 model）。全部静态验证，CZ 族真机未测。见 `hardware/mchose-catalog.md`。
- **补迈从设备全景与 QHW 鼠标规格（纯文档，无代码改动）**：逆向 M HUB WEB 前端与配置中心，得到 97 条设备记录（键盘 BY 18 / CZ 30、鼠标 23、耳机 26）、鼠标 DPI（`0x0003`）与回报率（`0x0002`）命令及三张索引映射表；同时修正三处认知（`0x4762` 是 4K dongle 不是 Realtek、`0x19F5` 是 Ace 60 贴牌 VID、K7 Ultra 是 `0x1001` 而 `0x1018` 是 K7 V2 Ultra+）。全部静态分析，本机无对应真机。见 `hardware/mchose-catalog.md`。

## 2026-10-31

- **修北通 T9「手柄没开机也报 13% 在线 + 弹低电量」**：关机空帧（`byte[1]=0x00` + `byte23=0x10`）被当成 13% 采信；判据改为两条件同时成立，避免误伤真实 13%。见 `hardware/betop.md` §1.4.2。
- **修「手柄开机只显示 20%、随后又离线」**：① 上电瞬态 `0x18`（20%，只存在 29~218 ms）加 500 ms 稳定判定；② 基类 `RequestOffline` 记发出时刻，早于最新读数的请求作废；③ 读数异常 WARN 改 30 秒节流。见 `hardware/betop.md` §1.4.3、`code-flow.md` §4.2。
- **发现未修**：离线期间读数过滤器基准不重置（开机 73% 被旧基准挡 5 分钟），属基类行为，登记 CR-124。
- **英菲克 IN9 重启后首轮必挂**：官方驱动 2026-10-31 抓包显示它每次启动都从序号 `01` 重来，遇到重复值立刻改发 `02`。插件据此把首值从 `2` 改回 `1`，并在读到全 0 时隔 500 ms 换号重写一次（单轮最多 2 条），不再只重读。见 `hardware/inphic.md` §2.2。
- **英菲克 IN9 插充电器显示 100%**：抓包确认 `[19]=0x01` 才是充电中，此时 `[18]` 固定 100% 不可信、`[21]` 仍报放电；充电判据改以 `[19]` 为主，充电时只报状态、不上报数值。见 `hardware/inphic.md` §2.2 §2.3。
- **ATK A9 Ultra Max 2.0（`373B:11FE`）**：只登记 PID——帧与 `11D9`/`1303` 同构、四条实测帧校验全通过，编解码零改动；本体 PID 未采到，插线时会多一条记录（CR-177 同类）。见 `hardware/atk.md` §10。
- **狼途 T98 键盘（`1A2C:8FFF`）**：新增 `LangtuT98Plugin`，零写入只听 `0xFF02` 状态帧，插拔瞬间的 `0xFF` 哨兵丢弃；`[7]` 已证伪不是充电位，故一律不推断充电状态。默认开，见 `hardware/langtu.md`。

## 2026-10-30

- **修英菲克 IN9 刷新帧只对第一条生效**：抓包确认 `0x0C` SET_REPORT 的 `[4]` 是**递增序号**（官方 `01`→`02`→`03`）而非固定命令字，设备只在它变化时查询一次，重复值被当重复请求丢掉，于是固定 `02` 之后整轮全 0。`BuildRefreshPayload` 改为接收序号，插件每次写帧前 +1（1..255 循环、跳过 0）。见 `hardware/inphic.md` §2.2。

## 2026-10-29

- **英菲克 IN9 适配（#40 只取其一）**：新增 `InphicIn9Plugin`（`248A:5B2F`，`GetFeature(0x0C)` 取 `[18]` 电量、`[21]` 标志，充电按 `248A:5B2E` 是否在位判）。它与 ZHEN 共用「英菲克」开关但**独立成类**——ZHEN 零写入且要进 15 秒发现节拍，IN9 要先发一条官方驱动同款刷新帧才读得到新值；共用行里有会写帧的设备，故该开关改**默认关**（老 `settings.json` 已存的值不受影响）。见 `hardware/inphic.md` §2。

## 2026-10-28

- **合并 #72：墨将烈风2 GALE2 与 ATK A9 Air 大师版+**：新增 `MojhonPlugin`（`E2B7:122C`，`A5 04 04` 取电量 + 充电标志，会写帧、默认关）；ATK 只补 GEM 8K 接收器 `0x1278` / 本体 `0x1293` 与 `a9air` 配对组，编解码零改动。协议与未定论项见 `hardware/mojhon.md`、`hardware/atk.md` §2.2。
- **墨将的设备 ID 还是路径哈希**：有线与 2.4G 是两条路径、各占一条记录，ATK 的固定组 ID（`DeviceGroups`）没搬过来；跨模式 3~4 pp 差异的成因也缺一次"拔线回到 2.4G"的对照采样。三条都登记为 CR-116 ~ CR-118，不阻塞本轮（`hardware/mojhon.md` §7.4）。

## 2026-10-27

- **VXE R1 Nearlink 适配**：登记接收器 `373B:10C9` 与本体 `10C7` 共用 `r1nk` 组（同一设备 ID 与名称），插线时由本体接管；两端 `FF02` 上都有 20B 干扰集合，故都走严格 17/17 判据。去重复用 #72 的通用 `SkipPathsForThisPass`（本 PR 不另写覆写），并把它加固成"只摘**可认领**的本体"——否则本体只露出干扰接口时会把接收器一起摘掉、整只鼠标一条读数都不出。贡献者真机验无线与插线充电，见 `hardware/atk.md` §9。
- **华硕耳机接入（#75）**：`AsusPlugin` 新增 ROG 棱镜2 / Delta II（`0B05:1AFA`）——64 字节 `0xCC` 报告、group `0x12`，`0x07` 读电量、`0x08` 读充电位，并入现有「华硕」品牌开关，`ResolveKind` 把耳机显示成耳机图标。协议取自 MIT 许可的 pelta-control 并逐字节复核，作者真机 89%~99%。见 `hardware/asus-rog.md` §5。
- **华硕耳机补上充电位（每轮 2 帧）**：POWER 帧剔除电量字节后充电与未充电两种状态完全相同（`05 14 01 00 00 00`），无法推断充电，故每轮加发一条 `12 08`。两条是**先后等应答**而非同时发，单轮最坏 2 帧且不重试（低于迈从键盘的 3 帧），在 `safety.md` §3 规则 4 登记耳机例外。充电帧无应答时沿用上次值、**不计入熔断**——电量帧是唯一失联判据，否则充电位丢了会把设备误判离线。
- **修雷柏有线模式的充电图标闪烁**：VT2S Air Max 插线时充电图标每 3 秒闪一次。根因是 `[18].bit7` 描述的是 **2.4G RF 链路**，而有线模式没有 RF 链路、bit7 恒为 0（实测帧 `[18]=0x00`）；旧实现只判 bit7 → 每 3 秒恒判断链 → 6 秒后标离线 → 下一帧到达又判上线，离线/在线无限循环。现在用 `[1]` 低 4 位（本就写着连接方式：`0`=2.4G、`2`=有线）限定 bit7 的适用范围，**只有 2.4G 模式才作断链判据**。见 `hardware/rapoo.md` §4.1。
- **修雷柏鼠标显示成「Rapoo keyboard」**：雷柏鼠标是复合 HID 设备，电量帧所在的厂商集合 `MI_01/FF00:0002` 挂在**键盘集合**上（产品串 `Rapoo keyboard`），而 `MI_00`（产品串 `Rapoo Mouse`）是纯 Windows 鼠标输入、无报文。现在同 `VID:PID` 下若有**标准鼠标集合（usage 0001:0002）**的兄弟接口就按鼠标命名；`Kind` 改声明 `Unknown`，图标交给 UI 按名字猜（同迈从）。见 `hardware/rapoo.md` §4.2。
- **同一只鼠标的有线/无线是两个 PID**：实测 `24AE:4B13`（有线）与 `24AE:1B13`（无线）序列号相同（`2603-54LM20`），是同一物理设备的两种枚举，插件对两者都认领。P5 Plus 充电底座是 `24AE:4827`（自身不提供 19 字节电量帧，不被认领）。见 `hardware/rapoo.md` §4.3、§5.3。
- **修雷柏放到底座那一瞬间充电图标连闪 3 次**：设备在状态切换瞬间会**密集连发**过渡帧（间隔 0.24~1 秒，远短于 3 秒心跳），`[7]` 充电标志在 0/1/2 之间跳（底座涓流检测）。两条修法：满电（100%）一律判「充满」不看标志；充电状态需**连续两帧**都是 0x02 才判充电（`RapooCodec.ResolveCharging`）。实测修复后「被动更新」+0 次（修复前 +3 次）。见 `hardware/rapoo.md` §5.2。
- **修雷柏断链帧不进日志**：`Log.InfoOnChange` 的 key 是 `link|flag|percent`，**不含 RF 字节**，于是断链帧（bit7 由 1 变 0）只触发了离线候选却查不到记录，排查断链问题抓瞎。key 补上 RF 字节。
- **雷柏多状态实测（8 个物理状态全过）**：有线 / 2.4G 接收器 / 接收器插 P5 Plus 底座 / 鼠标放底座充电 / 底座充电但接收器不插 / 鼠标关机 / 鼠标休眠 / 拔掉接收器 —— 判定全部正确，**零误报**。实测还修正了一条旧记录：**休眠时设备主动发 bit7=0 断链帧（6 秒判离线），关机时收不到（走 90.1 秒静默兜底）**。见 `hardware/rapoo.md` §5。
- **ATK F1 Ultimate 2.0 整只鼠标不被认领（1.3.0 回归）**：`0x11D9`/`0x11E4` 没登记进接收器白名单，于是掉进「其余 PID 视为有线本体」那条分支，又因为自己也在 `_receiversInPlace` 里被兜底判成「接收器还在位」，`IsCandidate` 恒 false——设备列表里整只消失，日志里连失败都不留一条。补登这两个接收器 PID，兜底判据改为排除自身。见 `atk.md` §8。
- **插着充电线时鼠标不再重复显示**：`0x11E4` 是 F1 Ultimate 2.0 的**本体**（插线充电时枚举，产品名 `ATK F1 ULTIMATE 2.0`），不是另一只鼠标；上一条把它当接收器登记后，dongle 与本体各认领一条、ID 不同 → 设备页出现 `(#2)`。现在 `0x11D9/0x11E4` 归到同一个 `f1ult` 组，ID 统一为 `atk:atk-f1ult`；本体仍可独立认领（插线时 dongle 读不到电量，若让它让位会整只鼠标消失）。见 `atk.md` §4.3。
- **设备睡醒后电量不再卡住**：鼠标静置休眠再唤醒，之前最长要等 4 分半才刷新——退避档位被"每睡一次"顶高（30s→…→240s），而熔断期内一帧都不发；CR-53 的 bypass 通道只跑在被动监听线程上，ATK 这类纯查询型插件根本没有那条线程。新增独立的**半开探活**通道（`BreakerProbeInterval`，默认关闭）：熔断期内按间隔发一帧核实，**失败不记账、不升档**，成功即解除熔断。ATK 覆写 30 秒并接入 15 秒发现节拍，唤醒后 15~30 秒内就能读到新电量。见 `dev/runtime-pitfalls.md` §23。

- **半开探活加固（#80 收口）**：闸门从「发现节拍的两个 flag」改成插件覆写 `BreakerProbeInterval` 的 opt-in（`HasHalfOpenProbe`），免得只写一半的插件静默空转；补 §23.1「哪些品牌该开、间隔定多少」——**各厂商对"睡着的设备被戳一帧"容忍度不同，必须实测，建议 30 秒起步**；两处超配额注释压回 2 行。见 `runtime-pitfalls.md` §23.1、BACKLOG CR-108 / 109 / 111。

## 2026-10-26

- **修 1.3.0 的组合识别失效（CR-112）**：`HidDeviceScanner` 构造 `HidDeviceInfo` 时从不调 `HidD_GetSerialNumberString`，`SerialNumber` 恒为空串 → `VgnDevicePairing.SameSerial` 恒 false → 同一只鼠标插线充电时列表出现两行。修法是扫描器补一次 SN 读取，另加源码级断言把这条链路钉住。**VGN 配对由此首次真正生效**，属行为变更，需真机验 F2 / F1 V5 插线场景（`dev/runtime-pitfalls.md` §24）。
- **离线条目不再重复占一行**：同一台设备拔出后，旧的离线条目与新的在线条目曾各占一行；新增 `DeviceDisplayDeduplicator` 在展示层按设备归并，不动历史库。
- **拔插接收器后句柄失效自动重开**：设备重枚举导致句柄失效时，`BatteryPluginBase` 现在会重开句柄，不再干等下一轮探活。
- **贴片「选择显示设备」**：可指定任务栏贴片只显示哪几台设备，按**显示名**匹配（不用设备 ID——ID 由路径哈希而来，插线/换口会变），一个都不勾则显示全部在线设备。

- **ATK 双连接（接收器没拔就插线）改留本体**：实测切到有线后无线电就停，接收器那条 0/3 应答、只有本体回 85% 充电位 `0x01`；旧逻辑"接收器在位就不认领本体"于是一条读数都不出。改成按型号组配对（`DeviceGroups` 内联字典）、已登记分组一律可认领；双连接时由 `SkipPathsForThisPass` 按组摘掉接收器（判定用本体 PID 集合），本体独占同一个设备 ID。**不能交给基类 `ExistingPathOfSameDevice` 去重**——它保留先认领的那条，而接收器开机就在位、永远比插线才出现的本体先到，实测会导致"能读的被丢掉、不能读的留着"并显示离线（`hardware/atk.md` §4.4）。顺带发现 `HidDeviceScanner` 不填 `SerialNumber`，VGN 那套按 SN 配对的 `SkipPathsForThisPass` 实际从未生效，已记 CR-112。见 `hardware/atk.md` §3.3 / §4。

- **ATK A9 Air 大师版+ 接入（GEM 8K 接收器 `0x1278` / 有线本体 `0x1293`）**：新一代机型换了接收器 PID 与产品名（`Wireless mouse 8k dongle-L`），老插件把它当"未知 PID 的插线本体"、又判定有接收器在位，于是一条读数都不出。实测协议与老机型一字不差（同一条 `08 04 …49`、17 字节应答、`[6]` 电量 / `[7]` 充电位 / `[8..9]` 电压），故只加一个接收器 PID + 一行配对组，编解码零改动；两条真实帧补成单测 A9 / A10。见 `hardware/atk.md` §2.2。另记两条实测：①睡着时 3/3 无应答，空发 18 次也唤不醒，晃动鼠标后才 14/14 应答（查询不会叫醒设备，与 §3 休眠结论一致）；②**充电读数虚高约 15 pp**——有线 95% / 4276 mV ↔ 拔线 80% / 4213 mV，电压仅差 63 mV，真实容量贴近 80%，插拔瞬间会跳变；属固件电压法电量计行为（官方 HUB 读数完全相同），codec 不做修正（CR-113）。

- **修贴片"多一个并重叠"**：显示配置切换时任务栏句柄与 DPI 连抖，`Reconcile` 每抖一拍就"拆旧建新"（日志里 250ms 内连开两次窗口），漏掉销毁的那个没人驱动、冻在屏幕上。改成「屏幕 / 任务栏句柄 / DPI 连续 2 拍一致才重建、任务栏矩形变化不重建」，另加三道防线：建窗后清扫同进程残留窗口、构造前先收掉上一实例、`Dispose` 把窗口销毁移进 `finally` 并检查 `DestroyWindow` 返回值。根因未在复现时抓死（四条缺口全堵 + 自愈），见 `dev/runtime-pitfalls.md` §16.12、CR-107；数窗口用 `scripts/check-taskbar-pill.py`。

## 2026-10-25

（以下 4 条来自外部贡献分支，随 PR 提交）

- **任务栏贴片：竖向任务栏竖排布局**：竖向任务栏（左右停靠 40~50px 竖条）上横向胶囊会被子窗口裁剪只露出一条。新增 `RenderVertical` 竖排布局（图标居中在上、百分比居中在下，宽度=任务栏厚度-两侧留白，高度=格数×单格高，含 +N 溢出格），贴片完全装进任务栏条内；命中测试 `HitTestV` 与悬停提示框矩形按轴自适应，尺寸按轴分配（横向=厚度决定高、竖向=厚度决定宽）。`TaskbarLayout` 新增 `HitTestV` 纯函数与单测。真机（48px 左停靠条）验证。
- **新增乌龟海岸 Stealth 600X Gen 3（600 MAX）插件（`10F5:2275`，RACE 查询型默认关闭）**：全仓库第一个"无中断交互"设备——接收器控制接口（0xFF13，62B，出 ID 6 / 入 ID 7）没有中断输出端点、应答不经过中断管道（Swarm II 全程对话期间 ReadFile 零帧），读写必须走控制传输。为此 HID 层新增 `WriteOutputViaControl`（SET_REPORT）/`ReadInputViaControl`（GET_REPORT，注意无新数据时回显上一份报告需去重）。协议是 RACE-over-HID：62 字节报告承载 ASCII JSON，SGSI 读 general state，键 `240`=电量、`250`=充电（Neap 项目交叉验证 + 本机实测 92%）；**计数器 0 被静默丢弃**（FB 00 00 无应答、FB 00 01 立即应答），从 1 递增。帧布局与键位见 `hardware/turtlebeach.md`，摸协议的采样手法在 §6。
- **新增瓦尔基里 VK99 插件（`05AC:024F`，零写入默认开启）**：接收器在键盘醒着时每 15 秒自发推送与 GANSS 电量响应同构的 33 字节帧（头 `20 01 00`、`[4]`=电量、尾字节=前 32 字节求和），解析直接复用 `GanssCodec.TryParse`；入睡后完全静默（实测 5 分钟零帧），故探测窗口 22 秒（周期 1.5 倍）+ 15 秒发现节拍，`Silence=0` 不按沉默判离线（睡眠是键盘常态，电量仍有效）。全部结论来自本机被动嗅探，未向设备写过任何字节。见 `hardware/valkyrie.md`。真机补充（12-19）：扩展坞场景下官方驱动不运行则键盘入睡后停更——驱动靠周期查询保活，唤醒帧待抓包，确认前保持零写入。
- **`05AC:024F` 家族按产品名分流**：VK99 与 GANSS 的五条接口判据逐条一致且实测同落 mi_03，GANSS 按字母序先认领会顶掉 VK99。`GanssCodec.IsSupportedInterface` 加 `!LooksLikeValkyrie` 排除（名字含 `VK99/VALKYRIE` 不再归 GANSS），Valkyrie 侧产品名**必备**（缺失宁可认领失败），双向互斥有回归用例。

- **北通新批次 dongle 判据（CR-106）**：候选改为「北通 VID `20BC`/`20DD` × 电量页 `0xFF00`/`0x00FF`」，判据收进 `BetopCodec.IsVendorInterface` 并配单测；#60 留下的「`0x0003` 页也算广播页」宽松口子收掉（标准 VR 页不再误命中），厂商页仍直接查询、不白等 3 秒纯听。迈从的北通排除名单补 `20DD`。真机日志里 `20DD:5128/5130` 只回 `02 CD 09 0A 08 08 …`，header 不在命令表里，电量格式仍未知，见 `betop.md` §1.8.4。

- **北通官方软件先观测、不让位**：列表闪的真正来源是 dongle 自己的 USB 身份在 `20DD:5130`（底座）与 `20BC:5130`（XInput）之间几秒内反复切换，我们的「移除 → 重认领」只是下游回声，让位止不住它。官方软件是否参与尚无证据（§1.6 本来就记着可共存），故 `BetopOfficialAppGuard` 本轮只按状态变化记日志、不拦认领，因果确认后再接三行 `return`。见 `betop.md` §1.9。

- **鲲鹏20 三通道接入 + 一个设备位（PID_5159 dongle / PID_5158 有线本体）**：有线 COL01 与 dongle 广播同构但静默，须 `02 15` 查询才回帧（真机 78% 充电中）。杂项页统一「先纯听、听不到再查询兜底」；`BetopDeviceIdentity` 把两个 PID 归一 `betop:kunpeng20`，切连接方式不掉行、显示名定死「北通 鲲鹏20」。蓝牙模式固件无电量通道，不识别。缺点（同型号并行混淆、旧曲线断档、拔一侧假离线）见 `betop.md` §1.8.2。

- **北通鲲鹏20 2.4G 接收器电量接入（PID_5159/BTP-KP20D）**：该接收器把电量广播放在杂项 usage page（实测 `usage_page=0x00FF`/`usage=0x0003`）上每秒自推 `02 15` 状态帧，而 `IsCandidate` 只认厂商页 `0xFF00`，设备整体收不到。放宽匹配认杂项页，广播通道探测/轮询走纯读窗口（零写入）；T9/有线查询路径未动。真机 39% 与北通智控一致。见 `betop.md` §1.8。

- **修设备列表页崩溃（关插件后点刷新必崩）**：`DeviceRowModel` 存的是**画好的图标元素**，关插件删掉一行后其余行索引前移，复用行把同一个 `UIElement` 带进第二个 `ContentPresenter` → `ArgumentException` → `0xc000027b` 直接退出。现在模型只存 `IconKind` / `IconColor`，图标交给模板里的 `Controls/DeviceIconPresenter` 按值现画，每个容器各持一个。顺带给 `Refresh()` 补了异常隔离（记日志、不逸出），UI 更新失败不再带走进程。根因与排查手法见 `dev/runtime-pitfalls.md` §22。

- **新增「忽略设备」（issue #52）**：右键菜单可忽略任意设备，**在线也能用**——直连电源的设备永远在线，原来的「删除」只对离线开放，等于没有入口。忽略只过滤显示与历史写入：设备页、托盘、贴片、小组件都不再出现它，也不再写采样、不提醒低电量；插件照常轮询，所以底部「已忽略 N 台设备」点一下「恢复」就立刻回到列表。与「删除」「永久移除」的分工见 `code-flow.md` §5.2。

- **收口 #44**：`handoff.md` §2 补 HERO 68 Air 与 AKG N9 Hybrid 两行设备表、§1 删掉 PR 过程话，`contributions.md` 去掉「待合入」，`protocols.md` 品牌索引补两行。

- **合并 #48**：接入 ATK 无线鼠标（F1 Pro Max / F1 V3 ULTIMATE+，3 个接收器 PID + 2 个本体 PID）与 HyperX Cloud Flight 2 耳机。ATK 走 `FF02` 口 17 字节主动查询、默认关，响应须过运行时校验和才采信；HyperX 只听 `FF90` 推送、零写入、默认开。设备 ID 按实测配对表归一，接收器与本体共一条、两只鼠标互不合并。见 `hardware/atk.md`、`hardware/hyperx-cf2.md`。

- **合并 #58**：接入华硕 ROG Strix Scope II 96 Wireless（Omni `0B05:1ACE`）与雷蛇 BlackShark V2 Pro 2023（`1532:0555`）、Viper V3 Pro SE（`1532:00DF`）。三台的判据各不相同：华硕要按物理接收器分组核实通道 2 配对型号才查询，雷蛇耳机每轮进出会话一条查询、`finally` 释放，SE 只开**零访问权限的 Feature 句柄**。为此基类加了 `FeatureOnly` / `MinValidPercent` 两个钩子、`HidDeviceInfo` 加了 `OpenFeature()`，`MinValidPercent` 默认值与原行为一致，其它品牌不受影响。两个开关默认关。见 `hardware/asus-rog.md`、`razer-headset.md`、`razer-viper-se.md`。

- **合并 #47**：HECATE G5M Pro 改主动查询（`04 00 00 1A`），电量不再依赖 HECATE Connect，离线改按连续 3 次查询无应答判（GANSS 同款）。**行为变更**：`Hecate` 开关默认由开改为关，老用户需在设置页手动打开；不进 15 秒发现档。收口时保留了 #49 的 `hecate.md` §2（PR 原本会整段删掉 D3FB 接收器协议，已顺延为 §3），并去掉 `WritesEnabled` 硬编码，回到「插件开关即写入授权」。见 `hardware/hecate.md` §3。

- **合并 #53**：接入凌豹 M5PRO Max（`3151:402D`，feature 通道 `00 f7 00…`，命令取自官方驱动运行时抓包）与迈从 G75 Pro（`3554:FA09`）。G75 与 AULA F99 Pro 同 VID/PID、同接口指纹，改为按会话 ACK 的型号密码分流：迈从只认密码命中型号表的接收器，AULA 见到迈从型号主动让位。两个插件都默认关（会写帧）。见 `hardware/lingbao.md`、`mchose.md` §5。

- **合并 #29**：凌豹 K98（`3554:FA09`，`0x13` 会话/推送）并进同一凌豹插件，一个插件同时管 M5PRO Max 鼠标与 K98 键盘（`ResolveKind` 按协议给图标）。`3554:FA09` 因此变成三方共用，AULA 改为只认型号码 `0x0158`，K98 认 `0x0212`，迈从仍认密码表；AULA 不再把 K98 显示成 F99 Pro。见 `hardware/lingbao.md` §2、`aula.md` §1.1。
- **合并 #34（只摘 VGN 与狼蛛 F108）**：接入 VGN 蜻蜓 F1 V5 Turbo+（kc2 配置帧 `0x06`，电量在 `payload[19]`）与 F2 大师+（y2 `BatteryLevel` 查询，`3554:FB56`）；插线后接收器与本体两条接口同时在场，按序列号只留带充电位那条（基类新增 `SkipPathsForThisPass` 钩子）。狼蛛 F108 Pro 与 GANSS GS3104T-Pro 在 HID 层完全同指纹，不另开插件，改为按产品名分品牌、共用一个开关。**未纳入**：K7（已由 #33 合入）、安装位置向导与 MSI、`publish-github.ps1`、展示层去重、贴片设备筛选、`tools/battcheck`。见 `hardware/vgn.md`、`ganss.md` §7。
- **合并 #31（按品牌归并）**：狼蛛 G9 耳机（被动 `AB 47 4D 86` 状态帧）与 L9 Ultra 鼠标（`0x81` 查询）不再各占一行设置开关——L9 并进 `AulaPlugin`，G9 保留独立类但 `Name` 同为 `Aula`；设置页改为按 `Name` 去重，一个品牌只出一行（`AGENTS.md` §9）。VGN V98 Pro（`320F:5088`，`0x1A` 查询）并进 `VgnPlugin`，与蜻蜓共用一行。**未纳入**：PR 自带的三个型号级开关键（`AulaG9` / `AulaL9` / `Vgn` 各自独立）与把协议正文写进 `protocols.md` 的做法。插件级策略无法按型号分化的限制记 CR-102。见 `hardware/aula.md` §3 §4、`vgn.md` §3。
- **合并 #28（只摘设备适配）**：ATK 补上键盘链路——A98 Pro（`373B:1152`）走标准 VIA 之上的 `02 96 24` 自定义通道，与鼠标 op 帧共用 `Atk` 开关、按 usage page 分流（`0xFF60` vs `0xFF02`）；顺带补 F1 Ultimate 2.0 两个 PID（`11D9`/`11E4`）的型号名。迈从补 X9 耳机（`3837:6045`，与 V9 Pro 同帧结构但 VID 与键鼠同号段，分类器排在鼠标分支之前）。**未纳入**：PR 对 `atk.md` 的整篇重写（会删掉 #48 的实测细节，改为在其后追加 §7）、对 `AtkCodec`/`AtkPlugin` 的平行实现（保留 main 的配对组模型，只并入 VIA 与 PID 表）、以及一批陈旧基线的回退。见 `hardware/atk.md` §7、`mchose-x9.md`。
- **摘取 #20（只摘设备适配）**：补上迈从 A5 V2 Ultra（`3837:100C`，反码 Feature `0x11`——发全 `0xFF` 首字节改 `0xF9`、等通知后再按 21 字节读回，回包 `[11]` 电量 / `[12]` 充电位）与雷蛇 Kraken V4 耳机（`1532:056C`，64 字节 `0x02` 报告，`0x21` 电量 / `0x2A` 充电两条命令每轮交替发一条）。两者都做成**独立插件类但共用品牌开关**（`Name` 同为 `Mchose` / `Razer`），设置页按 Name 去重后各一行。顺带给 `HidDeviceHandle` 的 `GetFeature` / `SetFeature` 加了可选 `reportLength`（同一 collection 里混着长短不同的 report，按最大长度读会错位）与 `out error` 重载。**未纳入**：GitHub CI（`.github/workflows/ci.yml`，用户暂不上 CI）、`publish-github.ps1`、`AppVisibilityPolicy`、`PluginReconnectTests` 与配套的基类钩子（`BuildDeviceId` / `ResolveProbeCooldown` / `NeedsReprobe`），以及 175 个陈旧基线回退文件。见 `mchose.md` §6、`razer-kraken.md`。
- **摘取 #20 的重连回归**：补 `PluginReconnectTests`（11 项，全部不碰硬件——基类新增 `OpenDevice` 钩子后可以用假句柄注入）。为让它跑通，基类做了四处改动：① `AttachAsync` 先释放"本轮扫描里已不在"的接口（同轮重连时旧条目必须先下线），空扫描仍视为枚举失败不动；② 设备 ID 走新的 `BuildDeviceId(info)`，同一物理身份挂在两条路径上时后来的只释放句柄与认领，同轮重连则只报新快照；③ 新增 `RequestReprobe(dev)` + `NeedsReprobe`，插件发现物理身份变了可以让下一轮重探；④ `_devices` / `_probeFailedAt` / `DeviceClaimRegistry` 的键改为大小写不敏感（Windows 会把同一路径报成 `HID#A` / `hid#a`）。顺带新增 `ResolveProbeCooldown(info)`（按型号给探测冷却）。见 `code-flow.md` §2.3。
- **摘取 #20 的最后一台设备：Haute42 Adapter 4DS**（品牌 Haute42，国产格斗外设，**不是索尼**）。这个适配器插上后把自己枚举成 DualSense（`054C:0CE6`），只能靠固件特征报告 `0xF8` 的 `Haute42 ` 前缀认出来，所以判据里**显式排除蓝牙路径**——蓝牙那条归 `DualSensePlugin`，两边互补不抢接口。零写入，只读三个 feature：`0xF8` 认领、`0xFA` 芯片 ID 当设备 ID（换 USB 口不重复建条目）、`0xF9` 电量/充电。顺带给基类加了 `BuildDeviceId(HidDeviceHandle)` 重载（读芯片 ID 需要句柄）。见 `hardware/haute42.md`。

## 2026-10-24

- **采集支持「手动发帧」（唯一写入路径）**：会话型通道（迈从 `0x13` 等）要主机先发帧才回，纯被动只能看到应答、看不到请求，写不出适配器。现在开始前勾「允许向设备发送」，该会话才以读写方式打开句柄（`OpenReadWrite`），运行态出现「手动发帧」卡片；每次发送有二次确认，帧写进 `records.jsonl`（`layer=hid-api-output`、`status=sent`），记录列表用 `→` + 「发出」标方向。长度与 report ID 先按 caps 校验。**不勾选时句柄仍只有 `GENERIC_READ`，从权限层面写不了。** 顺带修 `FailedRecords` 原来按「总数-收到」算、会把主机发出的帧算成失败。
- **结果卡直接点出「整场没变」**：报告里写了不够——用户采完先看结果卡，不一定翻报告，容易把配置通道的恒定值当设备行为交出去。现在停止时结果卡多一行红字（`注意：xxx（47 帧）整场完全一致…`），InfoBar 也从 Success 降为 Warning。措辞收进 `CaptureAnalysis.StaticGroupText`，报告/摘要/界面共用一份。
- **不同协议通道上色**：实时记录左侧 3px 色条 + 类型文字同色，同一「记录类型 + report ID」始终同色（按出现顺序取图表那套调色板，每会话重置）。多通道混采时不用逐行读 `report 0x07` 才知道是哪路。
- **实时记录按步骤分段 + 自动跟随最新**：进入新的一步（或打自定义标记）时插一条分割行，用户能对上「这批报文是哪一步采的」；新报文进来自动滚到最新，不用手动拖。没做「最新排最上面」——倒序会让分割行只能落在它那一块下方，反而分不清。
- **选接口即自动预检，空闲态改两栏**：预检只读枚举时已有的 caps、不碰设备，没有理由让用户再点一次——选中接口直接出结果，按钮降级成「重新预检」（拔插后重读用）；「选择接口」与「预检」合成一张卡，左接口右预检（<900px 上下堆叠，与运行态同一阈值），卡片编号 1/2/4 随之变 1/2/3。
- **采集时告诉用户在等什么**：记录卡顶部按已采秒数分档给动作（0–5 秒「正在等第一帧」/ 5–15 秒「动一下设备」/ ≥15 秒「可能不自发推送，换有输入通道的接口」），收到数据后显示「已收到 N 条 · 首帧在 X.X 秒」。之前用户进来一两秒没报文就以为设备没协议、直接退掉。
- **报告/摘要直说「这条通道整场没变」**：用户采了雷柏 `Col06`（feature 0x08），43 帧全是 `02 00…`，报告只写「不同内容 1、重复率 98%」，他读不出「这条通道是死的」。现在同一分组 ≥5 帧且只有 1 种内容时，报告直接写「没有任何变化，可能不是状态通道（配置/握手通道常见）」，摘要也加一条；选接口时的「仅 Feature 通道」补上「多为配置通道，可能没有状态数据」。
- **设备分组改用系统 ContainerId**：原来按 `VID/PID + MI_xx` 分组，同一个 dongle 的 MI_00/MI_01/MI_02 会变成三行同名设备（用户就在这上面选错到 513 字节大缓冲通道，采了 0 条）。现在读 `DEVPKEY_Device_ContainerId`，雷柏 `24AE:1412` 实测 12 个接口归一台、推荐落到 19 字节的 `Col09`；读不到属性退回 `VID/PID`。分组键算在纯函数 `DeviceGroupKey` 里，能单测；同型号两只 dongle 靠容器分开。产品名/厂商名改为在**整组**里取第一个非空的（打不开的接口读不到字符串描述符，取第一个会让整组标题退成 `VID_xxxx&PID_xxxx`），打不开的接口在列表里沉底。
- **修 report ID 0 被当成有效 ID**：caps 里的 0 表示「该接口不使用 report ID」，原来会进 `inputReportIds`，导致采集把报文首字节当 ID、按首字节把同一路报文拆成多个分组。现在过滤掉，`fields[].reportId` 也写 null。
- **新增「设备诊断」页（USB/HID 采集）**：为未适配设备采证据——选目标接口 → 能力预检 → 只读采集 → 出离线 `report.html` 与 `vigilwatt-capture.zip`。采集句柄只申请 `GENERIC_READ`，不写设备、不枚举 report ID，Feature 读取默认关且只能选 caps 里存在的 ID。设计与限制见 `capture.md`。
- **采集引擎与适配器解耦**：`Core/Capture/` 只依赖 `ICaptureSource`，`Hid/` 是唯一碰 `hid.dll` 的一层，其余全部零 Win32/WinRT，因此 62 项单测能直接链真源文件跑（无适配器建会话、不自动切换方式、读失败不伪造、停止幂等、ZIP 路径穿越等）。
- **实测校正**：Rapoo 电量走 **input** report `0x07`、MCHOSE 走 `0x13` 会话通道，只有 Cherry/Ajazz/Eweadn/罗技走 feature——同一台 dongle 上不同 collection 的通道类型完全不同，所以采集必须两种都支持。原始 HID 报告描述符用户态确实拿不到（三条路实测失败），预检里如实标「不可用」。
- **设备诊断页改按「设备 → 接口」两级选**：原先 30 个 HID collection 平铺，用户分不清哪台是刚插上的设备（第一次采集就选错到 513 字节的大缓冲通道，6 秒 0 条）。现在按物理设备聚合、标出 `未适配` / `已适配（插件名）`，接口一行写清「有没有输入通道」；已适配设备直接推荐插件认领的那个接口。新增任务选择：未知设备调查（找新协议）/ 已支持设备诊断（排查读数，只列插件在认领的）。顺带修了嵌套滚动——内层 ListView 不再吃滚轮。
- **采集改成按步骤引导**：原来只有一个空白「标记」输入框，用户不知道该怎么制造状态变化。现在是 5 步清单（操作设备 → 连接充电器 → 断开充电器 → 关闭设备 → 重新开启），每步写清怎么做、点一下自动打标记并前进，可重做/回退，实时显示「本步已采到 N 条」。标记带 `stepId`，报告里按步骤分段对照。顺带修三个状态问题：最后一步的窗口在停止时才封口（否则永远显示"记录中"）、记录列表改增量追加不再每拍重建（原来 500ms 闪一次）、停止后 `_active` 置空（原来第二次采集会被"已经有一个会话"挡住）。
- **报告加「本步变化的字节」**：步骤引导只给条数没用，用户要知道"哪一步动了哪个字节"。`analysis.json` 的 `marks[].changes` 现在给每一步窗口内首末帧的逐字节差异，报告表格直接列出来（列头也从"之前记录/之后记录"改成"之前累计/本步记录"）。
- **采集页运行态换布局**：原来采集区在第 4 屏，上面三张卡把页面撑得很长，用户滚到记录列表就看不见「第几步」。现在点开始后收起选择/预检卡，改成顶部常驻步骤条 + 左引导右记录两列（窄窗口自动单列），停止后自动滚回结果卡。顺带补**全键盘操作**（Ctrl+Enter / Ctrl+R / Ctrl+← / Ctrl+P / Ctrl+S）——采鼠标时「关闭设备」会把光标弄没，只能靠快捷键；采的若是键鼠本身，采集前会提示这一点。
- **预检结果默认只列需要处理的项**：16 项全铺开时用户每次都要翻半天才找到「不可用 / 需要权限」那两条。现在顶部一行统计（`预检 14 项 · 可用 11 · 不可用 2`），列表只列非可用项，勾选才展开全部。另加窗口宽度 < 900px 时的「最大化窗口更好用」提示，以及历史里「没收尾会话」的标注（应用中途退出时没有报告，点开是目录而不是报错）。
- **采集时可以让用户填「电量核对」**：从官方软件或设备屏幕读到电量后记一笔（可选），作为外部参照进 `events.jsonl`（`battery_reference` + `percent`），报告自动列出「其后第一帧里值等于该电量的字节偏移」并标注只是候选。这是核对「哪个字节是电量」最省事的路子——不用猜，拿真值去撞。输入框记录后**不清空**（否则用户没法确认填对没有），留空或填 0 表示不使用。
- **`device.json` 存 caps 字段明细**：新增 `fields`（每个字段的 usage / bit size / report count / logical range），报告里列成「字段结构」表。这是拿不到原始报告描述符时的替代。**但实测价值有限**：厂商自定义的"数据管道"经常只声明 1 个按键位 + 常量填充（雷柏 `Col09` 的 19 字节报文只有 1 个 button cap），所以它给不出结构时只能靠报文本身。
- **采集可中途放弃**：新增「放弃这次采集」（`Ctrl+Shift+S`，警示色 + 二次确认），停采集后把会话目录整个删掉——不出报告也不留原始记录；删不掉会如实报出目录路径，不假装成功。顺带把收尾拆成 `StopAsync`/`AbortAsync` 共用一条路径，`analysis`/`report`/`zip` 只在「停止」时写。历史里「没报告」的两种成因（主动放弃 vs 应用中途退出）靠 `state + 是否有 report.html` 区分，没加新枚举值。
- **PR #44 轮询审查**：AKG 确认输入空闲态后才写入，瞬时空读和其它报告在有界窗口内重试，并跳过本轮重复快照；新增相关回归及 Debug 证据日志。修正 HERO 68 Air 异步通知穿插的支持范围；AKG 充电测试按用户要求取消，状态仍为未知。
- **设备图标补手机 / 平板 / 手表**：`DeviceKind` 追加 `Phone`/`Tablet`/`Watch`（只能追加在末尾——`IconKind` 以数字存进 settings.json，插中间会让老用户的自定义图标整体错位），`DeviceIconFactory` 的 XAML 与 GDI 两套造型同步加。
- **修「手机显示成耳机」**：经典蓝牙手机同样暴露 HFP/HSP，旧逻辑「有音频服务 = 耳机」会把它画成耳机。`ClassicDeviceKindResolver.Resolve` 现在先按名字判掉手机/平板/手表，再走音频服务分支；`FromCategories` 的 `phone` 判定排在 `headphone/headset` 之后（类别串 `Audio.Headphone` 里也含 `phone`）。`DeviceKindGuesser` 的手机关键字不收裸 `phone`，避免命中 headphone / microphone。
- **设备列表页图标改用矢量**：`DeviceRowModel.GlyphFor` 的 Segoe MDL2 码位映射删掉，改调 `DeviceIconFactory.Scaled`（名义框统一 14×13 再缩放，各类型视觉大小一致），与小组件、任务栏贴片共用一套造型，新增类型不必再赌字体字形。设备外观对话框的图标选择由硬编码 4×2 改为按选项数推行数。
- **蓝牙双通道去重（手机不再出现两条）**：同一台设备在系统里同时注册经典 AEP 与 LE AEP（手机最明显），项目按 `btc:` / `ble:` 前缀当成两台。新增 `Ble/DualChannelId` 按 MAC 归一，`DeviceManager.AbsorbDualChannel` 收敛到经典那条——LE 端点有电量就补给经典，没有就丢弃。关闭 CR-68（PR #14 的按显示名方案不再需要）。
- **BLE 端点无名时显示「BLE 设备」**：不再把裸设备 ID 摆进列表。注意手机连上后仍只有在线/离线、没有百分比——Windows 不通过 HFP 暴露手机电池，这是系统限制，不是漏实现。
- **BLE 设备类型改为系统类别优先**：`BleBatteryWatcher` 原来只按显示名猜类型，真机 `MCHOSE G87 5.0` 里一个品类词都没有，键盘被画成通用圆点。现在名字只作首帧的即时兜底，`System.Devices.Aep.Category`（系统给 `Input.Keyboard` / `Communication.Phone`）一到就覆盖——名字是厂商随手起的，可能含误导词，系统类别才是设备自己声明的。复用 `ClassicDeviceKindResolver.FromCategories`（由 private 改 public），每台只查一次。
- **收进 PR #14 的两处**（dotisland）：BLE 端点在 GATT 直读时补全缓存名（Watcher 的 Added 常带空名，之前只能显示「BLE 设备」），设备列表电量列固定最小宽度并右对齐（`99%` 与 `--` 宽度不同会让相邻行错位）。未采纳其「按显示名合并双通道」，理由见 `contributions.md`。
- **修迈从键盘型号识别（偏移差一位）**：`ModelFromSessionAck` 从 ACK 的 `[6]` 取密码，而真机帧是 `13 05 01 00 0A 03 00 00 00 02 1C 01`，密码在 `[5]`（`03 00 00 00 02 1C` = G87）。取错位置导致**整张 18 项型号表对所有键盘都匹配不到**，显示名一直退回产品名「MCHOSE 2.4G Wireless」。现在两种偏移都试（兼容当初那段多一字节的合成样本），真机复测显示名变「迈从 G87」。
- **设备列表改增量更新**：每次刷新都整体替换 `ItemsSource`，ListView 会丢弃所有行容器重建，每分钟轮询都闪一下（图标换成 `UIElement` 后更明显）。改为构造时设一次 `ObservableCollection`，之后按 Id 对位同步——内容指纹（不含 Icon）相同就整行复用，连图标元素都不重建，只替换真正变化的行。
- **历史库时间戳按本地时区读回**：库里存的是 UTC 毫秒，`DateTimeOffset.FromUnixTimeMilliseconds` 给的偏移是 `+00:00`，设备列表的「更新于」直接格式化它就显示成 UTC（本地时间少 8 小时）。在线设备走 `DateTimeOffset.Now` 所以正常，离线设备走库才暴露。`HistoryStore` 加 `LocalTime()` 统一转本地时区，六个读路径全走它；单测 `H14` 盯住「直接格式化不会显示成 UTC」。见 `dev/runtime-pitfalls.md` §21。

## 2026-10-23

- **新增 HECATE Wireless Receiver（`35BB:D3FB`）插件 `HecateWireless`**：接收器带与派世同族的 17 字节 `0xFF02` 通道，本机 STATUS/POWER 实测 50% / 3848 mV，复用 `PulsarCodec`。要写两条只读查询，所以与被动的 `Hecate` 插件分开、默认关。鼠标型号协议里没找到，由用户告知为 G3M Pro 升级版，设备名据此写死；充电位未验证。见 `hardware/hecate.md` §2。
- **盖世小鸡改为默认关闭**：它靠发心跳帧才能读电量，属主动通信；按社区指南（issue #24）"主动通信默认关闭"处理，与寸渊影弑一致，需要时到设置页开启。
- **寸渊影弑与官方客户端冲突**：官方 `DARKRIM.exe` 自启常驻并长期持有 dongle 应答队列，两边撞上会让 dongle 重置链路，表现为使用中断连、音频回落、卡顿。插件改为检测到官方进程就不认领（不打开句柄才是真让位），官方退出后自动恢复。见 `hardware/darkrim.md` §1.7。
- **盖世小鸡解析失败补诊断**：失败日志改记 report ID 分布，用来区分"接到别的集合"和"帧布局变了"。同时实测确认 `0x0575` 与 `0x10B9` 的 `0x12` 布局相同，偏移可共用。

- **PR #44 审查修复**：AKG 每轮等待成功 ACK 后才接收异步电量，成功日志保留命中消息的原始 HEX；补齐贡献者名单及待合入范围记录，并增加迟到响应与跨轮 ACK 的回归用例。
- **AKG N9 Hybrid**：新增默认关闭的 AKG 品牌插件，经接收器固定 RACE 查询读取电量；使用控制输入读取，忽略片段后的旧缓存，充电状态保留未知。协议与真机单点验证边界见 `hardware/akg.md`。
- **AULA HERO 68 Air**：在现有狼蛛插件内接入 2.4G Bytech 8K 分片查询，按官方 UUID 区分共享接收器，忽略完整包之间穿插的异步通知；响应分片中途穿插通知仍可能使本轮失败。沿用默认关闭的品牌开关、熔断与退避；协议来源和真机验证范围见 `hardware/aula.md` §2。

- 为罗技 PRO X 2 LIGHTSPEED 增加 Centurion 查询路径、严格接口判据与解析单测，并让新路径复用 `BatteryPluginBase` 的读数过滤和熔断；真机覆盖放电、充电和休眠唤醒，并修正拔充电线时短暂超时导致的离线误判。
- 诊断版真机复核确认耳机按分钟轮询读到充电/放电变化、状态不变时列表更新时间与鼠标同步，并核验关闭罗技开关后插件卸载且不再查询；随后确认蓝牙模式通过 Windows HFP 设备节点读到与系统设置一致的 60%，无需加入 Centurion 协议。详见 `hardware/logitech.md` §2。
- 将经典蓝牙中识别为耳机且名称为 `PRO X 2` 的条目显示为 `PRO X 2 LIGHTSPEED`，避免与罗技 2.4G 鼠标混淆；依据用户提供的 G HUB 型号及电量截图。
- 合并 #45 后的收口：改正 `WritesEnabled` 注释（Centurion 是第二个写点，不再是「唯一写点」）、补回误删的 `IsHidppInterface` 摘要，R2 例外条款按「混合型插件」重写，`logitech.md` 补 §1 标题。
- 合并 #38（迈从 G3 V2 / `gmouse`）后的收口：`MchoseGmouseCodec` 类头与方法注释压回配额；改正「`0xA8A5`/`0xA8A4` 是 VID 不是 PID」、来源项目是 Rust 不是 Python、覆盖面只到 `3837:4245`；充电态改走 `ChargingStateMap`（100% 未充电判 `Full`，与 K7/V1/QHW 一致）；`safety.md` §3.1 登记第五类设备与 gmouse 的 2 帧/拍写入预算；`mchose.md` §4.5 补未验证边界；`mi_01&col05` 仍走 V2 兜底记 CR-94。

## 2026-10-22

- **新增飞智插件（APEX5 2.4G 接收器，`37D7:2501`）**：厂商口 `0xFFA0/0x0001` 发官方同款 NewXInput 心跳（帧出自官方 `service_log`），应答 idx11 是电量档位（0–5，×20）。协议与采集来自贡献者的邮件包，代码按项目规范重写，见 `hardware/flydigi.md`。
- **充电位 `0x11` 直接映射**：插线后状态字节整体变 `0x11`，此时不含电量（按档位算会得 340%）；插件沿用上次采信值、只把状态改成充电中，开机即充电时显示 `—` 且仍算在线（`NullPercentMeansOffline = false`）。
- **ATK N9 耳机只记录协议、未实现**（`hardware/atk-n9.md`）：电量走 MI_05 的 CDC-ACM 串口，基类只持有 HID 句柄；且 ATK 品牌只能一行开关，得先定 Atk 插件形状。记 CR-173。

## 2026-10-21

- **MCHOSE G3 V2（`3837:4245`）**：接入 `gmouse` 主动查询协议——65 字节查询帧 `00 55 30 A5 0B 2E…`、应答前缀 `AA 30`，电量 `[off+8]` / 充电 `[off+9]`。这颗接收器的厂商接口被动监听零报文、也不走 QHW，靠 usagePage `0xFF01` / usage `0x10` 的完整指纹与同厂的 K7（`0x0001`）、V2 被动 E2 链路区分。帧取自官方 M HUB `/gmouse` 与社区 aliezzzz/mchose-battery。新增 `MchoseGmouseCodec`（纯函数 + 用例），分类器加 `Gmouse` 并排在 `MouseV2` 之前。见 `hardware/mchose.md` §4。
- **MCHOSE K7 V2 Ultra+（`3837:1018`）**：接入 `mouse-k7` 协议——`0x0900` 查询设备信息、被动解析 `0x0600` 电源事件。这颗 dongle 的 feature 通道写通读不通（`GetFeature` 恒 `ERROR_GEN_FAILURE`），原有的 feature 读族与 E2 被动路径一个都不成立，这才是它原先完全读不到电量的根因。帧取自官方 M HUB 运行时 JS 的 `i1e()` / `_K()` / `LA()`，不是猜的。新增 `MchoseK7Codec`（纯函数 + 16 个真机帧向量用例），分类器加 `MouseK7` 并排在 `MouseV2` 之前。见 `hardware/protocols.md` §15。
- **K7 的 `0xFF` 不能按失败记账**：真机常态应答是 `4D 01 01 01 … 00 FF`（鼠标在睡）。按普通失败记，睡着的鼠标三轮就被判离线并熔断停写、醒了也不再被问，所以 `PollMouseK7` 自己记账——收到任何 `0x4D` 帧就算应答。
- **新增 CHERRY 插件（PIXIU75 蔚蓝档案 圣园未花联动款）**：64 字节块协议（report `0x04`，块 `0x1A` = 电量 + 充电位），真机 48% 与官方软件一致，插线后 55% 判充电中；有线（`046A:01E2`）与 2.4G（`046A:01E4`）共用同一块通道。见 `hardware/protocols.md` §13。
- **新增派世 Pulsar 插件（X2 V2 DJMAX 联动款）**：按 Linux `hid-pulsar` 的 17 字节帧（report `0x08`，STATUS/POWER）实现，真机 20% + 3566 mV。见 `hardware/protocols.md` §14。
- 两个插件都写帧，`PluginEnabled` 默认关；休眠无应答走 `ReportPollFailure` 记账，3 轮转离线并熔断停写，唤醒后最长等 5 分钟退避恢复（与 GANSS 同）。
- **设备 ID 改为端口无关**：HID 实例段前两段（`7&15dc4901`）由 Windows 按物理端口生成，接收器不报序列号时换 USB 口就变；旧实现哈希整条路径，于是同一个接收器换口后变成一台新设备（历史分裂、黑名单与自定义名失效）。`PluginUtils.StableDeviceKey` 只抹前两段、保留集合序号，`IdFor` 与罗技 `SlotId` 都改走它。代价是同型号两只接收器同时插着会被并成一台（CR-74）。见 `code-flow.md` §2.2。
- **拔出即时下线，插入不做即时检测**：托盘窗口收 `WM_DEVICECHANGE` 后跑 `RequestReconcileAsync`（只做消失检测，不认领不写帧），约 0.3 秒下线；15 秒节拍用同一个 `ReconcileRemovals` 兜底。**插入方向试过 1 秒接口路径检查 + 30 秒重试阶梯，当天回退**——插入广播实测不可靠、USB 枚举有固有延迟，这段延时是硬件成本，不值得为它叠机制；插入回到原节拍，要立即发现就点主界面「刷新」（`RequestPollAsync` 会认领）。顺带修掉罗技拔掉后不上报离线（`Upsert` 存快照副本，改本地 `IsOnline` 传不到 UI）、刚插上整轮 ping 超时后 5 分钟不再探（丢句柄前必须 `StopListening`，否则监听任务在已关闭句柄上空转、且此后不再重启）。`ReconcileRemovals` 遇到空扫描直接返回——那是 CM 枚举失败，不是"设备全拔了"。见 `code-flow.md` §2.3。
- **被动监听空转修掉**：句柄失效时 `ReadInput` 立即返回 null，`StartPassiveListen` / `EnsureListening` 的外层 `while` 没有退避 → 实测 7.9 秒刷 22.4 万行、烧满一个核。现在按"连续 3 次在 100ms 内返回 null"判定句柄失效，退避 200ms；正常静音仍等满 500ms，离线确认节拍不受影响。见 BACKLOG CR-75/76（已关闭）。

## 2026-10-20

- **启动默认显示主界面**：`AppSettings.StartMinimized` 默认值由 `true` 改为 `false`。之前双击后直接缩到托盘，看不到窗口，很容易被当成"没启动起来"。设置页的「启动时最小化」开关仍在，需要托盘常驻的自己打开。注意 `AutostartService` 写注册表时带 `--minimized` 参数，但应用从不读它（只记日志）——所以自启现在也会显示窗口。
- **开发版数据目录改为 exe 旁边的 `data\`**：`AppPaths.ResolveRootDir()` 用 `#if DEBUG` 分流——Debug 取 `AppContext.BaseDirectory\data`，Release 才取 `%LOCALAPPDATA%\VigilWatt`。这样从 `bin` 双击就能跑，不往用户目录写东西，开发版与正式版的 settings/history/logs 天然隔离。`VIGILWATT_DATA_DIR` 仍可显式覆盖（优先级最高，非法路径自动退回）。`run-app.ps1` 简化为"结束实例 + 启动"，`-Copy` 作为环境受限时的兜底。单实例互斥量仍是全局同名，两边同时只能跑一个（避免抢 HID）。见 `dev/build.md` §3.1。
- **补上"写盘失败"的盲区 + 新增 `scripts/run-app.ps1`**：`Log` 打开日志失败时会把所有行静默丢弃，用户只看到"一行日志都没有"。新增 `Log.TryProbeWriter`，启动时试开当天日志，失败就弹窗报出路径与真实异常。**根因已验证：从工作区目录启动的 exe 拿不到 `%LOCALAPPDATA%` 写权限**（该目录 ACL 里有沙箱组 `CodexSandboxUsers`），复制到工作区之外即正常；`run-app.ps1` 把这个复制+启动固化成一条命令。定位完成后一次性探针已删除，只留 `TryProbeWriter` / `LastSaveError` / `StartupGuard` 三处。见 `dev/runtime-pitfalls.md` §20。
- **设置页保存失败不再无声**：`Save_Click` 以前把 `AppSettings.Save()` 的返回值直接丢掉，写盘失败时界面毫无反馈，用户以为"点了没反应"（实测在受限环境下必现）。现在失败会弹原生窗说明路径、真实异常（`AppSettings.LastSaveError`）与常见原因，并直接返回、不再继续应用内存里的改动。
- **启动失败不再静默**：`OnLaunched` 里的异常以前会直接逸出，被 XAML 包成 stowed exception——事件日志只留一条 `Microsoft.UI.Xaml.dll / 0xc000027b`，应用日志一行写不出来（`Log` 可能还没初始化），用户只看到"点了没反应"。现在启动流程抽成 `StartCore` 由 `try/catch` 包住，失败时 `StartupGuard.Fatal` 落日志 + 原生 `MessageBoxW` 显示异常类型、消息和调用栈，再退出。兜底自身全程 `try/catch`，不允许它自己抛。
- **设备列表支持删除离线设备**：右键「删除设备…」，确认框默认按钮是取消；删除条目时**一并清掉该设备的历史**并 VACUUM，勾「永久移除」则写本地黑名单，插件认领阶段就不再探测、不发帧。顺序是**名单先落盘再摘条目**——插件那一轮重报会插进空档把条目塞回来。恢复入口在设备页底部「已屏蔽 N 台设备」。见 `code-flow.md` §5.2。
- **贴片尺寸改为每拍按当前缩放重算**：换线（HDMI → USB-C / 扩展坞）后缩放变了、任务栏像素尺寸却没变时，贴片会一直沿用旧尺寸（重启才恢复）；`GetDpiForWindow` 返回 0 的瞬间还会按 100% 算错。现在高度每拍按 `rect + dpi/96` 重算，高度或缩放任一变就重画。见 `dev/runtime-pitfalls.md` §16.11。
- **贴片选屏改用显示器身份，修两个 bug**：① 设置页不再显示「主显示器 / 显示器 2」，改为真实名字（`DELL S2719DC · 2560×1440（主显示器）`）；② 切到「仅电脑屏幕」后贴片不再消失——配置的屏不在时降级贴主屏，1 秒内跟到新任务栏。根因是拿 `\\.\DISPLAYn`（当前配置里的序号）当身份与名字，改存 `monitorDevicePath` + 名字快照。见 `dev/monitor-identity.md`。
- 设置页屏幕行加刷新按钮（页面缓存复用，插拔后不自动重扫）；配置的屏没插时仍列出 `<名字>（未连接）`，保存不会静默改回主屏。
- **修复任务栏贴片拖动时灵时不灵**：根因是 `SetCapture` 对非前台窗口无效（贴片带 `WS_EX_NOACTIVATE`，光标离开 114×28 的贴片就没有 `WM_MOUSEMOVE`）。拖动改为 16ms 轮询驱动、松手靠 `GetAsyncKeyState` 判定，捕获降级成加速器；顺带修掉"在贴片外松手导致 `_dragging` 卡死、之后悬停就自己跳"的第二个 bug。见 `dev/runtime-pitfalls.md` §16.5.1、BACKLOG CR-73。
- 单击不再触发设置写盘（偏移没变就不保存）。真机复看清单在 CR-73。

- 修「点几次保存后进程直接退出」：受限令牌下写 `HKCU\Run` 抛 `UnauthorizedAccessException`，异常从 `Save_Click` 逸出、被全局熔断器累计 5 次后放行退出。`AutostartService` 改为 `TrySetEnabled(out error)` 内部收口，失败只弹「开机自启未生效」，其余设置照常保存。
- **定案「没托盘 / 贴片跑到原点 / 保存失败」的真因**：工作区目录带 `Low` 完整性标签，构建出的 exe 继承它，进程以 Low IL 运行，写不了 Medium 的用户目录与 HKCU、也发不了 shell 消息。csproj 构建后自动 `icacls /setintegritylevel Medium`，`run-app.ps1` 再兜一次；启动日志新增 `进程身份`（含 `完整性=`）一行。见 `dev/runtime-pitfalls.md` §20。

## 2026-10-19

- **新增寸渊影弑 DARKRIM 与盖世小鸡 GameSir 支持**：杰理 dongle（`3654:6901`）帧格式与 CRC-16/CCITT-FALSE 逐字节确认，电量须发官方同款 `GetBasicInfo(0x09)`（纯被动拿不到），默认关；盖世小鸡状态流由心跳 `0F F2 00` 开启（发一帧约 250 帧/秒、只维持约 2 秒），插件每 60 秒发一帧心跳读 2 秒，不依赖官方软件，默认开。详见 protocols.md §16 / §17。

- **黑爵 / 雷神电量**：接入 AK870 与 ML903 NearLink Se 的已验证接收器查询，品牌开关沿用中英文命名；补充帧解析与迈从接口隔离测试，详见 `hardware/ak870-ml903.md`。

- **HECATE G5M Pro**：接入只读电量插件，认领限定 `35BB:D00B` 的厂商集合；拔出设备时把离线状态交回设备列表。帧样本来自贡献者，本机未复测。见 `hardware/protocols.md` §7。
- **AULA F99 Pro / DELUX M900 Pro**：接入两个插件。AULA 会写会话帧，默认关，且不进 15 秒发现。DELUX 只读，但与英菲克同 VID/PID，本机没扫到接收器，也默认关。见 `hardware/protocols.md` §8、§9。
- **DualSense**：接入蓝牙 HID 只读电量。只认 `054C:0CE6` 的 78 字节报告，CRC 失败丢弃。不拿同一 PR 里的 GANSS 和 V9 Pro。见 `hardware/dualsense.md`。
- **迈从鼠标 V2 / G87 V2（#17）**：接入 E2 被动状态帧与 `0x11/0x06` 触发帧，认领加 `0x3837`/`0x41E4` 白名单并把 64 字节等值判据放宽到 ≥60（65 字节接口原先永远命不中）。新增 `ResolveKind` 让同一插件按协议区分键鼠图标。鼠标链路为本贡献者真机验证，本机只有 G87 V1，未复测。见 `hardware/protocols.md` §1.6。
- **GANSS GS3104T-Pro（#15 裁剪版）**：接入 2.4G 电量插件，发固定 33 字节查询帧、响应 `[3]` 为电量。会写帧故默认关，不进 15 秒发现。未沿用贡献者把有效下界降到 1 的做法：0 由协议层拒、1 由公共下界拒，不为此改基类。判据不符时补一条节流诊断日志，避免认领失败无声。本机无该设备，未复测。见 `hardware/protocols.md` §11。
- **GANSS 认领加产品名兜底**：`&mi_03#` 与「产品名含 `GANSS` / `GS3104`」二选一，接口编号随固件漂移时仍能认领；usage、报告长度、reportId 仍是硬条件，产品名绕不过去。设备实际自报什么名字未确认，见 `hardware/ganss.md` §6.1。
- **设置页插件开关改为品牌级**：插件行只有两行字——中文主标题 + 英文副标题（北通 / BETOP），不带型号、品类与协议。型号由扫描识别、只出现在设备列表；「2.4G 设备插件」区块名维持原样。插件行按设置键稳定排序，避免反射顺序漂移导致条目换位。规则写入 `AGENTS.md` §9。
- **MCHOSE V9 Pro 耳机（#15 第三轮）**：接入 64 字节固定查询帧，响应 `[2]` 为电量。**并入现有迈从插件**而不是新开插件键——品牌级开关只能一行（`AGENTS.md` §9），协议名 `headset-v9`。会写帧故默认关；充电状态未知，一律 `Unknown`。加了一条回显保护（整帧等于查询帧时丢弃），否则回显会被读成 1%。本机无该设备，未复测。见 `hardware/protocols.md` §12。
- **本轮收口**：README 中英设备表补上迈从鼠标 V2 / GANSS / V9 Pro 三行，`hardware/sources.md` 补两个协议的依据与许可边界（这两处前几轮漏了）；社区 PR 里明确不做的 5 项登记为 BACKLOG CR-68 ~ CR-72，避免下一轮重新分析。设备接入到此为止。
- **贡献者名单**：新增根目录 `CONTRIBUTORS.md`，按人记录谁适配了哪些设备，README 设备支持表下方加入口。与 `docs/project/contributions.md` 分工写清：前者回答"谁做了什么"，后者回答"这个 PR 收了什么、没收到什么"，`AGENTS.md` §3 补了对应规则。

## 2026-10-18

- **更新说明**：新增用户向 `docs/project/release-notes.md`，打包时截当前版本段传给 `vpk pack --releaseNotes` 并作为 Gitee Release 正文；发现新版本的确认框显示本次更新内容，关于页新增「更新日志」可离线回看历史版本。格式契约与三处消费方见 `dev/build.md` §8。
- **前行者 X87 键盘**：新增插件，走官方驱动 `DeviceDriver.exe` 反编译出的 33 字节查询帧（`00 20 01 00 … 校验和`），电量在响应 `body[3]`。真机实测 100%。接口必须在 MI_03（33 字节）而非 MI_04（65 字节）。规格 `hardware/protocols.md` §7.1。
- **前行者 S9 鼠标**：新增插件，走官方网页驱动 `hub.eweadn.cn` 的贝盈协议，feature report `0x03` 63 字节帧（`[0]=sum([1..62])`），响应 `[6]` bit7=充电、低 7 位=电量。真机实测 72→73%。`0xFF06` 输出通道是死路。规格 §7.2。
- **键盘发现节拍**：键盘休眠时查询无应答，只探一次会在启动时永久漏掉；`SupportsDiscoveryProbe = true` + `ProbeCooldown = 12s` 参与 15 秒快速发现节拍。
- **鼠标休眠 0%**：dongle 在鼠标休眠时回结构合法但电量为 0 的满长帧，codec 层直接拒收（真 0% 不存在），不再每轮刷读数过滤器 WARN。
- **协议与实现来源索引**：新增硬件来源文档，集中记录外部协议依据、参考项目、许可与本机验证边界，并从 docs 首页建立入口。
- **README 与文档首页整理**：确认 Logitech Bolt 已真机验证、QHW 待对应设备验证，移除易过期的包大小和测试数；根 README 和文档首页改为精简导航，专题索引避免堆叠长表。
- **剩余时间估算提示原因**：估算不可用时，设备列表和任务栏悬停分别说明当前原因，方便判断是离线、充电、采样不足还是近期未见电量下降。
- **关于页功能简介**：补充剩余时间估算与设备列表右键重命名的简短说明，方便用户了解这两项功能。
- **设备名称输入限制**：仅允许中文、英文、数字、空格和常见中英文标点，最多 20 个字符，避免名称过长或含不可预期字符。
- **本机打包保留增量基准**：发布新版本时保留上一版全量包，让 Velopack 生成 delta；本机更新流程可优先下载增量包。

- 设备列表右键可自定义外设名称和图标；覆盖值按稳定设备 ID 保存，应用到实时展示与历史页面，已有采样不改写、后续采样沿用自定义名称。
- 新增剩余使用时间估算，按近期放电历史计算并显示于设备列表和任务栏悬停；设置页提供默认开启的全局开关。
- 放宽剩余时间估算门槛：使用最近 90 天数据，3 个采样点且可测到 1 个百分点净下降即可估算，适配长续航设备。

## 2026-10-17

- **关于页**：去掉「打开发布页」按钮，换成「打开 GitHub」；项目行同时列出 Gitee / GitHub 两个地址。
- **GitHub 仓库统一到 `evren-oct/vigil-watt`**：`publish-github.ps1` 里的旧账号地址（`ACoolOctober/VigilWatt`）一并改掉，顺带修正脚本末尾过时的"设置页更新源"提示。
- **署名统一**：csproj 的 `Authors` / `Company` / `Copyright` 改为 `evren-oct`（旧 GitHub 账号 `ACoolOctober` 已停用）；README 新增「仓库与账号」一节，说明 GitHub `evren-oct` 与 Gitee `YGWG-LX` 是同一人。
- **README 版本徽章改成动态**：`shields.io/github/v/release/evren-oct/vigil-watt` 直接读 GitHub 最新 Release 的 tag，发版后不必再手改 README；徽章点击跳 Releases，下载节补上 GitHub 链接、Gitee 标为镜像。
- **更新源改为 GitHub 优先、Gitee 回退**：`UpdateService` 同时持有 `GithubSource` 与 `GiteaSource`，GitHub 8 秒内无响应或报错才换 Gitee；检查成功后源固定，delta 包继续从同一个源下。界面文案不再写死 "Gitee"，回退时状态栏会提示"GitHub 不可达"。两仓库需传同一份 Release 资产（`build.md` §8）。
- **README 补任务栏贴片截图**：截图从剪贴板默认名 `image-20261017…png` 改为 `assets/screenshot-taskbar.png`，与其它 `screenshot-*` 命名一致，避免相对路径下线上裂图。顺手删掉无任何引用的遗留图 `assets/image-20261009210019246.png`。

## 2026-10-16

- **扫描提速**：HID 路径未变时复用元数据，不再每拍 CreateFile；各插件 `AttachAsync` 并行探测（同句柄仍串行）。见 `code-flow.md` §2。
- **罗技空槽（CR-62）**：超时负缓存 5 分钟、每轮最多补探 1 槽；空接收器也启只读通知监听。
- **关于页**：导航底栏新增介绍页；检查更新、Gitee / 发布页跳转与联系邮箱从设置迁出，设置只留操作项。
- **删除 Elan 占位**：`04F3:026F` 是义隆另一台接收器（非炽天使），插件从不认领设备也不出电量；连同探针脚本一并去掉。身份结论留在 `protocols.md` §3。
- **更新下载进度**：确认后弹出进度对话框 + 关于页进度条；托盘提示开始/完成/失败。避免下载中无反馈。
- **更新进度倒退**：Velopack 多文件各自从 0% 重报，UI 改为高水位只升不降。

## 2026-10-15

- **任务栏贴片悬停名称**：鼠标停在某一格上显示设备名。跨进程子窗口改自绘分层提示 + `TME_HOVER`；样式类 Win11 圆角气泡。见 `runtime-pitfalls.md` §16.10。
- **英菲克 ZHEN**：应用内真机验证通过；README / handoff 标为已打通。

## 2026-10-14

- 软件更新源切到公开 Gitee Release，应用启动后自动检查；用户确认后安装，启动到托盘时通过托盘通知延后确认。补充 Gitee Release 附件发布脚本与更新状态展示。
- 程序集补上作者、公司和版权；发布目录带上 `LICENSE`。`src` 下 `.cs` 的主要类型补了文件头。新建文件的格式在 `AGENTS.md` 与 `docs/dev/comment-style.md`。
- **任务栏耳机图标**：GDI+ `DrawArc` 在 Win10 上把半圆弧两端画得不在同一高度，头梁看起来是斜的。改为居中的对称贝塞尔；小组件补上右侧描边。见 §16.9。
- **历史设备名**：`MAX(name)` 按字典序，会把偶发写入的 `ble:BluetoothLE#…` 排到真实名前面。改为取最新非占位名。
- **历史曲线悬停**：命中层设在 Content 根上，气泡才稳定出现；后台刷新不再无谓重建曲线冲掉气泡。内容仍是时间 + 电量。
- **历史曲线断档**：相邻采样间隔过大时不再连线（默认 3×采样间隔），离线/关机区间不再画成假斜坡。
- **英菲克 ZHEN**：新增纯被动电量插件；按官方网页驱动抓包确认 85% 放电帧，不发送配置命令。
- **自动更新改用内置 GiteaSource**：Velopack 1.2.161 已内置 `GiteaSource`，而 Gitee 的 `/api/v1` 与 `/api/v5` 返回一致（实测同键同值），自写的 Gitee 适配器整段删除。旧适配器用 `/releases/latest` 定位 tag，仓库还没有 Release 时该端点返 404，`EnsureSuccessStatusCode()` 会把"没发过版"报成"检查失败"。见 `dev/build.md` §8。
- **启动更新弹窗**：`XamlRoot` 未就绪时改为等窗口 `Loaded` 再补弹，避免确认框永久丢失；下载进度节流刷新状态文本。发布 1.0.11（首个 Gitee Release）。
- **publish-gitee.ps1 三处 Gitee 特有坑**已修（PS 5.1 把 JSON `null` 读成字符串 `"null"`、建 Release 只收表单参数、强制要求 `target_commitish`），细节见 `dev/build.md` §8。

## 2026-10-13

- **贴片位置**：外接屏拔插时，过渡帧的夹紧结果写坏了记住的偏移。只在拖动中写回，并按记下时的 DPI 换算；父窗口或 DPI 变了就重新挂上。见 §16.5 / §16.8。真机通过。

## 2026-10-12

- **Win10 白框与裁字**：本机是 Win10 19045，不是文档里写过的 Win11。accent 透明通道实测无效。`TransparentWindowSurface` 两层都清、不分系统。贴片宽度改按客户区。Win10 上透明和 DWM 投影互斥，小组件取透明（CR-57 未做）。见 §17.8。
- **右键菜单不消失**：WinUI 菜单靠窗口「去激活」关闭，贴片是 `WS_EX_NOACTIVATE`，永远不会去激活。改成 Win32 `TrackPopupMenuEx`。见 §18。
- **贴片改为真子窗口**：WinUI 窗口不能 `SetParent`（内容岛会灰）。新建 `TaskbarPillWindow`：`SetParent` + `WS_EX_LAYERED` + `UpdateLayeredWindow`。16ms 抢 Z 序删掉。旧覆盖窗的白框和裁字随之消失。见 §16。右键、拖动、竖向/多屏、深色仍待人手看。
- **页面切换慢**：四个页面不缓存，设置页又在构造函数里建完整棵树。改为缓存，订阅改到 `Loaded`/`Unloaded`，设置页拆成只建一次和每次重读。见 §19。真机复看仍在 handoff §4。
- **内存爬升结案（CR-64 wontfix）**：不是泄漏。判泄漏只看 PRIVATE；任务管理器里掉下去的往往是工作集。同轮清掉导航 `BackStack`（CR-65）。报告 `docs/reviews/archive/memory-growth-2026-10-12.md` §6。

## 2026-10-11

- **设置页搜索**：按标题、说明、分区和插件名定位，点一下滚到目标并短暂高亮。搜索不改设置值。
- **协议采集工具**：`src/tests/VigilWatt.ProtocolCapture/`，USBPcap / WebHID / BLE 被动广告。用法 `hardware/debugging.md` §9。
- **通知区方案撤回**：曾把贴片改成托盘图标，用户要的是独立胶囊，已恢复。随后双击胶囊打开主窗口。
- **CR-53**：固定 10 分钟熔断把唤醒检测一起挡住（实测盲区 12 分 52 秒）。改为 30s→5 分钟封顶，设备自己的通知可以打破熔断，退避期满立刻半开。见 `Plugins/WriteBackoff.cs`。真机复看仍在 handoff §4。

## 2026-10-10

- **第十七轮**：补上 `docs/dev/review-standard.md` 和 `docs/reviews/BACKLOG.md`。审查发现只进 BACKLOG；handoff 只留还要人做的事。当时核对：共享可变 `DeviceStatus` 让变化判定恒为假（CR-03）。
- **第十八轮**：上线前全检后修了当时的 P0/P1（快照后再比较、罗技写入闸门、北通探测闸门、小组件订阅泄漏、历史库 WAL、退出释放、异常熔断等）。报告在 `deliverables/gstack/pre-launch-check-2026-10-10.md`。纯拆分、无法点检的项留在 BACKLOG。
- **第十九轮**：独立「写入许可」让罗技在插件已开时仍不认领设备。改为插件开关即写入授权，删掉第二套开关。熔断仍在。迈从因此在开关打开时会写帧，用户知情。
- **任务栏贴片（覆盖窗，后被替换）**：deskband 在 Win11 已不可用，AppBar 会挤占屏幕。先做无边框窗口摆进任务栏矩形。本机电量不进贴片。用户不要底色。Win10/Win11 上「白框」换过两次定性：可见层一度判错；最终两层都清，见 `runtime-pitfalls.md` §17。点任务栏闪一下是 Z 序空档。截屏空白是因为截屏进程没声明 DPI 感知。这套覆盖窗后来整段删除，见 10-12。
- **日志按日**：推翻「不做按日分文件」。`logs\app-日期.log`，默认留 14 天，不再按大小滚动。旧 `app.log` 废弃。
- **文档目录** `doc/` 改为 `docs/`。

## 2026-10-09

- **日志分级**：默认 Info，逐帧下沉 Debug；写失败不再静默；文件首行写时间基准，好和 history.db 的 UTC 对齐。设计以 `dev/logging.md` 为准。按日分文件是次日才改的，见 10-10。
- **经典蓝牙类型**：watcher 把所有已配对设备的 `Kind` 写成耳机，错误类型还会被冻结。按设备类别 → 服务 UUID → 名字判定，猜不出就是 Unknown。类别在父节点，UUID 在子节点。见 `runtime-pitfalls.md` §3.1。

## 2026-10-08

- **本机电量**：进列表、历史和低电量提醒；不进托盘最低电量；无电池不显示；默认关。命名空间不能叫 `System`，否则遮蔽 BCL。
- **雷柏掉线**：心跳是活动驱动的，停手静音十几秒很常见。静音阈值 12s 改 90s，只做兜底。断链看 `[18].bit7`，延迟确认，不立刻判离线（bit7 一抖列表会闪）。
- **迈从发现太慢**：15 秒发现节拍原先只给零写入插件。`SupportsDiscoveryProbe` 允许写帧，但写入频率由 `ProbeCooldown` 兜住。见 safety.md。
- **迈从关机后永不离线**：`SupportsPassiveListen` 被当成「轮询空读不算失败」。机制和策略拆开；离线参数收进 `OfflinePolicy`。`0x00` 只当核实触发，不当离线证据。真机关机后迈从约 1.8s、雷柏约 6s 离线。

## 2026-10-06

- **经典蓝牙电量**：设置页读的是 HFP 网关节点的 PnP 属性 `DEVPKEY_Device_BatteryLevel`，不是 AEP 属性。实测 W820NB 60%。见 `runtime-pitfalls.md` §3。
- **休眠伪读数**：类型位 `0x05` = 电量、`0x02` = 状态通知；旧代码把 `0x02` 帧的 `0x01` 当成 1%。`0x02` 现在立即标离线。见 `runtime-pitfalls.md` §12。
- **可测化**：帧解析抽成 `MchoseV1Codec` / `BatteryReadingFilter`，单测用真机帧。
- **首扫 27.6s → 约 5.6s**：Attach 的读数被丢掉又重读；雷柏放行了从不发心跳的接口；QHW 探测先空等 3 秒。并行探测已放弃（阻塞读会饿死线程池）。日志安静不等于卡死。
- **北通**：标准电池 API 把它报成有线满电，必须走厂商接口。T9 的 report ID 不是写死的 `0x02`，要从 caps 读。`HidP_GetReportDescriptor` 在 hid.dll 里不存在，P/Invoke 失败会被 catch 成「设备不支持」。T9 不回答查询，改解析 Col04 被动流。见 protocols.md §4。
- **显示名修成原始 ID**：WinRT 在友好名没出来时会把 AEP 设备 ID 当名字。占位名要验，注册表配对名只读兜底。
- **第二轮真机复测**：北通产品名收成「北通 T9」；图标匹配把手柄放在键盘/鼠标前面；已配对但断开的耳机不能凭 HFP 上残留的电量算在线。
- **第三轮：改显式声明设备类型**：真机显示名里没有 mouse/keyboard/head，按名字猜不成立。类型由插件声明。见 `architecture.md` §6。
- **第四轮：刷新按钮**：按钮禁用被自己立刻解开，BLE 轮询是 fire-and-forget，重入被静默丢掉。改成可等待，并复用进行中的那一轮。点了没反应要先分清「没做」还是「做了但看不见」。
- **历史统计 / 历史管理**：统计页加指标卡和悬停读数。删除按设备批量做，删后 VACUUM；历史页不订阅 `DevicesChanged`，避免采样打断勾选。
- **图标与托盘**：exe 图标要同时写 csproj 和 `AppWindow.SetIcon`。托盘提示只在启动时画过一次，所以永远是「暂无在线设备」；`DeviceUpdated` 和 `DevicesChanged` 都要订。
- **T9 的 `0x50`**：手柄关掉后 dongle 仍推流，只把电量字节换成 `0x50`。只认这个值，不把低位猜成标志（宁漏判、不误判）。验证口子见 handoff §4。

## 2026-10-04~05

- **G87 打通**：官方 M HUB 的 0x13 会话（`13 05 01` 开会话，`13 4A 01` 查电量）。规格 `hardware/protocols.md` §1。
- **MchosePlugin 重写**：只发有出处的帧，删掉盲扫。事故见 `hardware/safety.md`。
- **插件基类**：`BatteryPluginBase` + 中央认领 + 反射发现。见 `architecture.md` §3。
- **语言包**：自包含运行时只留 en-us / zh-CN / zh-TW。见 `dev/build.md` §6。
- **0% 电量**：当时把休眠归零帧当成无效。次日才确认真凶是类型位，见下。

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
