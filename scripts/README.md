# scripts/ — 构建、发布与调试脚本

> 本目录放构建/发布流程脚本与一次性 / 临时调试脚本（PowerShell / Python / 一次性 P/Invoke 探针）。
> **长期存在的 C# 项目不放这里**：测试项目在 [`src/tests/`](../src/tests/)，工程源码在 [`src/`](../src/)。
> 临时产物用 `%TEMP%`，仓库根目录只放工程文件。新增脚本后在下面补一行索引。

## 脚本索引

| 脚本 | 用途 |
|---|---|
| `check-island-window.ps1` | 仅 GitHub 托管 Windows 运行器，在临时配置下核对真实 HWND 与 UI Automation 导航。 |
| `run-app.ps1` | **运行 Debug 版**：结束运行中实例（不然锁 DLL）→ 把 exe 的完整性级别提回 Medium（工作区目录带 `Low` 标签，重建的 exe 会继承它，导致没托盘/贴片跑到原点/写不进注册表）→ 从 `bin\x64\Debug\...\win-x64` 启动。Debug 的数据目录就在该目录下的 `data\`（`AppPaths` 用 `#if DEBUG` 分流），所以默认不用复制、不碰 `%LOCALAPPDATA%`。`-Copy` 是兜底：复制到工作区之外（默认 `C:\VigilWattRun`）并用 `VIGILWATT_DATA_DIR` 指过去。判据见 `docs/dev/runtime-pitfalls.md` §20，用法见 `docs/dev/build.md` §3.1 |
| `build-installer.ps1` | 打安装包：`dotnet publish`（Release x64 self-contained）→ 读发布 exe 的 FileVersion 当版本（截 3 段）→ `vpk pack`。产物落 `dist/`（Setup.exe、Portable.zip、`releases.win.json`、`RELEASES`、`*.nupkg`）。发新版**别清 `dist/`**，留着上一版全量包才有 delta；详见 `docs/dev/build.md` §8 |
| `publish-gitee.ps1` | 将 `dist/` 全部打包产物作为当前版本的 Gitee Release 附件发布；**仅维护者手动运行，AI 不执行**。需要已推送的 `v<版本>` 标签与 Gitee 写权限令牌（`-Token` 或 `GITEE_TOKEN`，**脚本不读令牌文件**；本机令牌在仓库根 `.vpk-gitee-token`，需人工读进环境变量）。完整发版序列与三个 Gitee 特有坑见 `docs/dev/build.md` §8 |
| `get-release-notes.ps1` | 发布流水线共用函数：按版本号从 `docs/project/release-notes.md` 截出当前版本段（`Get-ReleaseNotes`），并以 UTF-8 无 BOM 落临时文件（`Write-ReleaseNotesFile`）。`build-installer.ps1` 与 `publish-gitee.ps1` 都 dot-source 它；格式契约见该 md 文件头 |
| `code-fingerprint.py` | **代码指纹校验器**（纯标准库）：剥掉注释与空白后对代码 token 序列算 sha256，用来**证明"只改了注释、逻辑一行没动"**。`snapshot <out.json>` 记基线 / `verify <in.json>` 比对（`-xaml` 后缀对 `.xaml` 生效，剥 `<!-- -->` 后比空白归一化文本）。做注释精简、批量重排这类"只该动注释"的改动前先 `snapshot`，改完 `verify` 必须输出 `[OK]` |
| `archive-changelog.py` | **changelog 按月归档**（纯标准库）：把 `docs/project/changelog.md` 里「上月及更早」的日期小节整段搬进 `docs/project/archive/` 下按月的 `changelog-YYYY-MM.md`，只搬不改、幂等（重复跑只输出「无需归档」）。保留月份取「今天」与「最新一条」里较晚的那个，所以在旧分支上跑不会把当月也搬走。`--dry-run` 只打印打算搬哪些。跨月时跑一次，主文件才不会一路涨（2026-11 之前它长到 504 行） |
| `check-doc-links.py` | **文档链接与表格校验器**（纯标准库）：四类检查——Markdown 相对链接是否存在、代码/脚本/文档里以 `docs/` 开头的 md 路径是否存在、`§2.4` 这类小节锚点在目标文档里是否真有对应标题、**表格是否被空行截断，或分隔行 / 数据行的列数与表头不符**。**Markdown 坏链不报错，C# 注释里的死路径也不报错，表格断了只在页面上看得出来**，所以改目录结构、批量改文件名、拆文档、往表里插行前后各跑一次；退出码 1 表示有问题。表格检查会跳过围栏代码块、并认 `\|` 转义（否则 `\|\| a.includes()` 和单元格内的管道会误报）。`docs/reviews/archive/` 只查文件存在性、不查小节号（冻结的历史记录，旧编号已随协议文档拆分消失） |
| `gen-doc-index.py` | **文档索引生成器**（纯标准库）：扫描 `docs/**/*.md`，取首行标题、`> 状态：` 行与 git 最后修改日期，生成 `docs/INDEX.md`。新增/移动文档后重跑；`--check` 只校验，索引过期时退出码 1 |
| `check-doc-health.py` | **文档健康检查**（纯标准库）：孤儿文档、顶层章节编号乱序/重复、日期小节重复、文档体积预算、支持矩阵是否覆盖全部品牌/型号文档，以及 **changelog 预算**（超 250 行、残留旧月份、归档没人引用算硬错误；单日超 15 行只警告）。硬错误退出码 1；体积偏大只警告 |
| `check-vendor-coverage.py` | **厂商目录覆盖审计**（纯标准库，只读）：按 `vendor-coverage.json` 读取 Rapoo/Betop 目录与 Mchose/VGN 官方账本，统计官方记录/身份、运行条目、未匹配身份、未实现协议、`supported` 能力及其证据指针。默认只报告，`--strict` 对未归属身份、缺证据、重复键和 BLOCKED 返回非零；当前 `--all --strict` 已通过。不会启动应用、打开 HID 或发帧 |
| `check-protocol-hardcode.py` | **协议硬编码门禁**（纯标准库，只读）：扫描本次改动/新增的插件 `.cs`，在 `Plugins/Protocol/` 之外发现 VID/PID、report ID、帧偏移、码表等数字常量即失败；例外必须写 `// protocol-data-exception: 理由`。新增/修改插件后必须跑 |
| `check-test-architecture.py` | **测试工程架构门禁**（纯标准库，只读）：验证 `VigilWatt.Core.Tests` 通过 ProjectReference 消费正式 Core、Windows/x64 目标一致、Core Compile Include 与重复资源均为 0、保留 App 6 条与 ProtocolCapture 3 条链接、既有生产资源完整且新增资源存在并唯一声明、solution 的 Debug/Release x64 映射完整，并拒绝 `VigilWatt.Core.Logic` |
| `build-vgn-routes.py` | 从两份固定快照生成 VGN 目录，`--check` 离线核验。调查、只接收、主动查询各自独立。 |
| `audit-aula.py` | 核对官方驱动下载表、F99 MAX 内置键盘表与狼蛛运行目录，见 [AULA](../docs/hardware/brands/aula.md)。 |
| `audit-vgn-vhub.py` | 离线提取固定版本 V HUB 网页与桌面设备表，与 #125 原始目录逐行比对。加 `--check` 只核对快照，见 [VGN 核验记录](../docs/hardware/reference/vgn-r1.md)。 |
| `import-vgn-official.py` | **VGN 官方设备表导入**（纯标准库）：解析 Issue #125 的 `_device_table.txt`，生成 `vgn-official.json`；只把当前代码已支持的 F1 V5 / F2 标运行态，其余保持 candidate。 |
| `import-mchose-official.py` | **MCHOSE 官方源导入**（纯标准库）：解压官方 `cardList.json` 的压缩载荷，并从官方运行时 JS 抽取 productKey；生成 cardList 与 productKey 两份只读源数据。 |
| `build-mchose-ledger.py` | **MCHOSE 账本合并**（纯标准库）：把官方 cardList/productKey 与文档 BY/鼠标/耳机表合并，生成 `mchose-official-ledger.json`；未验证条目保持 candidate。 |
| `check-mchose-identities.py` | **迈从身份账本门禁**（纯标准库，只读）：拒绝同 PID 双归属、candidate 进入 runtime、expected/runtime 同源、`Plugins/Mchose/` 下按型号写死的 `Model ==` / `ProductId == 0x` 分支，并检查 0x1015/0x1017 与 keyboard-v3 flags。 |
| `import-mchose-runtime.py` | **MCHOSE 运行时 JS 事实提取**（纯标准库）：从本地 `main-*.js` 只提取协议名、命令、reportId、usagePage、PID 列表与 productKey，输出带 URL/版本/SHA256 的事实 JSON；不把完整 JS 入库。 |
| `make-app-icon.py` | **程序图标生成器**（纯标准库，无需 Pillow）：解析式绘制绿色圆角方块 + 白色闪电，超采样抗锯齿，输出 `src/VigilWatt.App/Assets/VigilWatt.ico`（16~256 共 9 档）。`--preview x.png` 出一张放大预览图便于肉眼比对。**改图标配色/字形改这个脚本后重跑即可，不要手改 .ico** |
| `import-mchose-images.py` | **迈从键盘全量产品图导入**（纯标准库）：下载官方 `cardList.json`，按型号/PID 分组，默认只下载缩略图并写入项目 `src/VigilWatt.App/Assets/device-images/mchose`；`--with-full` 才额外下载整机图到 `%LOCALAPPDATA%\VigilWatt`，`--debug-data-dir` 可同步到 Debug 数据目录 |
| `import-logitech-images.py` | **罗技办公线产品图导入**（读本机 Options+，不联网）：`devices.json` 按 `displayName` 归一化分组，从 `depots/*/logioptionsplus/thumbnails` 复制主图到 `Assets/device-images/logitech`，`--model "MX Master 3S"` 只导单型号，`--dry-run` 只统计。需要 Pillow 才会缩到 300px 宽（缺则原样复制，体积约 22MB）。Options+ 只管办公线，G 系列不在这个源里，见 `docs/project/device-images.md` §7 |
| `import-openmouse-images.py` | **罗技 G 系列产品图导入**（下载 `img.openmouse.app`，需 Pillow）：补 Options+ 不覆盖的游戏线，16 个 G / PRO 型号，裁掉透明边距后统一 300 长边（原始 6.17MB → 0.63MB）。映射表是 OpenMouse 名字正则的反推结果，`displayNames` 需真机核对后补变体；MX 系列不重复导入。来源与版权说明见 `docs/project/device-images.md` §7.5 |
| `import-rapoo-images.py` | **雷柏全量产品图导入**（下载官方 AHUB 2.0 主包，需 Pillow）：按 `hardware.productId` 取 `ui.assetsDir/colors`，下载 `<assetsDir>/thumb_<key>.png`，裁透明边距后统一 280 长边，写入 `Assets/device-images/rapoo`。只导 `implementation != none` 的 96 款 / 296 色；Ace 68 Turbo 官方 404、V700diy-75 LRV 无配色，跳过。`--source-js` 可读本地主包，`--models` / `--max-edge` / `--only-default-color` / `--clean` / `--dry-run` 见脚本头。来源与结果见 `docs/project/device-images.md` §7.6 |
| `import-betop-images.py` | **北通全量产品图导入**（读本机 BetopGame 2.6.2 asar，需 Pillow）：从 `/third/clientv2/img/handle_kp*.png` 与 `/images/index/t6pro_*`、`t9*` 抽图，裁透明边后统一 300 长边，写入 `Assets/device-images/betop`。当前 21 款 / 34 色 / 55 文件；`5125/5127/5145/5146/5074` 型号留空，跳过。`--asar` / `--only-model` / `--max-edge` / `--clean` / `--dry-run` 见脚本头。来源与结果见 `docs/project/device-images.md` §7.7 |
| `check-device-images.py` | **设备产品图资产校验**（纯标准库）：扫描 `Assets/device-images` 的 `manifest.json`，检查每张 `thumbnail`/`image` 是否存在、显示名是否跨型号冲突，并统计型号/配色/文件数/体积。接入新品牌或压缩图片后必须跑；退出码 1 表示有缺失或冲突 |
| `sync-device-images.ps1` | **产品图同步到远端**（需 rclone）：把本地 `Assets/device-images` 同步到 123 网盘 WebDAV 与 R2 S3 远端；`-DryRun` 只预览，`-Verify` 上传后抽样校验。凭据只从 rclone 配置/环境读取，脚本不存令牌；**由维护者手动运行** |
| `pull-device-images.ps1` | **拉取开发用产品图**（需 rclone）：新克隆默认只有 manifest，PNG 已 gitignore；从 R2 或 123 远端 `copy` 回 `Assets/device-images`，不会删除本地文件 |
| `verify-device-images-remote.ps1` | **远端产品图校验**：按 manifest 拼 URL，默认确定性抽样，`-All` 全量；检查 HTTP 200 与 PNG/JPEG/WebP 魔数，失败退出码 1。用于 123/R2 上传后验收 |
| `probe-devnode-battery.py` | **PnP 设备节点电量探针**（纯 ctypes + SetupAPI）：枚举全机节点读 `DEVPKEY_Device_BatteryLevel`。经典蓝牙耳机电量就是这么找到的（EDIFIER W820NB 挂在 HFP 网关节点上）；`--all --match X` 可 dump 匹配节点的全部属性，查任何"Windows 能看到但代码读不到"的设备属性都用它 |
| `probe-process-memory.py` | **进程内存分层采样**（纯 ctypes、只读）：按 `VirtualQueryEx` 的 `Type` 分层统计 **PRIVATE / MAPPED / IMAGE**，并附工作集、提交大小、句柄数。位置参数：`<进程名或PID> [秒数] [输出文件] [间隔秒]`。用来区分**"私有提交泄漏"（真泄漏，PRIVATE 单调涨）**与**"工作集可回收驻留"（高水位，回收后 PRIVATE 不动）**——判据见 `docs/reviews/archive/memory-growth-2026-10-12.md` §6。**注意：已提交虚拟内存总量 ≠ 任务管理器「提交大小」**，IMAGE 与文件后备 MAPPED 不计入进程提交量 |
| `check-taskbar-pill.py` | **任务栏贴片窗口探针**（纯 ctypes、只读）：打印显示器、任务栏（含 dpi/rect）与 `Shell_TrayWnd` 下的 `VigilWattTaskbarPill` 子窗口，贴片窗口 >1 时退出码 1。用来验证贴片窗口唯一性——"多一个并重叠"的判据见 `docs/dev/runtime-pitfalls.md` §16.12 |
| `parse-minidump.py` | **minidump 内存布局解剖**（纯标准库，无需 WinDbg）：解析 stream 3/4/9/12/16/17，给出进程时长、句柄/模块/线程数、dump 实抓量、分层提交（PRIVATE/MAPPED/IMAGE）与最大区域。**核心判据：dump 文件大小 ≠ 进程占用**（本机 725 MB 的 dump 里 181 MB 是 NVIDIA 驱动 DLL）。另有 FILETIME 时区坑：必须走 UTC 再本地化 |
| `probe-classic-kind.py` | **经典蓝牙设备类型信号探针**（纯 ctypes + SetupAPI）：枚举 `BTHENUM\*` 节点，打印服务 UUID（实例 ID 前缀）、`DEVPKEY_DeviceDisplay_Category`（如 `Input.Mouse`）与 ClassGuid。用来回答"这台经典蓝牙设备到底是耳机还是鼠标"，`--all` dump 全属性 |
| `test-rapou7.ps1` | 雷柏 dongle（VID_24AE）HID P/Invoke 直测。也是 build.md §7"PowerShell 5.1" 的范例：本机 Add-Type 不支持字符串插值/内联 out/可空注解，要用老式语法 |
| `probe-hid-caps.py` | **HID 接口能力探针**（纯 ctypes，只读）：`HidP_GetCaps` + `HidP_GetButtonCaps` 打出 UsagePage、IN/OUT/FEATURE 报告长度与逐条 button caps。回答"这个接口到底有没有主机→设备通道"——`OUT=0 / FEATURE=0` 即物理上无法主动查询（弱水时砂 dongle 的判据）。用法 `python probe-hid-caps.py 38FF`（参数为设备路径里的大小写无关片段，可省） |
| `probe-atk-battery.py` | **ATK / VXE（`373B`）电量通道体检**：按 PID 分组列出各接口的 usage page 与 IN/OUT/FEATURE 长度，再对 `0xFF02` 电量口只发 `docs/hardware/brands/atk.md` §2 记载的那一条查询帧 `08 04 00×14 49`（`--caps` 一帧不发，`--listen` 纯被动收帧）。用于新增机型适配：确认 PID / 产品串 / 接口形状 / 应答结构是否与老机型一致。实测 A9 Air 大师版+ 的 GEM 接收器 `0x1278` 与本体 `0x1293` 均为 17/17 且应答一致，见 atk.md §2.2 |
| `probe-bolt-battery.py` | **罗技 Bolt 电量探针**（`pip install hidapi`）：在 `046D:C548` 的 `0xFF00/0x02` 长接口上发 HID++ 请求，优先 `0x1004` Unified Battery、回退 `0x1000` Battery Status，打印百分比与充电状态。用来核对插件读数是否与官方 HUB 一致 |
| `probe-bolt-ping.py` | **罗技 Bolt 连通性探针**：同一接口发 `Root.Ping`，只看有没有回应——用来区分"设备没连、被别的进程占了会话、还是协议读错" |
| `probe-bolt-receiver-info.py` | **罗技 Bolt 接收器信息 / 配对只读探针**：在 `046D:C548` 的 `0xFF00/0x02` 长接口上先发 `Root.Ping`，再发 `0xB5/0x03`（容量）、`0x5N`（Bolt 配对）与 `0x6N`（名称）读请求，打印原始回包。用于确认接收器是否实现 HID++ 1.0 `RECEIVER_INFO`——本机 C548 实测三次均无回包，容量走目录兜底（`docs/hardware/brands/logitech.md` §1.1） |
| `probe-mojhon-battery.py` | **墨将 E2B7 电量寄存器只读探针**：只重放实录里官方助手用过的读帧 `A5 04 <reg> <cks>`（寄存器 0x04 电量+充电标志 / 0x0B / 0xFA），不做命令枚举。解出 `payload[0]`=电量%、`payload[1]`=充电标志（0x00 放电 / 0x01 充电，见 `docs/hardware/brands/mojhon.md` §6.8）。`python probe-mojhon-battery.py [轮数] [间隔秒]`。**注意写入须 65 字节、首字节 0x00**，见 §6.6 |
| `decode-frames.py` | **厂商通道帧解码器**（纯标准库）：读 USBPcap 导出脚本产出的 jsonl，按 `A5/A4/5A` 帧格式切包、逐条校验 checksum，打印「请求 → 应答」对照表。用来把抓包转成人能读的寄存器流水，见 `docs/hardware/brands/mojhon.md` §6.4 |
| `probe-vendor-passive.py` | **通用厂商页 HID 被动监听，零写入**：只打开 `usage page >= 0xFF00` 的可读接口收 input report，不发任何字节。`python probe-vendor-passive.py <VID十六进制> [秒数]`。用于判断某设备的厂商通道是否自发上报（墨将为零自发帧，据此判定为查询型协议） |
| `probe-mchose-k7-ultra.py` | **迈从 K7 Ultra 官方 Feature 只读验证**：精确匹配 `3837:1001/4150`、`5253:1021`，以及产品串含 K7 Ultra 的 `5253:1020`；要求 `0xFF01/0xFF0B`、Feature ≥21。`--yes` 后只发一条官方 `0x11/0x06`（`11 06 00×19` 取反），轮询 `GetFeature` 解析电量/充电/连接。默认只列接口，不发帧；不扫描命令、不重试写帧 |
| `probe-mojhon-wired.py` | **墨将 E2B7 双形态（2.4G / 有线）体检**：按 PID 分组列出所有接口的 usage page 与 IN/OUT/FEATURE 报文长度、报告描述符，再对厂商通道逐个发 `A5 04 04`（电量）与 `A5 04 E2`（型号标识）。`--caps` 只列能力、一帧不发。用来区分「接收器形态」与「有线直连形态」——实测两者同为 `122C`，见 `docs/hardware/brands/mojhon.md` §7.4 |
| `probe-mojhon-jitter.py` | **墨将 E2B7 链路抖动测量**（只读）：10Hz 连发 `A5 04 04`，统计丢包率、往返延迟中位/最大、最长连续应答间隔、读数变化序列。`python probe-mojhon-jitter.py [秒数] [毫秒间隔]`。实测有线 241/241 全中、往返 3ms，见 §7.4 |
| `probe-mojhon-linkwatch.py` | **墨将 E2B7 联合监控**（只读）：250ms 采一次 HID 接口集合 + 每轮一帧 `A5 04 04`，输出「USB 层 / 协议层」合并时间线。用于把"手柄断连重连"定位到具体层：接口集合变化=USB 重枚举，集合不变但无应答=仅协议掉线。实测插接收器会让有线设备断 0.5 秒，见 §7.5 |

## 约定

- **零写入原则**：协议未摸清前只做被动监听；主动写帧前先读 `docs/hardware/safety.md`（硬件安全红线）。
- Python 脚本依赖 `pip install hidapi`（HID 直测手法见 docs/hardware/debugging.md §2）。
- 脚本里的设备路径/接口号是本机实测值，换设备后以日志（按日 `app-日期.log`）的"HID 元数据"行为准。
- 排查完的脚本：能沉淀成知识的写进 `docs/`，脚本本身可删；值得留的再进索引。
