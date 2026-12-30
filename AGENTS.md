# AGENTS.md

> 给 AI 助手（以及未来的自己）的**行为规则**。开工前先读本文件，再读 `docs/project/handoff.md`。
> 项目知识在 `docs/`（入口 `docs/README.md`）；本文件只写"必须遵守的约束"，不重复知识。

VigilWatt：Windows 无线设备电量监控（WinUI 3 / .NET 8，个人自用）。不做游戏内显示、HTTP API、账号体系。

## 0. 先读什么（新会话按此顺序）

1. **本文件**——红线与约束。
2. `docs/project/handoff.md` §1 现状 / §4 这一轮要人做的事。
3. `docs/project/architecture.md`——模块边界、线程模型、数据存储；改代码前必看 §6「约定」。
4. 碰硬件协议：`docs/hardware/README.md`（分层规则与"放哪"判据）→ `docs/hardware/protocols.md`（VID:PID 对照表）。
5. 改界面：`docs/dev/ui-style.md`（颜色只表达电量状态）。
6. 全量入口 `docs/README.md`，症状速查也在那里；完整文件清单 `docs/INDEX.md`（自动生成）；面向使用者的说明在 `docs/user/user-guide.md`。

代码分三层：`VigilWatt.Core`（设备发现、BLE/HID、协议插件、历史存储、日志）、`VigilWatt.App`（WinUI 3 界面、托盘、小组件、任务栏贴片）、`tests`。品牌协议一律走 `IBatteryPlugin`——新品牌 = 新插件文件，不改核心。

## 1. git 与远程红线（最硬，无例外）

### 1.0 一句话里只认字面授权（2026-10-15 事故后加硬）

**授权范围 = 用户最新一条消息里写明的动词。** 上一轮说过「提交」、这一轮只说「发布」→ **只发布，不提交**。禁止把多轮意向合并成「顺手一起做」。

| 用户说了什么 | 允许做什么 | 禁止做什么 |
|---|---|---|
| 「发布」/「打安装包」/「出新版本」 | 本机 `dotnet publish` + `vpk pack`（可改 csproj `<Version>`、changelog 版本表、handoff §1 版本号——**仅当发版必需**） | `git commit`、任何 push / `gh` / 上传 Release |
| 「提交」/「commit」 | 征得同意后的本机 `git commit` | push；不要顺便 `vpk pack` |
| 「提交并发布」等**同一条**里写全 | 本机 commit + 本机 pack | 仍禁止远程 |
| 「推送」/「上传 Release」等**明确**远程词 | 仅维护者手动执行；AI 只准备本机产物 | AI 代传 GitHub/Gitee、`gh`、网页、token |

「发布」**永远不等于**推 GitHub。没有「推送」二字就不要碰远程——哪怕刚打完包、哪怕用户正在高兴。

**发布上传始终由维护者手动完成**：GitHub Releases 是主下载源，Gitee Releases 是镜像备份。即使消息里出现「上传」，AI 也只做到本机 `dotnet publish` / `vpk pack`，不执行任何上传。

### 1.0.1 含糊指令：禁止猜测，必须先问（强制）

指令**不够直白**时（一词多义、缺宾语、像「弄一下」「处理好」「同步一下」「更新一下」「发一下」、或既像提交又像打包），**停下来用一句话问清要做什么**，等用户确认后再动。**禁止按「最常见理解」或「顺手帮忙」自行选动作。**

对 **git / 远程 / 发版** 尤其如此：只要吃不准是提交、打包、推送、改版本号里的哪一种（或几种），**先列选项问用户**，不要先执行再解释。

能直接对照上表、动词唯一且无歧义的（例如只写「打安装包」「git commit」「推送到 origin」）才可直接做。

### 1.1 其它 git 约束

