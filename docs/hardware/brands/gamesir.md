# 盖世小鸡 GameSir G7 Pro CE（dongle 3537）

> G7 Pro CE 的证据见 §1。启明星2 的采集摘要和未验证范围另见 §2。

## 1. 盖世小鸡 GameSir G7 Pro CE（dongle VID_3537）—— ✅ 已打通（心跳开流，不依赖官方软件）

### 1.1 接口与身份

dongle 枚举成「Xbox 360 Controller for Windows」+ 一个厂商 HID 集合 `usage_page 0xFFF0 / usage 0x0040`（in=64 / out=64）。这个集合就是官方 Connect 客户端连的那条配置通道（官方日志 `usagePage: 65520, interface: 1`）。

**PID 会变**。实测见过 `0x10B9` 与 `0x0575`。当前[插件候选判定](../../../src/VigilWatt.Core/Plugins/GameSir/GameSirPlugin.cs)要求 VID 3537、上述两个 PID 之一、FFF0/0040、输入输出均为 64 字节。匹配该接口只能说明可进入候选路径。
**两种 PID 的帧布局完全相同**（2026-10-23 实测）：`0x0575` 的 `Col03` 同样报 `usage=0xFFF0/0x0040`，发一帧心跳后 1.5 秒收到 1516 帧 `0x12`，`[35]=0x00`、`[36]=0x64`（100%），与 `0x10B9` 一致，故 `0x12` 的偏移不随 PID 变化。

> 排查提示：曾出现 `0x0575` 连续 49 次「收到 3002 帧但解析不出」。日志现已记录 report ID 分布（`report=0x12×N`），
> 可据此区分"接到别的集合"与"布局变了"——帧数破千而 `report` 里没有 `0x12`，就是前者。


> 注意：这是**手柄**，与 `3537:10B9` 的 XInput 呈现（`IG_00`）是同一物理设备的不同接口。XInput 的 `XInputGetBatteryInformation` 一律报 `batteryType=WIRED / FULL`，是假的，别用。

### 1.2 电量字段（官方 JS 逐行确认）

手柄状态流 report ID = `0x12`（官方 `Values.GamepadKeyStateReportId = 18`）：

```js
parseGamepadState(e){
  const chargeState = e[35];   // 充电状态
  const batteryLevel = e[36];  // 电量百分比
  ...
}
// 渲染层：isCharging: 1 == device.state.chargeState
```

- `[35] == 1` ⇒ 充电中；0 表示放电，其他值未知（100% 且未充电由 `ChargingStateMap` 收尾成"已充满"）。
- `[36]` 直接就是百分比，**不要做 bit7 拆包**——"电量 bit7 = 充电中"是官方另一条 `getDeviceInfo`（`SAPJOYUNI_DEVICEINFO`）路径的编码，套到状态流上会把 100% 之类的高值误读成"充电中 0~27%"。

**真机验证（2026-10-19）**：官方软件运行时抓 1431 帧，`[35]=0x00 / [36]=0x64`，与官方 vuex.json 缓存的 `chargeState:0 / batteryLevel:100` **完全一致**。

### 1.3 ✅ 心跳就是状态流的开关（已打通，不依赖官方软件）

真机实测（2026-10-19，官方 Connect 全程关闭）：

| 操作 | `0x12` 状态流 |
|---|---|
| 什么都不发 | **0 帧** |
| 发一帧心跳 `0F F2 00` | **497 帧 / 6 秒**（约 250 帧/秒） |
| 一帧心跳后按秒统计 | 第 1~2 秒各 250 帧，**第 3 秒起 0 帧** |
| 再发心跳 | 又恢复（315 帧 / 8 秒） |

结论：**dongle 只要收到心跳就开始推状态流，且只维持约 2 秒**。官方客户端每秒发一次心跳来维持它，
`destroy()` 时还会主动发 `Off`——这就是"官方一关就离线"的真正原因，不是解析问题。

心跳帧来自官方 JS 构造器（`bm(e=0) = [15, 242, e]`）：

```
0F F2 00 00 …（report 0x0F，cmd 0xF2，值 0x00，补零到接口声明的 64 字节）
```

**本插件的做法（突发模式）**：每轮轮询（60 秒）发一帧心跳，读 2 秒拿到电量就停，让流自然停止。
这与官方"每秒心跳 + 60 秒轮询电量"的行为同源但写入量更小（1 帧/分钟），且**不再需要官方软件**。

### 1.4 安全与开关

- `ProbeWrites => true`（探测也发心跳），写入受 `PluginEnabled["GameSir"]` + 基类熔断退避双重约束。
- **默认关闭**：要发心跳帧才读得到电量，属主动通信，按社区指南"主动通信默认关闭"处理（issue #24 §二.2）。
  需要时到设置页打开「盖世小鸡」开关。
- 完整窗口无应答仅参与退避，撤权和读取错误不判离线。
  `Silence = 0`：没有常驻被动流，沉默不是判据。
- 与官方 Connect **可以同时开**（句柄可共享，实测互不干扰）。

## 2. 仅离线回放的启明星2（3537:1098）接收器

[Gitee 采集摘要](https://gitee.com/YGWG-LX/vigil-watt/issues/IKRB3I) 的 IG_00、0001/0005 只有 19,600 条相同的 15 字节输入，不适用。另据 [GamesirBatteryTray 源码](https://github.com/WWWyyy452/GamesirBatteryTray/blob/bab189d29a7b60305ce57552067f0eeb5c713aa7/GamesirBatteryTray/GameSirDevice.cs) 与同版 README 的官方日志比对，2.4G 使用 MI_02、FF7A、65/65 字节。未公开具体 Usage，不推断。目前只做离线回放，无法区分迟到回复，不开放自动查询。参考实现的设备信息查询 00 01 01 00 补零。回包按含 ID 计，1–6 非全零，19 为 0–100 百分比。拒绝请求回显，不保存地址，不推断充电或在线。未观察到应答序号，不能据此鉴别同句柄迟到的有效旧包。

有线与其它模式不继承。复测时分别记录两个官方电量读数、断开手柄但保留接收器、重连及插拔充电线的接口和应答。未验证前不声明 Supported。

## Super Nova 仅离线

[接口记录](https://github.com/battery-hub/battery-hub/issues/430)与[参考实现](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js)。3537:103E、FFA0:0001，32 字节输出 07 03 0A 01 补零，64 字节输入 06 要求偏移 2 回显 0A 01。偏移 13 为 FF 只表示充电，1–100 只取电量。拒绝普通状态流，缺少迟到应答关联。
