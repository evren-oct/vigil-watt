# 系统监控开发进度

[PR #157](https://github.com/evren-oct/vigil-watt/pull/157) · 集成 dev@68a11f5 · A/B/C 已接入，D 已接本机数据源和可选 NVIDIA 查询。验收跟踪 CR-203。最新检查以 PR 的分支 CI 为准。保持草稿，等待维护者人工验收，禁止自动合并。

## 云端续作

先比对远端分支 HEAD、PR #157 和该提交的工作流。已完成代码不要重复提交，运行中的任务不抢写。检查未通过时仅修复本分支引入的缺陷，成功则只复核并汇报，真机结论留给维护者。不要把下方原方案当作未执行的任务重复开发。

## 当前实现和验收差异

- 仅切换页面或调整贴片时继续使用原网卡基线。切换网卡或停止记录时按队列结算旧范围，清空成功后重建基线。网卡枚举失败保留最近一次完整快照，超过上个周期三倍则跳过。日、月和累计使用增量汇总，趋势图只读最近 30 天。
- 读数超过三个周期后清空，旧配置的结果不会覆盖新页面。任务栏优先为系统指标保留一格，极窄时悬停最后一个外设可查看系统数据。监控概览和设置分组显示。传感器仍需外部来源，独立 SensorHost 未交付。

- B 补齐近 30 个本地自然日的上传下载堆叠柱图。以窗口内最高单日合计为满高，灰线表示无记录，零字节为零高度。保留悬停数值与文字明细。验收时对比跨月、空白日期、清空前后及高对比度显示。

- 总开关、流量记录、传感器及所有贴片均默认关闭。设置页进入系统监控，勾选后点底部「应用设置」。自动统计在线物理以太网和 Wi-Fi，也可固定一个接口。仅记录时 5 秒采样，页面或贴片 1 秒。采样中断会丢失间隔，不补估。traffic.db 与设备历史分离，30 秒批量保存，退出限时刷新。覆盖信息是全局有效区间，不代表每张网卡都在线。
- GPU 每 2 秒读取 PDH，使用 DisplayManager 的 LUID 关联设备接口路径。固定路径无法唯一映射时显示缺值。CPU 多处理器组暂显示缺值。各项按任务栏可用宽度折叠，悬停末项查看溢出数据。
- D 采用外部 LibreHardwareMonitor 0.9.6，仅 GET http://127.0.0.1:8085/data.json，每 5 秒一次，失败后退避 30 秒，不代理、不重定向。未内置 SensorHost，不自动启动服务、安装驱动或提权。仅使用已限制为本机访问的服务，不要向局域网开放。无法确认访问范围时保持关闭。读取摄氏度、瓦及固定名称白名单，改名、华氏、需认证、服务不可用或多来源不唯一时可能缺值。显示时间为抓取时间，无法核实上游采样时间。没有整机功耗。
- 另可单独勾选 NVIDIA 驱动查询，需要同时启用温度与功耗。仅启动系统目录的 nvidia-smi.exe，固定查询 GPU 索引、核心温度和功耗，3 秒超时。按温度、功耗分别优先采用 LibreHardwareMonitor 的 NVIDIA 数据。仅补充完全缺少的类别，保留 SMI 来源，不按序号拼接显卡。驱动工具可能唤醒独显或增加开销。未做真机验证。
- WinUI、任务栏、真实网卡、GPU、温度、功耗、休眠及性能仍待实机验收。下文为原设计目标，按第 6 节逐项复核，不能按设计推定支持。


# VigilWatt 系统监控实施方案

2026-12-26 · 设计稿 · Windows x64 / .NET 8 / WinUI 3

基线为 [dev@c1cff1a](https://github.com/evren-oct/vigil-watt/tree/c1cff1a4a83eb083c62415a593e457309e6a3c2a)。下文的新增类、界面、阈值和验收条件均为建议，尚未实现或实测。将用户输入的「gpt」理解为 GPU，温度和功耗先覆盖 CPU 与 GPU。

## 1. 交付目标

用户打开「系统监控」即可查看网速、CPU 和内存。勾选任务栏项目后，沿用现有贴片显示。开启流量统计后，即使关闭窗口和贴片也继续记账。高级传感器需要单独开启。升级时沿用原有电量设置，所有新增后台采集默认关闭。

| 合并批次 | 可独立体验的结果 | 合并前必须证明 |
|---|---|---|
| A · 基础监控 | 系统监控页和现有贴片能显示上下行、CPU、内存 | 无外设时仍能显示。全部关闭后停止采集。外设轮询次数不变 |
| B · 流量账本 | 今日、本月、累计的上传、下载及合计，最近 30 天日统计 | 换卡、睡眠、跨日、重启、重复提交都不虚增 |
| C · GPU | 每张卡的占用率，贴片支持自动或固定显卡 | 不同显卡的同名引擎不相加。驱动重启后能恢复 |
| D · 传感器 | 受支持硬件的 CPU/GPU 温度与功耗，显示传感器来源 | 普通权限启动主程序，拒绝权限、超时、助手崩溃均不影响 A～C 和外设 |

A 合并后 B、C 可独立开发。A～C 可以一起发布基础版功能，D 独立验收。显存仅是后续扩展，不作为七项需求的验收前提。无需为此维护两个主程序版本。

## 2. 用户界面和旧配置

在「监控」分组、设备列表下方新增「系统监控」。顶部显示网络、CPU、内存、GPU，其中尚未实现的卡片不展示。网络卡显示统计范围和当前计入的接口。下面放今日 / 本月 / 累计，按需展开每日上传下载明细。温度及功耗就近放在对应硬件卡片，悬停显示来源、传感器名、更新时间和不可用原因。

设置页增加独立的「系统监控」分组，复用资源字典与现有本地化机制。提供总开关、任务栏项目及顺序、网卡选择、流量记录、显卡选择、高级传感器选项。总开关关闭后保留选择并停止所有新增采集，仍可查看历史。隐藏页面通过 Unloaded 退订，主窗口直接隐藏时另接窗口可见性变化，防止缓存页面继续采集。

建议配置片段，字段名以现有序列化约定为准。

```json
{
  "SystemTelemetry": {
    "Enabled": false,
    "PillItems": [],
    "NetworkMode": "Physical",
    "AdapterGuids": [],
    "RecordTraffic": false,
    "GpuMode": "Busiest",
    "GpuKey": null,
    "SensorsEnabled": false
  }
}
```

缺失配置使用以上默认值。任务栏项目用稳定 ID，如 net.down、net.up、cpu.busy、ram.used、gpu.busy、traffic.today、cpu.temp、gpu.temp、cpu.power、gpu.power。过滤未知项、去重并保序。用户首次主动开启时可推荐上下行，用户清空后保持为空。保留 TaskbarBatteryEnabled 作为外设显示开关，界面标明开关只控制外设。

| 电量开关 | 系统总开关且已选可用项目类别 | 贴片行为 |
|---|---|---|
| 关 | 否 | 不创建或销毁窗口 |
| 开 | 否 | 完全沿用电量贴片，保留原空态 |
| 关 | 是 | 仅显示系统指标 |
| 开 | 是 | 混合显示。无在线外设时只显示系统指标 |

「已选」按配置判断，不按某一秒是否读到值判断，避免反复创建窗口。今日流量需先开启记录，温度和功耗需先开启传感器。暂时不可用显示短横线，零值正常显示。示例排版为「鼠标 82%　↓ 3.2 MB/s　↑ 96 KB/s　CPU 18%」，数字仅示意。速率列固定宽度，数值变化不重算锚点。1 KB = 1000 B，1 MB = 1000 KB，内部一律保留字节。系统文字使用主题中性色，电量色与低电提醒仅服务外设。

## 3. 代码落点

以下路径以 src/ 为根，新增文件名是建议。

| 文件或目录 | 改动 |
|---|---|
| VigilWatt.Core/SystemTelemetry/ | 新增 SystemTelemetryService、SystemSnapshot、NetworkSampler、CpuSampler、MemorySampler。C 增加 GpuSampler 和纯函数聚合器 |
| VigilWatt.Core/Settings/AppSettings.cs | 增加嵌套设置，读取旧配置及空值时修正默认值，保存成功才改变后台任务 |
| VigilWatt.App/App.xaml.cs | AppServices 持有唯一服务，启动时按设置计算需求，退出时在日志关闭前有界停止、落盘并释放 |
| VigilWatt.App/MainWindow.xaml 和 .xaml.cs | 注册导航项和页面路由，传递窗口显示状态 |
| VigilWatt.App/Views/SystemMonitorPage.xaml 和 .xaml.cs | 新增页面。订阅共享快照并绑定局部文字，显示流量明细时异步查库 |
| VigilWatt.App/Views/SettingsPage.xaml 和 .xaml.cs | 读取、校验、保存和应用设置，纳入搜索。只从一处调用贴片启停逻辑 |
| VigilWatt.App/Services/TaskbarPillManager.cs | Reconcile 使用统一的贴片启用判断。继续负责选屏、Explorer 恢复和窗口生命周期 |
| VigilWatt.App/Services/TaskbarPillWindow.cs | 原 SelectDevices 仅处理外设。独立构造系统显示项，复用 RequestRefresh，销毁时解绑事件 |
| VigilWatt.App/Services/TaskbarPillRenderer.cs | BuildPieces 新增系统文本项，保留原设备图标、剩余时间、命中区域。仅两组均为空时走原空态 |
| VigilWatt.Core/Storage/TrafficStore.cs | B 新增。使用现有 Microsoft.Data.Sqlite 和 AppPaths.RootDir，路径可注入 |
| VigilWatt.SensorHost/ | D 新增。独立可选进程。主程序和 Core 均不直接引用传感器库 |
| tests/VigilWatt.Core.Tests/ | 通过现有 ProjectReference 测试 Core。布局纯函数沿用已链接的 TaskbarLayout 等，WinUI 和 GDI 用 Windows 实机验收 |

当前 App 启动、设置应用、Manager.Reconcile 三处均依赖 TaskbarBatteryEnabled，必须同步替换为同一个 ShouldShowPill 判断。仅改渲染器会导致系统单独显示在冷启动时失效。不要改 DeviceManager、IBatteryPlugin、DeviceStatus、品牌目录、设备认领或 HID 权限。系统指标不参与最低电量筛选、+N 设备计数、设备历史、离线判断和托盘告警。

## 4. 采集、调度与显示

- Core 提供 Latest、SnapshotChanged、ApplyOptions、StopAsync。快照不可变，后台发布，UI 线程只读取最新一份。每个读数附带数值或空值、单位、来源、对象 ID、采样 UTC 时间和状态。状态区分预热、正常、过期、不支持、权限不足、读取失败。不可用时不沿用旧数字充当新读数。
- 服务把页面、贴片、流量记录三类需求取并集。页面和贴片共用同一网卡读数。仅记录流量时每 5 秒读一次网卡，不读 CPU、GPU 和传感器。无需求时停止计时器并释放查询句柄。重开时先建基线。
- 基础采样在后台用 PeriodicTimer 串行执行，实时需求为 1 秒。GPU 独立 2 秒，传感器独立 5 秒。同一来源未完成则跳过本拍，不积压任务。时间差用单调时钟，日期归属用本地日历，两个时钟都可注入进行测试。
- 配置变化或恢复时更新采集代次，旧结果不可覆盖新选择。连续三个采样周期无有效样本置过期。仅失败来源退避重试，日志按错误类型节流。应用退出时先停订阅和新采样，再限时刷新流量并释放资源。退出不能依赖 UI 队列回调。
- 贴片只在格式化后的内容、布局、主题或 DPI 变化时重绘，保留原刷新合并机制。系统项变化时不重新查询每台设备的剩余时间，缓存外设展示模型并在设备事件或对应设置变化时失效。悬停只更新提示文本时不重建整张位图。
- 首版为系统区设置可用宽度上限，按用户顺序从末尾折叠到提示。混合模式优先保留外设。系统单独模式至少保留首个能放下的指标。若空间不足，允许只在主界面查看。现有任务按钮避让有待验证，不能承诺所有 Win11 布局都不会遮挡。

## 5. 七项指标的算法与边界

### A · 上下行、CPU、物理内存

1. 网卡使用 GetIfTable2 枚举，在 finally 中 FreeMibTable。缓存接口信息和运行时 LUID，按需用 GetIfEntry2 读取 InOctets / OutOctets，网卡变化时重新枚举。配置用 InterfaceGuid，禁用名称模糊匹配。自动模式选处于 Up 状态的物理以太网、Wi-Fi，排除回环、隧道、过滤器和虚拟交换接口。VPN、蜂窝或特殊网卡可手选，手选只累计指定接口，提示上下层同时选择可能重复。物理口统计包含局域网，不能等同运营商账单。
2. 每个接口分别求增量，再加总。先比较同一接口及连接代次，确认两次样本连续且计数未回退，再以字节差除以实际秒数。新接口、重新启用、休眠恢复、计数回退或采样中断超过预期周期三倍，重新建立该接口基线，跳过不可信区间并标记缺口。切换统计范围先结算旧范围。无有效接口时显示不可用，连接正常且差值为零时显示 0 B/s。
3. CPU 使用 GetSystemTimes，令 total = ΔKernel + ΔUser，占用率为 100 × (total − ΔIdle) / total。内核时间已含空闲。首拍或无效差值不显示百分比。多处理器组时改用验证过的全机 PDH Processor Information(_Total) 计数器，否则显式不可用。此处度量忙碌时间，验收以同口径计数器为准。
4. 内存用 GlobalMemoryStatusEx，已用 = ullTotalPhys − ullAvailPhys，百分比按已用 / 总量计算。总量为零或 API 失败时不生成读数。

### B · 今日、本月、累计流量

复用网络采样产生的原始增量，与格式化、UI 是否可见完全解耦。累计定义为「启用记录以来所有有效采样区间的上传与下载」，按采样当时的网卡选择计入。更换统计范围不重算旧数据。展示起始日期和缺口，不补算未运行时段。仅记录接口 ID、日期、收发字节和覆盖信息，不记录 IP、SSID、访问目标或网络内容。

单独创建 traffic.db，避免影响现有 history.db、设备删除与 VACUUM。建议表设计如下。

```sql
CREATE TABLE traffic_daily (
    local_day TEXT NOT NULL,
    adapter_guid TEXT NOT NULL,
    rx_bytes INTEGER NOT NULL CHECK (rx_bytes >= 0),
    tx_bytes INTEGER NOT NULL CHECK (tx_bytes >= 0),
    PRIMARY KEY (local_day, adapter_guid)
);
CREATE TABLE traffic_state (
    id INTEGER PRIMARY KEY CHECK (id = 1),
    started_utc_ms INTEGER NOT NULL,
    last_flush_utc_ms INTEGER NOT NULL,
    last_batch_id TEXT NOT NULL,
    last_gap_utc_ms INTEGER
);
```

- local_day 使用采集时本地日期 yyyy-MM-dd。连续短区间跨午夜时按两侧持续时长比例分摊，整数余数归后一天，保留字节总和，跨日分摊属于估算。改时区或墙钟跳变时重建基线，保留已存在日期，不能删除所谓未来记录。
- 以单写入者按日期和网卡维护「已提交绝对值 + 待提交增量」。每 30 秒、换日、关闭记录、退出时提交一次。在一个事务内按主键 UPSERT 绝对值并更新批次号。未确认的批次先按原 ID 重试或查证，禁止旧批次覆盖新值。写入中收到的增量进入下一批，界面按同一份内存快照计算，避免数据库和缓存重复相加。
- 同库跨会话再加单写入锁，失败则只提供实时数据并提示。锁库、磁盘不可写时保留待提交汇总，提示未保存并退避重试。应用崩溃可能损失上次成功提交后的数据。重启加载已提交合计并建立新基线，不跨进程推算差值。提供独立的「清空流量记录」二次确认，先暂停写入并使旧批次失效，成功后重设起点。
- 今日按日期过滤，本月用月初至下月初的半开区间，累计取全部有效记录。上行和下行分开展示，并显示两者之和。常驻只维护汇总，近 30 天明细打开时查询。

### C · GPU 占用率

使用 PDH 英文路径 `\GPU Engine(*)\Utilization Percentage`，处理本地化、实例增删和两次有效采样。解析 LUID、phys、eng，按三者组合对同一引擎的不同进程有效样本求和，每张卡取其最忙引擎。保留原始异常用于诊断，显示限定在 0～100%。同名引擎或不同显卡不可合并。实例格式无法识别或计数器缺失时降级为不可用。

DXGI 关联运行时 LUID 和显卡名称。用户可选最忙显卡或固定显卡，固定选择保存经验证的持久设备标识，不持久化 LUID 和显卡序号。无法唯一关联时提示重选。驱动重启后重新枚举，旧结果作废。自动模式显示卡名，温度和功率只与同一张已确认身份的卡组合，映射不明时分别列出来源。

### D · 温度和功耗

候选版本为 LibreHardwareMonitorLib 0.9.6，仅由可选的 VigilWatt.SensorHost 引用。开工先验证选定版本的 CPU/GPU 枚举、更新、关闭路径及驱动依赖。只启用需要的类别，不开启主板、风扇控制、存储、外设扫描或调参。不能确认某型号路径符合只读约束时不开放该路径。发布前核对 MPL-2.0、第三方依赖说明和驱动分发条件。

助手先尝试普通权限运行。额外权限或驱动缺失时说明具体影响，不自动安装驱动或让主程序提权。如确需提权，只允许用户显式启动经过验证的助手。用限当前用户的本机命名管道和会话校验交换固定结构的只读快照，拒绝任意命令。助手跟随主程序退出。连续 15 秒无快照标过期，异常退出后限次退避重启，持续异常则停用本次会话的高级监控。进程隔离无法消除内核驱动风险。

| 读数 | 允许的展示 | 禁止的替代 |
|---|---|---|
| CPU 温度 | Intel CPU Package，AMD Tdie 或 Tctl/Tdie，按来源标明 | 不把主板温度当 CPU 温度 |
| GPU 温度 | 对应 GPU 核心温度，Hot Spot 如有则单列 | 不静默替换为显存温度 |
| CPU 功耗 | Package，若由能量差计算则标注区间平均 | 不以 TDP 代替，不叠加子项 |
| GPU 功耗 | 保留 Package、Board 或厂商报告标签 | 不把芯片功耗推断为整卡 |

不提供由 CPU 与 GPU 相加得到的整机功耗。真实插座功率需要可靠的整机输入测量来源。缺值时保留其余有效指标，按硬件型号、驱动版本、权限和后端逐项记录验证结果。

## 6. 验收与回退

| 场景 | 预期结果 |
|---|---|
| 原配置升级，系统监控关闭 | 原电量显示、设备认领、轮询和低电通知不变。无新增采样任务、流量文件或传感器进程 |
| 无外设，电量关，系统贴片开 | 冷启动、设置热切换、Explorer 重启后均能看到网速，无外设空占位 |
| 2 秒收 6,000,000 B、发 200,000 B | 3 MB/s 下行，100 KB/s 上行，总流量增加 6,200,000 B |
| 接口 A 重置，接口 B 正常增加 4096 B | 只计 B 的 4096 B。VPN 开关不导致自动模式对同一份数据双计 |
| 23:59:59 到次日 00:00:01 增加 101 B | 前日 50 B、次日 51 B，重复写入同一批后总计仍为 101 B |
| CPU 内核增量 70、用户增量 30、空闲增量 60 | 40%。物理内存 32 GiB、可用 8 GiB 时显示已用 24 GiB、75% |
| GPU A 引擎 0 两进程为 20% 和 15%，引擎 1 为 60%，GPU B 引擎 0 为 55% | A 为 60%，B 为 55%，自动选 A。没有有效样本时不伪报 0% |
| 隐藏窗口、关闭贴片、只留流量 | 仅网卡 5 秒采样，CPU/GPU/传感器停止。退出时最后一批成功落盘或明确记录失败 |
| 停用本机服务、驱动工具缺失、子进程超时 | 对应项标原因，主程序、外设电量、流量累计继续工作 |
| 100% / 150% / 200% DPI、多屏、拖动、自动隐藏、深浅色 | 数字变化不导致贴片抖动，命中提示正确，无持续增长的 GDI 句柄 |

性能预算为建议验收线。用同机 Release x64、相同外设和任务栏布局，对比原版本、新版关闭、基础贴片、基础加 GPU、再开传感器五组。每组预热 2 分钟，空闲录制 10 分钟，重复 3 次取中位数。A+B 相对新版关闭时，整机归一化进程 CPU 均值增量目标 ≤0.5 个百分点，私有工作集均值增量目标 ≤10 MiB。C、D 单列成本，包含助手进程，并检查笔记本独显是否因监控持续唤醒。连续 2 小时观察内存、句柄、数据库写入和 HID 查询次数。未实测前不承诺资源占用。

合并每批前执行现有测试及新增确定性用例，使用假时钟、假网卡、录制的 PDH 实例和临时 SQLite 库。Windows 实机另验上述界面和驱动场景。若出现外设查询增加、错误累计、主进程需要管理员权限或关闭后仍轮询，暂停对应批次。关闭系统总开关即可恢复原有展示，保留流量历史和全部外设数据。

## 7. 核对入口

- [应用服务](https://github.com/evren-oct/vigil-watt/blob/c1cff1a4a83eb083c62415a593e457309e6a3c2a/src/VigilWatt.App/App.xaml.cs) · [设置应用](https://github.com/evren-oct/vigil-watt/blob/c1cff1a4a83eb083c62415a593e457309e6a3c2a/src/VigilWatt.App/Views/SettingsPage.xaml.cs) · [贴片管理](https://github.com/evren-oct/vigil-watt/blob/c1cff1a4a83eb083c62415a593e457309e6a3c2a/src/VigilWatt.App/Services/TaskbarPillManager.cs) · [贴片窗口](https://github.com/evren-oct/vigil-watt/blob/c1cff1a4a83eb083c62415a593e457309e6a3c2a/src/VigilWatt.App/Services/TaskbarPillWindow.cs) · [贴片绘制](https://github.com/evren-oct/vigil-watt/blob/c1cff1a4a83eb083c62415a593e457309e6a3c2a/src/VigilWatt.App/Services/TaskbarPillRenderer.cs)
- [VigilWatt 架构](https://github.com/evren-oct/vigil-watt/blob/c1cff1a4a83eb083c62415a593e457309e6a3c2a/docs/project/architecture.md) · [历史存储](https://github.com/evren-oct/vigil-watt/blob/c1cff1a4a83eb083c62415a593e457309e6a3c2a/src/VigilWatt.Core/Storage/HistoryStore.cs) · [VigilWatt 许可](https://github.com/evren-oct/vigil-watt/blob/c1cff1a4a83eb083c62415a593e457309e6a3c2a/LICENSE) · [TrafficMonitor 许可](https://github.com/zhongyang219/TrafficMonitor/blob/930f17533d6098989ebad62f210aa97d75ef174b/LICENSE_CN)。以原生 API 独立实现，不复制参考项目的代码或资源。
- [TrafficMonitor 网卡处理](https://github.com/zhongyang219/TrafficMonitor/blob/930f17533d6098989ebad62f210aa97d75ef174b/TrafficMonitor/AdapterCommon.cpp) · [流量记录](https://github.com/zhongyang219/TrafficMonitor/blob/930f17533d6098989ebad62f210aa97d75ef174b/TrafficMonitor/HistoryTrafficFile.cpp) · [GPU 汇总](https://github.com/zhongyang219/TrafficMonitor/blob/930f17533d6098989ebad62f210aa97d75ef174b/TrafficMonitor/PdhHardwareQuery/GpuUsage.cpp)
- [网卡计数器](https://learn.microsoft.com/en-us/windows/win32/api/netioapi/ns-netioapi-mib_if_row2) · [CPU 时间与处理器组](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes) · [内存](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-globalmemorystatusex) · [GPU 口径](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/) · [PDH 英文路径](https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhaddenglishcounterw)
- [传感器库](https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.6) · [Intel](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/Cpu/IntelCpu.cs) · [AMD](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/Cpu/Amd17Cpu.cs) · [NVIDIA](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/Gpu/NvidiaGpu.cs)