- **未经用户明确确认，不得执行任何 git 写操作**：`commit` / `merge` / `rebase` / `reset` / `checkout` / `branch` / `tag` / `stash` / 改 remote。（用户刚说「撤销提交」则该次 `reset` 算已授权。）
- **未经用户明确指示，禁止操作远程 GitHub**：推送、删除远程分支或 tag、创建或删除 Release、上传安装包、改仓库设置或权限。`git push`、`gh`、网页、token 都算。
- 提交和发布只在本机：`git commit` 不推送；`dotnet publish` / `vpk pack` 只写本机 `publish/` 和 `dist/`。
- 只读命令可自由执行：`status` / `log` / `diff` / `show` / `blame` / `ls-files`。
- 要提交时：先说清"改了什么、打算怎么提交"，等用户同意再动。
- 确认后：提交信息**从简**；一轮改动（哪怕跨几个主题）**合并成一个提交**，不拆分。
- 中文提交信息先写文件，再 `git commit -F <文件>`（避免 Git Bash 传中文乱码）。

### 1.2 AI 贡献署名（不扩大 §1.0 / §1.1 的操作授权）

**适用于所有 AI 开发工具**（本地 IDE、CLI、云端 Agent、GitHub App 等），不绑定模型、厂商或执行环境。署名用于记录真实开发贡献，不代表登录、签名、法律作者身份或维护者授权。

#### 1.2.1 统一规则

