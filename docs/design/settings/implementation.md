# 设置体验实施检查点

S0 基线 dev@331c5bb，交接稿参考 ddf50fb。以当前生产字段为准，全部沿用 settings.json。映射与兼容边界如下。

| 原入口与字段 | 新位置与初始值 | 消费者 |
|---|---|---|
| 灵动岛弹窗 Enabled、Mini、Preferred、Screen、Components、Theme、Opacity、Scale、Hover、ReduceMotion | 桌面灵动岛，关、常规、自动、主屏、外设、系统、92%、100%、开、关 | IslandController、IslandWindow |
| Island.Quiet、Seconds、SystemBatteryAlert、UpdateChannel、LowBatteryThreshold | 通知与提醒，开、8 秒、优先岛内、优先岛内、20% | 岛与原低电、更新服务 |
| 系统监控页 SystemMonitorEnabled、RecordTraffic、TrafficAdapter、PillGpuPath、SensorsEnabled、NvidiaQuery | 系统监控设置，开关默认关，网卡与 GPU 自动 | 唯一 SystemTelemetryService |
| MonitorItems、PillOrder、TaskbarBatteryEnabled、Mode、MaxDevices、SelectedDevices | 任务栏贴片，空、自然序、关、全部、3、空；新增总开关按旧有效状态迁移，布局单行，颜色自动 | TaskbarPillManager、Window、Renderer |
| TaskbarBatteryScreen、ScreenLabel、LockPosition、OffsetX、OffsetDpi | 贴片位置，保留屏幕身份与旧偏移，默认主屏、未锁、零偏移 | 原窗口定位与拖动 |
| WidgetEnabled、DisplayMode、MaxDevices | 小组件，沿用原选项和默认值 | WidgetWindow |
| 开机启动、最小化、剩余时间、采样间隔、保留天数、设备过滤、系统电池、产品图来源与缓存、品牌授权、背景、日志等级与保留、关于 | 常规、设备与插件、外观、历史与日志、关于，沿用原字段及默认值 | 原 Manager、图片服务、插件授权弹窗、MainWindow、日志和更新服务 |

旧版只看有效指标与电量开关。新总开关关闭时保留原勾选。回退旧程序前备份 settings.json，旧程序不识别总开关，可能重新显示贴片。

## S1–S7 开发记录

GitHub 比较 ddf50fb 与 331c5bb 仅涉及 7 个文档文件。旧入口的表单按字段保存，插件与设备选择仍按原弹窗确认。写入串行使用 SaveGate，同目录临时文件替换成功后才发布对应字段。默认安装贴片关闭，旧文件缺少 PillEnabled 时冻结旧版显示条件。PillLayout 的 0、1、2 依次为单行、双行、紧凑。PillTextColor 的 0、1、2 依次为自动、浅色文字、深色文字。

| 阶段与画板 | 工作区实现 | 待 Windows 验收 |
|---|---|---|
| S1 | 旧配置迁移、选择与有效需求拆分、补丁保存 | 旧文件升级、重启、拒写、快速切页 |
| S2 · 01、12 | 首页三卡、分类和品牌搜索、返回栈、主题资源、紧凑侧栏 | 浅深、窄窗、焦点与滚动恢复 |
| S3 · 02、03、11 | 原生灵动岛子页、K2、预览、组件排序、外观重置、原窗口重绘 | 临时隐藏、滑块写盘次数、五种形态、多屏热插拔 |
| S4 · 06、07、09 | 只读数据页与配置分离。关闭时只加载历史，不调用实时采样器 | 关闭期间流量、休眠、网卡切换、传感器状态 |
| S5 · 04、05、10 | 贴片三布局、任务栏主题色、勾选与移动、依赖跳转 | 双行要求有效高度至少 32 DIP。窄屏折叠、主题动态变化、高对比、四档 DPI 需实测 |
| S6 · 08 | 通知共用 IslandOptions、原有低电与更新服务，低电阈值滑块、保留品牌授权弹窗 | 全屏、隐藏、恢复、重复点击与取消，核对单次投递 |
| S7 | TelemetrySettingsTests 新增 6 个迁移、8 个启停组合、1 个失败回滚用例 | 未执行 .NET 测试，未生成原生截图，未测性能 |

## 验收复现

Linux 工作区仅检查文档、测试工程引用结构、XAML XML 结构与事件名。没有 Windows 构建或真机数据。预览取当前设备和共享快照，不主动查询。与原型存在差异，搜索定位到子页，部分旧配置保留原展开组，贴片预览使用文本排版，不能替代原生绘制验收。按[交接文档](VigilWatt-Settings-Handoff.md)逐页截图并跑完整矩阵。

在 Windows 仓库根目录 CMD 运行，先退出已有 Debug 实例。

```bat
dotnet build VigilWatt.sln -c Debug -p:Platform=x64
dotnet test src\tests\VigilWatt.Core.Tests\VigilWatt.Core.Tests.csproj -c Debug -p:Platform=x64 --no-build
start "" "src\VigilWatt.App\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\VigilWatt.App.exe"
```

使用独立 Debug 数据目录副本，分别导入仅电量、仅有效系统指标、两者、全关的旧设置，核对第一次保存和第二次启动。将 settings.json.tmp 同名目录置于测试副本下制造写失败，核对文件、开关及实际采集均未变，移除测试障碍后重试。回退时退出应用、恢复备份再运行旧版。不要修改正式用户目录。
