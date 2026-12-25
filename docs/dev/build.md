# 构建与环境坑

全部实踩于 2026-10-04~05，2026-11-19 补 Codex 沙箱限制；特征大多是"静默失败"。机器：Windows 11 x64（26200），.NET 8 SDK 8.0.425（winget 装的，机器原本只有运行时）。

## 0. Codex 沙箱：构建和测试必须在沙箱外执行

**这是当前 AI 开发环境的第一条规则。** 在 Codex 沙箱内跑标准命令会出现两类假故障：

1. `dotnet build VigilWatt.sln -c Debug`：解决方案级 restore 可能静默失败；即使加 `--no-restore`，
   复制 `VigilWatt.Core.dll` 到 App 输出目录时也会报 `MSB3027` / `MSB3021`。
   持有文件的是**沙箱宿主进程**，不是 `VigilWatt.App.exe`，沙箱内看不到、也不该去杀。
2. `dotnet test ...`：vstest 在 90 秒内连不上 testhost，报“测试运行已中止”。
3. `dotnet test ...` 启动 testhost 后立刻报 `Win32Exception (5)`，栈在
   `OpenProcess` → `EnsureWatchingForExit` → `SetParentProcessExitCallback`：
   工作区目录带 Low 完整性标签，NuGet 拷出的 `testhost.exe` 继承了它；testhost 启动后要
   `OpenProcess` 父进程，Low IL 会被拒绝。这不是测试断言失败，也不是缺运行时。

**正确做法**：申请沙箱外执行权限，然后原样运行标准命令：

```powershell
dotnet build VigilWatt.sln -c Debug
dotnet test src/tests/VigilWatt.Core.Tests/VigilWatt.Core.Tests.csproj -c Debug -p:Platform=x64 --no-build --filter "FullyQualifiedName~<测试类名>"
```

**不要**为了绕过沙箱去改 `OutDir` / `BaseOutputPath`、复制测试产物到工作区外、或反复重试。
不要改工作区目录本身的标签，也不要用 `--arch x64`、`.runsettings` 或改 SDK 目录里的
`testhost.exe.config` 绕，这些都不解决 Low IL。

`testhost.exe` / exe 若确为 Low IL，在**管理员终端**执行
`icacls "<文件路径>" /setintegritylevel Medium` 提回；普通终端缺 `WRITE_OWNER`，必然失败（退出码 5）。
2026-11-27 已删除 `RestoreTestHostIntegrityLevel` / `RestoreExeIntegrityLevel` 两个构建目标，以及
`run-app.ps1` 里的同类调用——它们依赖提权，普通终端恒失败，只产出警告噪音。见 `runtime-pitfalls.md` §20。

2026-11-19 已验证沙箱外标准命令 `dotnet build VigilWatt.sln -c Debug` 一次成功，**0 警告 0 错误**。
2026-11-24 已验证：`testhost.exe` 为 Medium 时全量测试 **1982 通过 / 1 跳过 / 0 失败**。

## 1. XamlCompiler 静默崩溃（最阴的坑）

**症状**：`dotnet build` 报 MSB3073（退出码 1），XamlCompiler.exe 崩溃，**没有任何报错内容**——不写 output.json、不进事件日志，错误列表全空。

**根因**：XAML 里写了控件上不存在的属性。实例：`NumberBox` 用了 `Min`/`Max`（正确是 `Minimum`/`Maximum`）。

**排查法**：二分注释各页面 XAML 定位文件；确认文件后逐属性核对。改完 XAML 属性名后 pass1 挂了，优先怀疑属性名。

## 2. 双输出路径，容易跑旧二进制