- AI 实质参与并被采纳的代码、测试、文档编写、修复、重构，应在相应提交中明确署名。仅咨询、未采纳的审查建议、简单补全/格式化、生成提交消息或代执行 Git 命令，不单独计为实质贡献。
- 默认保留实际 Git Author / Committer 与原社区贡献者署名；AI 作为共同作者，在提交消息末尾空一行后写 `Co-authored-by: 名称 <已核实邮箱>`。参见 [GitHub 共同作者规范](https://docs.github.com/en/pull-requests/how-tos/commit-changes/creating-a-commit-with-multiple-authors)。
- 每个实际参与且身份已核实的工具独立一行，同一身份只保留一条；多个工具实际贡献可并列。按工具身份而非底层模型署名（例如 Cursor 使用 Claude 模型，不自动再署名 Claude Code）。同一工具换模型、换环境不重复计名。
- 优先保留工具原生且正确的 Git 署名，包括云端 Agent 已作为 Author 的情形；不要重复添加自身共同作者、覆盖人类作者，也不要用第三方集成 Bot 假冒工具本身。若工具原生署名无法关联 GitHub，按下表和验证规则处理，不直接猜邮箱。
- 对尚无可靠 GitHub 身份或无法确认邮箱归属的工具，使用提交尾注 `AI-Assisted-by: 工具名`，也可在 PR 说明实际贡献；这是透明记录，不是 GitHub 共同作者关联，不应声称已计入 Contributors。

#### 1.2.2 工具身份登记（可扩展）

统一采用已核对的工具原生邮箱或 [GitHub ID-based noreply 格式](https://docs.github.com/en/account-and-profile/reference/email-addresses-reference#your-noreply-email-address)。以下登记区分本仓库实测与尚待首次真实贡献验证的候选身份；**并非要求在每次提交中写入整张表**。

| 工具 / 身份 | GitHub 账户（可核对 ID） | 共同作者尾注 | 关联验证状态 |
|---|---|---|---|
| OpenAI Codex | [codex](https://github.com/codex)（[ID 267193182](https://api.github.com/users/codex)） | `Co-authored-by: Codex <267193182+codex@users.noreply.github.com>` | 本仓库提交详情已验证 |
| Anthropic Claude / Claude Code | [claude](https://github.com/claude)（[ID 81847](https://api.github.com/users/claude)） | `Co-authored-by: Claude <81847+claude@users.noreply.github.com>` | 公开身份及[署名示例](https://github.com/thejaustin/ShizukuPlus/blob/master/AI_ATTRIBUTIONS.md)已核对，待本仓库验证 |
| Cursor | [cursoragent](https://github.com/cursoragent)（[ID 199161495](https://api.github.com/users/cursoragent)） | `Co-authored-by: Cursor <199161495+cursoragent@users.noreply.github.com>` | 公开身份及[署名示例](https://gist.github.com/aarroxellas/a8fcfe06c25a94fa379f60b6dc521798)已核对，待本仓库验证 |
| GitHub Copilot（适用此 Bot 的场景） | [copilot[bot]](https://api.github.com/users/copilot%5Bbot%5D)（ID 167198135） | `Co-authored-by: Copilot <167198135+copilot[bot]@users.noreply.github.com>` | 公开身份已核对，待本仓库验证；[云端 Agent](https://docs.github.com/en/copilot/how-tos/copilot-on-github/use-copilot-agents/manage-and-track-agents) 优先保留原生署名 |
| Google Gemini Code Assist（对应 GitHub App 时） | [gemini-code-assist[bot]](https://api.github.com/users/gemini-code-assist%5Bbot%5D)（ID 176961590） | `Co-authored-by: Gemini Code Assist <176961590+gemini-code-assist[bot]@users.noreply.github.com>` | 公开身份及[署名示例](https://github.com/google-gemini/gemini-cli/discussions/11447)已核对，待本仓库验证 |
| Gemini CLI / Antigravity、Windsurf、Devin、OpenCode、Qwen Code、WorkBuddy、ZCode 及其他工具 | 按实际产品核实 | 未核实前使用 `AI-Assisted-by: 工具名` | 待登记；不得借用其他产品或模型身份 |

新工具接入：优先查厂商官方说明、GitHub 账户和实际原生提交署名；交叉核对账号归属、账户 ID 与邮箱。公开示例仅作为辅助证据，不等于厂商官方确认。取得可信证据才使用对应共同作者尾注，并按既有授权流程补充登记；无法核实时继续使用透明记录。产品或 Bot 身份有区别时分开登记，不凭名称推断。

#### 1.2.3 提交与验收

- 提交前核对实际贡献、完整提交消息、原作者与尾注；本地可用 `git interpret-trailers --parse` 检查格式。提交后用 `git show -s --format=fuller HEAD` 或 GitHub 提交详情复核；首次使用候选身份时确认 GitHub 是否关联到预期账号，未关联则记录并重新核实，不伪称通过。
- PR 合并遵循 §1.1 和 §3 的既有规则，保留原提交及真实署名；不得为署名改写历史。仅在既有规则允许的 squash 场景中保留全部真实共同作者尾注，不以本节放宽社区贡献合并约束。
- 首次进入默认分支后核对 GitHub Contributors；账号关联成功不等于榜单必然立即显示。不得补造历史、制造空提交、虚增贡献次数或替未实际参与的工具署名。


## 2. 代码注释

- 严格按 `docs/dev/comment-style.md`。注释只回答"**为什么**"，且只在不写就会踩坑时才写。
- "是什么 / 曾经怎样 / 怎么验证的 / 帧长什么样" 一律进 `docs/`，代码里只留指针。
- `src/` 下每个 `.cs` 的主要类型，类头用文件头：贴在类型声明正上方（`using` 与 `namespace` 之后）。「功 能：」写一句话职责；下一行是创建时间 `yyyy/MM/dd HH:mm:ss`（月、日补零）和当时的 Windows 用户名。why 最多再加一行，类头仍 ≤ 5 行。格式见 `docs/dev/comment-style.md` 的文件头一节。
- 硬配额：**类头 ≤ 5 行、方法/属性 ≤ 2 行、字段 ≤ 1 行**。超了说明内容该进 `docs/`。
- 注释引用的 `docs/xxx.md §y` 必须指向真实存在的小节。

## 3. 动代码前

- 先读 `docs/project/handoff.md`（会话快照）+ 相关专题文档；冲突时以专题文档为准。
- 接新厂商 / 新型号 / 新协议前，先加载 [厂商接入 Skill](.agents/skills/vigil-watt-vendor-onboarding/SKILL.md)；Skill 只编排流程，规范仍以 [新厂商接入流程](docs/dev/vendor-onboarding-process.md) 等专题文档为准。
- **设备验证状态只维护在 `docs/hardware/support-matrix.md`。** `README.md`、`handoff.md`、`protocols.md` 只链接，不复制状态表；新增或升级设备时先改矩阵，再改品牌文档。
- **`handoff.md` 与 `changelog.md` 不许再写长。** 协议、坑、流程进专题文档，这两份只留指针。
  - `handoff.md` 只改 §1 现状和 §4 未完成待办。不追加本轮经过，不保留已完成待办，不抄发布过程。**全文超过 120 行，先删历史再写。**
  - `changelog.md` **只保留当月条目，全文上限 250 行**：按日期追加，每条一两句（改了什么、为什么），不记构建结果、打包耗时、文件清单；发版只在文末版本表加一行；单日超过 15 行说明细节该进专题文档。**跨月时跑 `python scripts/archive-changelog.py`** 把整月搬进 `docs/project/archive/` 下按月的 `changelog-YYYY-MM.md`（只搬不改，幂等，别手工搬）。`check-doc-health.py` 会拦「超 250 行」「残留旧月份」「归档没人引用」。
  - `docs/dev/runtime-pitfalls.md` 已拆成**索引页**：每个 `§N` 保留稳定标题、一句话结论和分册链接，正文按主题放 `docs/dev/runtime-pitfalls/` 下。代码与其它文档按 `runtime-pitfalls.md §N` 引用了几十处，**不要改编号**；索引页超过 280 行就是把正文又写回来了。`check-doc-health.py` 会拦。
  - `docs/reviews/BACKLOG.md` 只留 `open` / `doing`，每条一行。关闭后立刻挪到 `docs/reviews/archive/BACKLOG-CLOSED.md`，编号不复用。调查过程写审查报告或专题文档。**全文超过 120 行，先挪已关闭的再写。**
- **UI 改版：先出方案，用户确认后再改代码。**
- 硬件写入类改动：先读 `docs/hardware/safety.md`（零写入原则、写入闸门；各插件开关现状见其 §3.1）。
- 改读数过滤器 / 帧解析 / 历史库后，**必须重跑单测**。
- 动代码前对照 `docs/dev/review-standard.md` 的 R 清单；**审查发现的未修项在 `docs/reviews/BACKLOG.md`**（唯一载体）。
- **收进社区贡献：署名先带进来，再补两处记录。**
  - **署名三处都要保留**：① git 作者——用 `git merge --no-ff` 保留原提交，不改 author、不 squash；必须 `cherry-pick` 或按文件摘取子集时，用 `--author`，并把原 PR 号写进提交信息。② `src/` 文件头的「时间 + 用户名」保持贡献者本人（格式见 `docs/dev/comment-style.md` §7）；接手大改另起一行注明维护者，**不覆盖**原署名。③ 文档两处见下。
  - `CONTRIBUTORS.md` 按人加一行（用户向，只写"谁做了什么"、关联 PR）；贡献者自己写的行若留了「待合并」这类占位，合并时换成 PR 链接。
  - `docs/project/contributions.md` 记这个 PR 收了什么、**没**收到什么、是否本机复测。

## 4. 构建与测试

- 必须用 **.NET 8 SDK**（机器上只有运行时时：`winget install Microsoft.DotNet.SDK.8`）。
- 构建：`dotnet build VigilWatt.sln -c Debug`
- **AI 不要自己构建或跑测试，直接把命令原文交给用户**（2026-11-27 用户定）。用户要编译/运行时，
  回复里给可复制的标准命令，由用户在自己的终端执行。理由：沙箱内构建会占住 App 输出目录的
  `VigilWatt.Core.dll`（`MSB3027`/`MSB3021`）、vstest 连不上 testhost；需要提权的操作（`icacls` 等）
  在 AI 会话里必然失败，反复换工具重试只会浪费时间。不要换 `OutDir`/`BaseOutputPath`、复制产物或其它绕行。
  见 `docs/dev/build.md` §0。
- 运行：从 `src\VigilWatt.App\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\` 启动。
  必须用 **sln** 构建（产物在 `bin\x64\...`），直接构建 csproj 的产物在 `bin\...`，不要混用。
- **Debug 构建的数据目录在 `bin\x64\...\win-x64\data\`**（`AppPaths` 用 `#if DEBUG` 分流，Release 才用
  `%LOCALAPPDATA%\VigilWatt`），所以直接从 `bin` 双击就能跑，不碰用户目录、也不与正式版抢配置。
- **exe 必须保持 Medium 完整性级别**：若构建目录带 `Low` 标签，重建的 exe 会继承它，进程变 Low IL 后
  写不进 `%LOCALAPPDATA%`/`HKCU\Run`、`Shell_NotifyIcon` 失败（没托盘、贴片跑到原点）。构建流程**不再自动修**
  （该自动化在普通终端恒失败，2026-11-27 移除）：先 `icacls <exe> | findstr Mandatory` 确认，再由维护者在
  **管理员终端**执行 `icacls <exe> /setintegritylevel Medium`。见 `docs/dev/runtime-pitfalls.md` §20。
- 测试工程通过 ProjectReference 消费正式 Core 程序集（`net8.0-windows10.0.19041.0`、x64），仅保留 App 6 条 / ProtocolCapture 3 条源码链接，Core 类型与生产资源不复制编译。测试：`dotnet test src/tests/VigilWatt.Core.Tests/VigilWatt.Core.Tests.csproj -c Debug -p:Platform=x64 --no-build --filter "FullyQualifiedName~<类名>"`
- 发布：`dotnet publish src/VigilWatt.App -c Release -p:Platform=x64 -o publish`
  发布前确认没有实例在运行——exe 被占用会导致 `MSB3027` 构建失败。

## 5. 不要碰

- 构建/发布产物：`bin/`、`obj/`、`publish/`、`dist/`（均已 gitignore）。
- 助手元数据目录：`.workbuddy/`、`.workbuddy-ai/`、`.zcode/`（已 gitignore，**规则写这里等于没写**）。
- `.vpk-gitee-token`（Gitee 发布令牌，已 gitignore，绝不入库）。`publish-gitee.ps1` **自己不读文件**，
  由维护者读进 `$env:GITEE_TOKEN` 后手动运行，见 `docs/dev/build.md` §8。
- **发布上传由维护者手动完成**：GitHub Releases 是主下载源，Gitee Releases 是镜像备份，两处资产保持一致。
  AI 只做本机 `dotnet publish` / `vpk pack`，**不执行任何上传**（`gh`、网页、token、`git push` 都不碰）。
- 仓库根不放临时文件；一次性调试脚本放 `scripts/`，并补 `scripts/README.md` 索引。

## 6. 静默失败的两个坑（必记）

- XAML 里写了不存在的属性（如 `NumberBox` 的 `Min`，应为 `Minimum`）会让 XamlCompiler **静默崩溃**（`MSB3073`，无任何报错输出）。
- 项目目录下不能有多余的 `.xaml`（会被自动 glob 成编译项）。

其余坑见 `README.md` 末尾"最常踩的几条速记"与 `docs/dev/`。

## 7. 沟通

- 中文交流，文档中文；界面只中英文。

## 8. 审查（提交前必过三条）

- **L0 机械层**：构建 `0 警告 0 错误`；改了帧解析 / 读数过滤 / 历史库 / 离线判定必须重跑对应测试类
  （用 `--no-build --filter "FullyQualifiedName~<类名>"`；沙箱内全量 `dotnet test` 会卡住，沙箱外可全量，见 `docs/dev/build.md` §0 / §4.1）。
- **改了 `docs/` 下任何文件**：跑 `python scripts/check-doc-links.py` 与 `python scripts/check-doc-health.py`，要求 0 坏链、0 无效小节锚点、0 表格断裂、0 孤儿文档/编号错误（后者还查 changelog 的 250 行预算与按月归档）。
- **L1 自查**：碰了红线区域（硬件写入 / 状态模型 / 线程 / 资源释放 / 异常）就对着 R 清单过一遍，
  标准见 `docs/dev/review-standard.md`。其中 **R2「插件必须继承 `BatteryPluginBase`」** 是历史事故的唯一成因，无例外。
- **发现必须进 `docs/reviews/BACKLOG.md`**——只写在审查报告或 changelog 里等于没记。报告只承载证据与推理。

## 9. 设置页只列品牌（不列具体型号）

- 设置页的插件开关是**品牌级**开关，**中英两名都必须有**：主标题 `DisplayName` 写中文（`"北通"`），
  副标题 `DisplayNameEn` 写英文（`"BETOP"`）。只给中文或只给英文都不合格。
- 标题不带型号、不带品类：是 `"北通"`，不是 `"北通手柄"`；是 `"高斯"`，不是 `"GANSS GS3104T-Pro 2.4G"`。
- 具体型号是**扫描期产物**：由插件的 `BuildDisplayName` 识别，只出现在设备列表 / 托盘 / 历史里。设置页不关心用户插的是哪个型号。
- 一个品牌接多个型号（迈从键+鼠、罗技键鼠）时，设置页仍然只有**一行**开关，型号差异在插件内部消化。
- 一行只有两样东西：**中文名 + 英文名**。不挂品类、协议、通道——那些是扫描结果或能力细节，不进设置页。

- 设备展示遵循 [新厂商接入流程](docs/dev/vendor-onboarding-process.md) 的命名规则。保留协议原名、历史键与图片匹配输入，禁止用本地化名称作设备键。

## 10. 协议数据化：硬编码红线

- **帧偏移、VID/PID、充电码映射、协议名字符串**只允许出现在 `Plugins/Protocol/` 的规格类型与
  `Plugins/<品牌>/specs/*.protocols.json`、`Plugins/<品牌>/*-catalog.json`。插件代码里不许再写。
- 新增设备/新协议**先改 JSON**（写法见 `docs/dev/protocol-json.md`）；只有"新的判断或状态逻辑"
  才写 `codeFamily` 指向的 C# 族。
- 例外只限**协议流程本身**（握手顺序、会话状态机、校验和算法），且要在提交说明里写一句理由。
- 新增/修改插件 C# 后跑 `python scripts/check-protocol-hardcode.py`；在 `Plugins/Protocol/` 之外
  新增 VID/PID、report ID、帧偏移、码表、协议名或查询 hex 即失败，例外必须显式标记并审查。
- 改了 JSON 必须跑 `dotnet test --no-build --filter "FullyQualifiedName~Rapoo"`：真机帧用例会挡住偏移写错。

## 11. 产品原则：只读设备状态

**VigilWatt 是外设状态监控软件，不是外设配置管理软件。** 任何新功能、PR 和架构调整都必须遵守以下约束。

### 11.1 核心原则

- 只读取设备状态，**不修改**设备状态。
- 只解析、展示和记录设备上报的信息。
- 不提供 DPI、回报率、灯光及其他设备配置的修改功能。
- 不实现设备配置写入接口或控制功能。
- 不发送用于修改设备配置的 HID Output / Feature Report。
- 必要的主动查询仅允许用于获取设备状态，且不得产生设备配置变更。

### 11.2 数据原则

- 优先使用设备主动上报的数据。
- 区分设备真实上报值、厂商 SDK 返回值和系统估算值。
- 明确标记数据来源、可信度和更新时间。
- 未验证的能力保持 `Unverified`，不根据设备理论规格推断。
- 不将估算值伪装成设备实际配置值。

### 11.3 架构原则

- `Capability` 只描述**已经实现并验证**的只读能力。
- 不设计设备配置写入、修改或控制抽象。
- 协议适配以只读解析为边界。
- 新增厂商支持不得突破只读原则。

硬件层的落地细节（零写入原则、写入闸门）见 `docs/hardware/safety.md`。
