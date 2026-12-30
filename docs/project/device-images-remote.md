# 产品图远端化与按需下载

> 状态：已实施（2026-11-30）；当前 R2 单源，123 直链空间暂不启用；R2 地址已填并抽样验证。
> manifest 全内置；PNG 从 Cloudflare R2 按需下载。123 直链空间复制文件夹直链仍要求登录，
> 且没有空 Referer 设置，暂只作手工备份。Git 索引移除待维护者完成。
> 接入格式仍见 [device-images.md](device-images.md)。
>
> 对应待办：`docs/reviews/BACKLOG.md` CR-162（已关闭并归档）。

## 0. 一句话

315 个 manifest 随包内置；667 张 PNG 不再进 Release 安装包，详情页首次打开时只下载当前设备的一张。

## 1. 为什么

| 项 | 数值 |
|---|---:|
| 图片 | 667 张 / 约 25.5 MB |
| manifest | 315 个 / 约 290 KB |
| 安装包收益 | 预计减少 15–25 MB，以实际打包为准 |

- 用户通常只有 1~3 台设备，却要背全部型号的图；
- 每加一个品牌，所有用户的安装包都跟着变大；
- manifest 很便宜，内置它才能离线区分「没图」与「有图但没下载」。

## 2. 托管与地址

远端目录树统一为：`device-images/<brand>/<model>/<file>`。

| 源 | 用途 | 约束 |
|---|---|---|
| 123 网盘直链 | 暂不启用（仅手工备份） | 直连空间复制文件夹直链仍要求登录，且无空 Referer 设置 |
| Cloudflare R2 | 当前唯一运行时源 | 公开读桶 + `r2.dev`；免费 10 GB 存储、免出站 |

地址集中在 `src/VigilWatt.Core/Media/DeviceImageSources.cs`：

```csharp
public const string Pan123Base = ""; // 123 直链空间要求登录，暂不启用
public const string R2Base = "https://pub-aef31c7c5eaa4a48910f887ded23f032.r2.dev/device-images";
```

R2 地址已填入下面的常量。开发期仍可用环境变量覆盖：

```powershell
$env:VIGILWATT_IMAGE_123_BASE = "https://..."
$env:VIGILWATT_IMAGE_R2_BASE  = "https://..."
```

当前使用 `r2.dev`；以后 R2 换自定义域名需要发版改常量。123 只有在绑定域名并确认匿名可访问后才重新启用。

## 3. Phase 0 硬门槛

上线前由维护者手动验证，结果记在本节：

1. 上传 3 张样图到 123 专用目录，尝试复制文件夹直链；若复制仍要求登录或必须绑定自定义域名，直接判不通过。
2. R2 同树上传，国内与海外均返回 200 + PNG 魔数。
3. 无 Referer/Cookie 的 HTTPS GET 必须返回 200、PNG 魔数、目录层级保留、URL 稳定；海外网络 5 秒内可达。
4. 判定：
   - 123 不通过 → 运行时只用 R2，123 仅作手工备份；
   - R2 不通过但 123 通过 → 保留双源，R2 仅海外；
   - 两者都不通过 → 停止，不删除内置图。

> 结果（2026-11-30）：123 直链空间复制文件夹直链要求登录，且无空 Referer 设置，暂不启用；当前 R2 单源，
> 公开地址 `https://pub-aef31c7c5eaa4a48910f887ded23f032.r2.dev/device-images`；抽样 30 张全部返回 PNG。

## 4. 数据流