- 直接 `dotnet build src/.../xx.csproj` → 产物在 `bin\Debug\...`
- `dotnet build VigilWatt.sln`（Platform=x64）→ 产物在 `bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\`

**规则：始终用 sln 构建，产物在 `bin\x64\...\win-x64\`**。跑错目录会拿着旧 exe 验证半天新代码，浪费一小时还得出错误结论。
Debug 构建的数据目录就在该目录下的 `data\`，直接双击即可运行，见 §3.1。

## 3. 应用运行时锁 DLL

构建前先确认没有 `VigilWatt.App.exe` 在运行，否则会报 MSB3021/3027 文件被占用。
如果沙箱内看不到占用进程、`Get-Process` 里也没有 VigilWatt，那是沙箱宿主句柄，不是应用实例：
按 §0 申请沙箱外权限重跑，**不要**换输出目录或强杀未知进程。

### 3.1 运行 Debug 版：数据就在 exe 旁边

**Debug 构建的数据目录是 `bin\x64\Debug\...\win-x64\data\`**，不是 `%LOCALAPPDATA%`。
`AppPaths.ResolveRootDir()` 用 `#if DEBUG` 分流：Debug 取 `AppContext.BaseDirectory\data`，
Release 再分两档——**便携版取解压根目录的 `data\`**（Velopack 便携包根目录带 `.portable` 标记，
exe 在 `<root>\current\` 下），安装版才取 `%LOCALAPPDATA%\VigilWatt`（issue #81）。这是 .NET 开发的常规做法，好处是：

- 开发版与正式版各用一份 `settings.json` / `history.db` / `logs`，互不覆盖、历史不互相污染；
- 不往用户目录写东西，卸载/清理只要删 `bin`；
- 想从干净状态开始，删掉 `data\` 再启动即可。

所以**直接从 `bin` 双击就能跑**，不用复制、不用设环境变量：

```
src\VigilWatt.App\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\VigilWatt.App.exe
```

`data\` 已被 `.gitignore` 的 `bin/` 规则覆盖，不会进仓库。

**`VIGILWATT_DATA_DIR` 仍然可用**，优先级最高（`AppPaths.DataDirVariable`），非法路径会自动退回：

```powershell
$env:VIGILWATT_DATA_DIR = "D:\VigilWattData"
```

**`scripts\run-app.ps1`** 是个薄封装：结束运行中实例（不然锁 DLL）→ 启动。

```powershell
powershell -File scripts\run-app.ps1          # 直接从 bin 启动
powershell -File scripts\run-app.ps1 -Copy    # 兜底：复制到 C:\VigilWattRun 再启动
```

`-Copy` 只在"从工作区启动仍被环境限制"时才需要，原因见 `runtime-pitfalls.md` §20。

**便携版是干净的一份**：数据只认解压根目录的 `data\`，不复制、不迁移 `%LOCALAPPDATA%` 里的旧数据。1.3.1 及以前便携版误写到了用户目录（issue #81），那些旧数据留在原处不会自动搬——需要的话自己拷到 `<解压根目录>\data`。解压到只读位置（如 Program Files）时自动退回 `%LOCALAPPDATA%`，不会因为写不进去而启动失败。

**注意**：单实例互斥量 `VigilWatt_SingleInstance` 是全局同名的，正式版在跑时开发版会直接退出。
这是有意的——两边同时抓 HID 会互相抢设备。

## 4. 发布

```
dotnet publish src/VigilWatt.App -c Release -p:Platform=x64 -o publish
```

self-contained（含 Windows App SDK 运行时），约 102MB，无需安装任何依赖。产物落在仓库根 `publish/`（已 gitignore）。sln 的 GUID 是手写的，VS 能正常打开。

**发布位只有这一个**：仓库根 `publish/`。2026-10-06 目录重整时曾迁到过 `src/publish/`，但打包脚本 `scripts/build-installer.ps1` 一直用仓库根，2026-10-09 统一回仓库根——`changelog.md` 里残留的 `src/publish` 是历史流水账，不要照着它改回来。

**坑：Release 发布必须开 `AllowUnsafeBlocks`**（2026-10-08 实踩）。`dotnet publish -c Release` 时 WinRT AOT 源生成器（`WinRTAotSourceGenerator`）会生成 `obj\...\intermediatexaml\WinRT.SourceGenerator\...\WinRTGenericInstantiation.g.cs`，内含 `unsafe` 代码；工程若没开 `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`，就会刷一屏 `error CS0227: 不安全代码只会在使用 /unsafe 编译的情况下出现`，并连带 XamlCompiler 报 `error MSB3073 ... XamlCompiler.exe 已退出，代码为 1`。

**别被 MSB3073 带偏**——它的表象和 §1「XAML 属性名写错」一模一样，但这里根因是**编译选项缺失**：XamlCompiler 的 pass1 中间项目编译失败，才以退出码 1 收场。判别法：错误列表里**先有 CS0227**（在 `WinRTGenericInstantiation.g.cs` 上）就是本坑；只有 MSB3073、没有任何 CS 错误才是 §1。

Debug 构建不启用该生成器，所以**只有 Release 打包时暴露**（`dotnet build -c Debug` 一直 0 错误，容易误判成"工程没问题"）。已在 `VigilWatt.App.csproj` 加好该项。

### 4.1 测试

```
dotnet test src/tests/VigilWatt.Core.Tests/VigilWatt.Core.Tests.csproj -c Debug -p:Platform=x64 --no-build --filter "FullyQualifiedName~<测试类名>"
```

**优先在沙箱外执行**（见 §0）。沙箱内 vstest 会连不上 testhost；这不是代码问题，也不是缺运行时。

xUnit 项目（`net8.0-windows10.0.19041.0`、x64），通过 `<ProjectReference>` 消费正式 `VigilWatt.Core` 程序集；只保留 App 6 条与 ProtocolCapture 3 条纯逻辑 `<Compile Include>`，不再链接或重复嵌入 Core 源码/资源。Core 的内部类型由 `InternalsVisibleTo("VigilWatt.Core.Tests")` 提供给测试，生产资源只随 Core 程序集输出。
**测试边界现在是正式 Core 程序集**：Core 类型、插件发现与嵌入资源都由同一份 `VigilWatt.Core.dll` 提供；新增纯逻辑随 Core 编译即可被测试直接引用，不再维护 Core 文件链接清单。结构一致性由 `python scripts/check-test-architecture.py` 守住（见 `docs/dev/review-standard.md` R8）。类型重复检查仅比较 Core 业务类型，排除编译器生成的辅助类型；插件发现与资源保留既有最低回归基线，新增插件和资源自动纳入检查，不锁定总数。

**绝不要并行跑 `dotnet build` 和 `dotnet test`**：会抢 `bin/` 锁，构建报 MSB4166 被掐死、测试吐假的"测试主机进程崩溃"。

## 5. NuGet 版本降级链

引入 System.Drawing.Common 时曾报 NU1605：H.NotifyIcon 的依赖链要求 ≥9.0.1，显式引用 9.0.1 解决。

**2026-10-09 修正**：H.NotifyIcon 早已整个移除（托盘改纯 Win32，见 runtime-pitfalls §5），这条约束不复存在。
而 9.0.x 是 .NET 9 代的包，会带入 `System.Private.Windows.Core`，后者要求 `System.Collections.Immutable` /
`System.Reflection.Metadata` 的 **9.0.0.0**，与 .NET 8 ref pack 的 **8.0.0.0** 冲突 → 每次构建报 MSB3277 ×2。
已改为 **8.0.7**（与 net8.0 同代，依赖只有 `Microsoft.Win32.SystemEvents`）。托盘图标只用 GDI+ 基础 API，8.0 完全够。

**查这类"版本冲突"警告别等完整构建**：WinUI 全量构建本机要 8–10 分钟，而 MSB3277 源于依赖图——
直接看 `src/VigilWatt.App/obj/project.assets.json` 里该包的版本，以及根因包（如 `System.Private.Windows.Core`）
是否还在，几秒就能定性。

## 6. 输出目录里的 88 个语言文件夹（.mui 语言包）

**症状**：`bin`/`publish` 下出现 `af-ZA`、`de-DE`、`fr-FR`… 共 88 个语言目录，各含 2 个 `.mui` 文件（WinUI XAML 框架的多语言 UI 字符串）。

**来源**：`WindowsAppSDKSelfContained=true` 时，`Microsoft.WindowsAppSDK.SelfContained.targets` 的 `AddMicrosoftWindowsAppSDKPayloadFiles` 把 WindowsAppRuntime MSIX 解包并**全量**拷贝，`.mui` 在其中。注意它们不走 .NET 卫星程序集管道，`SatelliteResourceLanguages` 属性管不到。

**解法**（已加在 VigilWatt.App.csproj）：官方排除口 `MicrosoftWindowsAppSDKFilesExcluded`，自定义 Target `TrimWinUiMuiLanguages`（BeforeTargets=AddMicrosoftWindowsAppSDKPayloadFiles）把白名单（en-us/zh-CN/zh-TW）以外的 .mui 塞进去。改白名单时同步改 `MuiLanguagesToKeep` 属性和 `_MuiKeep` 的显式路径。

**两个坑**：
1. `$(MicrosoftWindowsAppSDKMsixContent)` 属性**不带尾反斜杠**，glob 拼接要自己补 `\`（`...MsixContent)\**\*.mui`），漏了会匹配到 0 个文件、排除静默失效——诊断用 `@(_MuiAll->Count())` 消息打印计数；
2. 该拷贝是 `PreserveNewest` 只增不减，加过滤后要**手动清一次旧输出目录**才干净。

## 7. 临时 PowerShell 测试脚本只能用 C# 5

本机 PowerShell 5.1 的 `Add-Type` 不支持：字符串插值 `$"..."`、`out var`/`out uint x` 内联声明、`string?` 可空注解。写 P/Invoke 测试脚本（如 scripts/test-rapou7.ps1）要用老式语法：先声明变量、string.Format/拼接。**更省事的替代：`pip install hidapi` 用 python 直接测 HID**（见 debugging.md）。脚本一律放 `scripts/`（见 scripts/README.md）。

## 8. 安装包（Velopack）

2026-10-06 接入。一条命令出安装包：

```
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
```

脚本做的事：taskkill 运行中实例 → `dotnet publish`（Release x64，同 §4）→ 读发布 exe 的 FileVersion 当包版本（截成 3 段，vpk 不收 4 段）→ `vpk pack`。产物在 `dist/`：

- `VigilWattApp-win-Setup.exe`：安装包（**仅当前用户**、无 UAC、装到 `%LocalAppData%\VigilWattApp`，自动建桌面+开始菜单快捷方式、写卸载条目）
- `VigilWattApp-win-Portable.zip`：绿色免安装版（vpk 顺带生成）
- `VigilWattApp-*-full.nupkg`、`RELEASES`、`releases.win.json`：Velopack 更新数据；发布上传时（GitHub 主下载 / Gitee 镜像）由维护者将 `dist/` 全部产物作为附件上传，确保清单引用的包都可下载
- 设备产品图：只带 `Assets/device-images/**/manifest.json`，PNG 默认一律不进包（Debug 也是，见 `docs/project/device-images-remote.md` §8）；发版前先把资产同步到 123/R2 并校验，见同文档 §7。

### 关键决策与坑

1. **packId 必须叫 `VigilWattApp`，不能叫 `VigilWatt`**。Velopack 默认装到 `%LocalAppData%\<packId>`，叫 VigilWatt 会和应用数据目录 `%LOCALAPPDATA%\VigilWatt`（settings.json/history.db/logs）撞车，升级时数据被清。脚本里有注释，改 packId 前想清楚。
2. **vpk 不指定 `--runtime` 会默认 x86**（仅警告不报错）。脚本是 x64-only 应用，传了 `--runtime win-x64`；改打包方式时别丢。
3. **同一个版本不能重复 pack**（FTL: release in channel win equal or greater）。重打同版本要先把 `dist/` 清空；
   **发新版本时不要清空**——旧版本的 `*-full.nupkg` 是 delta 的基准，留着才会自动生成
   `新版本-delta.nupkg`（2026-10-12 实测：1.0.3 → 1.0.4 的 delta 只有 **97KB**，而全量包 36MB）。
   `RELEASES` / `releases.win.json` 会同时列出新旧包，客户端自动挑 delta。
4. **PowerShell 5.1 的编码坑**：.ps1 含中文必须存成 **UTF-8 带 BOM**，否则中文注释被当 GBK 读、字符串终止符解析直接报错。改 build-installer.ps1 后确认 BOM 还在（VS Code 右下角选"通过编码保存 → UTF-8 with BOM"）。
5. **未签名**：安装/运行时 SmartScreen 可能弹"未知发布者"，点"仍要运行"即可；要消除需买代码签名证书后给 vpk 加 `--signParams`。
6. **从 bin/publish 直接跑的副本不能自更新**（Velopack `IsInstalled=false`），设置页"检查更新"会明确提示。装了的实例启动时还会**自动应用已下载的更新**（Velopack 默认行为，无需写代码）。
7. **`/releases/latest` 在"仓库一个 Release 都没有"时返回 404**（端点本身正常：有 Release 的仓库返回 200 + `tag_name`）。曾自写的 Gitee 适配器用这个端点定位最新 tag，`EnsureSuccessStatusCode()` 一撞 404 就把"没发过版"报成"检查失败"。改用内置 `GiteaSource` 后走的是 `/releases` 列表端点，空仓库返回 `[]`、视为"无新版本"，不再抛错。
8. **`publish-gitee.ps1` 有三个 Gitee 特有坑**（2026-10-14 首发 1.0.11 实踩，不真跑一次发现不了）：
   - **PowerShell 5.1 把 JSON 的 `null` 反序列化成字符串 `"null"`**（`[bool]"null"` = `$true`）。存在性判断因此把"还没有 Release"误判成"Release 已存在"，**首次发布必踩**。判据：`Invoke-RestMethod` 返回类型是 `System.String`、值是 `null`，脚本里显式归一化掉。
   - **Gitee 建 Release 只收表单参数**（`application/x-www-form-urlencoded`）。发 JSON body 返 **HTTP 400**，且响应体不说明原因。
   - **Gitee 强制要求 `target_commitish`**（Gitea/GitHub 不要求）。缺了报 `{"messages":["target_commitish is missing"]}`；脚本用 `git ls-remote` 取到的 tag 指向的 commit 填。

### 应用侧接入（已做，改这些文件时注意）

- `Program.cs`：自定义入口（csproj `DISABLE_XAML_GENERATED_MAIN` 关掉了 XAML 生成的 Main）。`VelopackApp.Build().Run()` 必须最先跑——安装/更新/卸载钩子进程带 `--veloapp-*` 参数被拉起，在这里被消费后直接退出，所以 `App.OnLaunched` 的单实例互斥不会误杀钩子进程，也不用改。
- 卸载清理：`OnBeforeUninstallFastCallback` 里调 `AutostartService.SetEnabled(false)` 删 HKCU Run 自启动残留。
- `Services/UpdateService.cs` + 关于页"软件更新"区：更新源是 Velopack **内置的 `GithubSource` / `GiteaSource`**，不是自写适配器——Gitee 的 `/api/v1` 与 `/api/v5` 返回一致（2026-10-14 实测：同仓库同键同值），而 `GiteaSource` 的 API 基址正是硬编码的 `{host}/api/v1/`，所以直接可用。**GitHub 优先，8 秒内没结果或抛错就回退 Gitee**（`ProbeTimeout`）；检查成功后源固定，delta 包必须从给出清单的那个源继续下载。两个仓库 URL 是常量，`publish-gitee.ps1` 必须与 `UpdateService` 里的 Gitee 地址指向同一个仓库；两边的 Release 资产由维护者手动上传并保持一致。启动时检查一次，关于页保留手动检查。运行副本未安装时不执行安装更新。
- 版本号唯一来源：`VigilWatt.App.csproj` 的 `<Version>`，exe FileVersion、设置页显示、安装包版本都从它来；Beta 打包用 `-Version 1.4.0-beta.1` 显式覆盖，避免 FileVersion 丢掉预发布后缀。

### 更新说明（release notes）

`docs/project/release-notes.md` 是**用户向**更新日志（`changelog.md` 是开发向，两者别混）。同一份文件喂给三个地方：

- `build-installer.ps1` 按 `<Version>` 截出当前版本段 → `vpk pack --releaseNotes`，落进 `releases.win.json` 的 `NotesMarkdown` / `NotesHTML`（2026-10-18 用临时目录实测确认）；
- `publish-gitee.ps1` 用同一段当 Release 正文；
- 应用把整份文件打进包里（csproj `Content`）：关于页离线渲染全部历史，更新确认框读 feed 里目标版本的 notes。

格式契约（`## 版本` / 可选 `YYYY-MM-DD` 行 / `- ` 条目）写在文件头，解析器是 `Services/ReleaseNotes.cs`，截段脚本是 `scripts/get-release-notes.ps1`。**改格式要三处一起改**。版本段缺失只警告不阻断打包，但应用内会显示「本版本没有更新说明」；`NotesMarkdown` 为空时确认框只显示版本行，不留空框。

