# 游狼 G-Wolves

> 仅离线回放，不注册插件，不认领 USB 或蓝牙。以下为参考实现，逐型号确认 USB 来源、报告 ID 和状态帧后再评估。

[支持矩阵](../support-matrix.md) · [Battery Hub 协议表及厂商网页驱动分析](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L2755-L2799) · [HTX Mini](https://github.com/battery-hub/battery-hub/issues/578) · [Fenrir Pro](https://github.com/battery-hub/battery-hub/issues/546)

仅使用 33E4 下目录指定的 PID 和 FFFF:0001、Feature 65。禁止按 VID 全覆盖。3817 是共享接收器，无法确定当前本体，未纳入。蓝牙和其他接口不进入此路径。

| 型号 | 无线 / 有线 PID | 查询载荷前缀（不含报告 ID 00） |
|---|---|---|
| VUK、HTX Mini | 3917 / 3908、2717 / 2708 | 无线 00 02 8F 01，有线 00 02 8F 00 |
| Fenrir Pro、HSK Pro 2.0、HTXU、HTM Plus | 3617 / 3608、6817 / 6808、5617 / 5608、仅 3808 | 00 00 02 02 00 83 |

按 Windows 含 ID 的帧解析。旧协议要求载荷 A1 02 8F，帧偏移 5/6 为充电及电量。新协议要求载荷首字节 A1 或 A2，帧偏移 4、6 分别为 02、83，偏移 7/8 为充电及电量。电量仅取 1–100，充电仅取 0 或 1。单发后旧协议每 50 ms、新协议每 100 ms 读一次，最多四次。空读、回显或异常返回均不确认离线。

VendorB5Tests 使用构造帧。需按型号、连接方式提供脱敏的描述符和两个电量点，核对插拔、休眠及充电位。不得将参考实现的构造帧当作硬件采集。

## 扩展录制目录

[HaloBattery 固定版本](https://github.com/HeyOkay/HaloBattery/blob/ee15d11bf5a360d84db7ef44b9a38930b18ec0fb/docs/protocols.md)及其 [型号资料](https://github.com/HeyOkay/HaloBattery/blob/ee15d11bf5a360d84db7ef44b9a38930b18ec0fb/src/HaloBattery.Core/Providers/Definitions/gwolves.json)引述 mouse.xyz 的 Config/env-models.json。提取型号和 PID 事实后按本项目重新分组。23 款 49 个 Feature 候选，排除 3817；新补 Fenrir、Fenrir Max、HTS、HTX、HSK、HTR、HT-S 等变体，详见 [目录](../../../src/VigilWatt.Core/Plugins/GWolves/gwolves-catalog.json)。使用 USB、FFFF:0001、65 字节作为本项目回放筛选条件，未证明所有型号均暴露此集合。

[WARG 外部验证](https://github.com/HeyOkay/HaloBattery/issues/82#issuecomment-7681644362)的 3854 接收器另走 FF02:0002、17 字节、08 04，按 55 校验，仅回放电量。其 Feature 长度为零，不可发送上述 Feature 命令，无法唯一识别本体。