1. 首次匹配时按需加载 manifest，不访问网络。
2. 设备上线后按显示名 / VID+PID 匹配，得到 `RemoteRelativePath`。
3. 读取顺序：用户 `device-images\` > `device-images-cache\<版本>\` > 远端。
4. 缓存未命中 → 按来源模式下载 → 校验魔数并解码 → 写缓存并显示。写盘失败时记录警告，当前图片仍可显示。
5. 任一步失败 → 回退 `DeviceIconFactory` 的几何图标，不阻塞界面；**远端真的失败**时详情页顶部弹一次 `InfoBar`（可「重试」/「打开设置」），关联网与本机没图不弹。

## 5. 来源模式与超时

设置页「产品图」分组提供：

- **自动（推荐）**：123 立即请求，R2 延迟 400 ms 对冲；第一个有效图片获胜。
- **国内优先**：123 优先；失败立即回退，2.5 秒无响应也启动 R2。
- **海外优先**：R2 优先；同样回退 123。

当前 123 未启用，三种模式实际都走 R2；以后 123 绑定域名并验证匿名访问后再恢复双源。

单源超时 5 秒，整体不超过 8 秒；只接受 HTTPS；响应上限 2 MB；拒绝 HTML/登录页。

## 6. 缓存与换图

- 解码缓存按图片路径和宽度区分，最多保留最近使用的 16 项。此上限只约束缓存持有的强引用，已显示的图片、在途数据和磁盘缓存另计。
- 同一图片同一尺寸的并发请求共用一次加载。关闭配色窗口后停止排队，已启动的共享请求可完成。清缓存会换代并取消旧请求，新请求等待文件清理结束。退出时清除解码引用并取消未完成请求。

- 缓存根：`<数据根>\device-images-cache\<应用版本>\`，与用户自定义目录分开。
- URL 带 `?v=<应用版本>`；应用版本变化时缓存目录也变化，启动后台清理旧版本目录。
- 换图随发版生效；123 若忽略 query，发版清单里加一步手动刷新该文件 CDN。
- 不做逐文件内容哈希、LRU、后台预热、整机大图。
- 设置页可关闭联网、清空缓存；关闭后只读本地/缓存，不发图片请求。

## 7. 资产工作流

- 目标状态是仓库只保留 manifest；PNG 放本地 `src/VigilWatt.App/Assets/device-images` 并已 gitignore。
- 当前提交仍跟踪 PNG；维护者确认后执行下面的命令，保留工作区文件，再提交：

```powershell
git ls-files src/VigilWatt.App/Assets/device-images |
  Where-Object { $_ -match '\.(png|jpe?g|webp)$' } |
  git rm --cached --pathspec-from-file=-
```
- 新克隆没有 PNG；开发时用 `scripts/pull-device-images.ps1` 从 R2/123 拉取。
- 发布前用 `scripts/sync-device-images.ps1` 同步到两个源，再跑
  `scripts/verify-device-images-remote.ps1` 抽样/全量校验。
- 123 网盘为主备份，R2 为镜像；脚本只从 rclone 配置/环境读取凭据。
- 所有上传、提交、Release、push 由维护者手动执行，AI 不碰远程。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\sync-device-images.ps1 `
  -PanRemote pan123:vigilwatt/device-images `
  -R2Remote r2:vigilwatt-assets/device-images `
  -PanBase https://<123-base> -R2Base https://<r2-base> -Verify
```

## 8. 打包

`VigilWatt.App.csproj`：

- 始终复制 `Assets\device-images\**\manifest.json`；
- `*.png` **默认一律不复制**（Debug 也不带，直接走按需下载）；本地开发要看本地图时显式加
  `-p:DeviceImagesLocal=true`，只对 Debug 生效。

Release 输出应为 315 个 manifest、0 张 PNG，Debug 默认同样如此。升级用户安装目录可能残留旧 PNG，不影响功能，不做安装目录清理。
`scripts/build-installer.ps1` 在 publish 后会再清一次 `publish\Assets\device-images` 里的 PNG，防止旧输出被 vpk 打进包。
直接手动 `dotnet publish -o publish` 时，先删一次 `publish\Assets\device-images` 下的旧 PNG。

## 9. 验收

- [ ] 全新安装 Release：`publish/Assets/device-images` 只有 manifest；联网打开详情页出图。
- [ ] Debug 默认构建：输出目录同样只有 manifest，打开详情页即触发一次下载。
- [ ] 断网 → 几何图标，无报错、无卡顿、无弹窗。
- [ ] 远端失败（断网 / 地址改坏）打开详情页：顶部 `InfoBar` 只弹一次，点「重试」重新请求，点关闭后轮询不再重弹；关联网开关时不弹。
- [ ] 缓存命中零请求；关闭联网开关零请求；清缓存后重新下载。
- [ ] 国内优先/海外优先分别屏蔽一个源，确认回退。
- [ ] 配色弹窗、切设备、快速返回不串图；列表/托盘/贴片/小组件不变。
- [ ] `python scripts/check-device-images.py --root <本地资产>` 通过。
- [ ] `scripts/verify-device-images-remote.ps1` 对当前启用的源通过（目前 R2）。

## 10. 回滚与风险

- 回滚：保留本地资产 zip 与 123 备份；必要时恢复 PNG、改回 csproj 条件复制并重打上一版。
- 123 直链空间当前要求登录，不能作为匿名客户端源；只有绑定域名并验证匿名访问后才考虑重新启用。
- `r2.dev` 有速率限制；个人使用足够，后续可换自定义域名但需发版。
- 产品图公开可读；URL 只含品牌/型号，不含设备 ID 或用户信息。
- 厂商渲染图版权归厂商；当前按个人自用处理，商用需重新评估。