**发版前要补的用户向条目**（平时改代码随手记在这里，发版时一并写进新版本段；不要提前在 `release-notes.md` 里建还没发的版本段——版本号必须与 csproj `<Version>` 一致）：

- ATK F1 Ultimate 2.0 的设备标识变了（`atk:96EC79…` / dongle 路径哈希 → `atk:atk-f1ult`，PR #65）：老设备的历史曲线会断档。写法照 1.2.2 的先例「设备识别方式有调整：升级后以前用过的设备可能多出一行『离线』，右键删除即可」。见 `project/contributions.md` 的 #65 条目。

### 已验证（2026-10-06）

安装（静默）→ 目录/快捷方式/卸载条目正确、数据目录不冲突；自动更新（把 1.0.1 nupkg 丢进 `packages\` 后启动 1.0.0 → 自动升级重启到 1.0.1）；卸载 → 安装目录/快捷方式/卸载条目/HKCU Run 残留全部清掉，用户数据保留。

### Beta 预发布（2026-11-24 起）

Beta 用独立通道，避免和正式版互相更新：

```
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 1.4.0-beta.1 -Channel beta -OutputDir dist-beta
```

- `-Version` 必须显式传完整 SemVer2（含 `-beta.N`），脚本不会再把预发布截成三段。
- `-Channel beta` 让包元数据写 `channel=beta`，产物是 `releases.beta.json` / `RELEASES-beta` / `assets.beta.json`。
- 预发布构建的 `UpdateService` 只查 `beta` 通道 + prerelease 资产；正式版仍只查默认 `win` 稳定通道 + stable 资产。
- 正式版客户端还有一道运行时保护：即使发布时误把 Beta 标成正式版，也会忽略带预发布后缀的目标版本。
- 上传时 **必须把 GitHub/Gitee Release 标成 Pre-release**，并把 `dist-beta\` 全部产物传齐。不要把 beta 资产混进 1.3.1 的正式 Release。
- 这样 1.3.1 不会看到/更新到 Beta；Beta 也不会被 1.3.1 的稳定清单降级。手动运行 1.3.1 安装包仍可能覆盖同 `packId` 的 Beta，这属于用户手动操作，不是自动更新。

### 发布上传（维护者手动：GitHub 主下载，Gitee 镜像）

自动更新**先读 GitHub**（`github.com/evren-oct/vigil-watt`），8 秒内不可达或报错才回退 `gitee.com/YGWG-LX/vigil-watt`。两边走的是同一套 Velopack 清单：`GiteaSource` 经 `/api/v1/repos/.../releases` 列出版本（空仓库返回 `[]`，视为无新版本），Velopack 清单与包从 Release 附件下载。Gitee Release 下载路由见[官方说明](https://blog.gitee.com/2022/08/18/update/)；`vpk pack` 产出的 `releases.win.json` 与各 `.nupkg` 由维护者手动上传到 GitHub Releases（主下载源）与 Gitee Releases（镜像备份），两处资产保持一致。**AI 不执行上传**：只负责本机 `dotnet publish` / `vpk pack`，不碰 `gh`、网页、token 或 `git push`。

**一次性配置**：Gitee 个人访问令牌（需仓库写权限）。脚本只认两种来源：`-Token` 参数，或 `GITEE_TOKEN` 环境变量——**它不会自己去读令牌文件**。本机的令牌在仓库根 `.vpk-gitee-token`（已 gitignore），所以要先把它读进环境变量再跑脚本：

```
$env:GITEE_TOKEN = (Get-Content .vpk-gitee-token -Raw).Trim()
powershell -ExecutionPolicy Bypass -File scripts\publish-gitee.ps1
```

令牌只用于发布脚本，不放进客户端或仓库文件；脚本经 `Authorization` 头传递，不走 URL query。

**日常发布**（以 `1.0.12` 为例，替换为本次版本）。以下步骤由维护者手动执行，AI 不代跑第 2/4/5 步，也不碰远程。**顺序不能变**：`publish-gitee.ps1` 用 `git ls-remote --exit-code origin refs/tags/<tag>` 校验 tag 已在 origin，没推 tag 会直接 throw。

```
# 1) 改 src/VigilWatt.App/VigilWatt.App.csproj 的 <Version>，然后提交（本地，不推送）
#    中文提交信息先写文件，见 AGENTS.md §1
git commit -F <提交信息文件>

# 2) 打 tag 并推送。分支和 tag 都要推：只推 tag，main 不会前进
$version = "1.0.12"
git tag "v$version"
git push origin HEAD
git push origin "v$version"

# 3) 打包。别清 dist\，留着上一版全量包才有 delta（见上文第 3 条）
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1

# 4) 发布。先把令牌读进环境变量（见上文「一次性配置」）
$env:GITEE_TOKEN = (Get-Content .vpk-gitee-token -Raw).Trim()
powershell -ExecutionPolicy Bypass -File scripts\publish-gitee.ps1

# 5) GitHub：手动创建 Release 并上传同一份附件（主下载源）

# 6) 复核两处附件是否齐全（应含 releases.win.json + 全部 .nupkg）：
#    GET https://gitee.com/api/v5/repos/YGWG-LX/vigil-watt/releases
```

`publish-gitee.ps1` 自动从 csproj 读版本号，拒绝覆盖已存在的 Release，并把 `dist/` 下全部文件上传到该版本 Release；它只由维护者手动运行。GitHub 侧由维护者手动创建 Release 并上传同一份附件。Release 必须包含 `releases.win.json` 及其引用的全部 `.nupkg`。客户端启动时检查一次；新版本会提示用户确认，启动到托盘时先显示托盘通知，用户打开窗口后再显示安装确认框。
