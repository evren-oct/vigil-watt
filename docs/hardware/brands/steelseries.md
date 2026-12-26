# 赛睿 SteelSeries · Aerox 3 Wireless

[1038:183A/1838 的验证状态](../support-matrix.md)。本页仅记录 aerox3-gen1，不向同品牌其他设备继承。

接口 FFC0/0001，Windows 输入长度 65 字节（含报告号）。有线与接收器分别只收 92、D2 回显。状态低七位 1 至 21 对应 0 至 100%，最高位表示充电。拒绝零码、越界和跨接口回显。外部实测前缀 92 95 与 D2 15 分别为充电和放电 100%，Windows 报告号占位需复测。CS2 版 187A/1878 缺实测，Gen 2 协议不同，均不纳入。DPI 及回报率没有可用的设置读回。另核对 [rivalcfg](https://github.com/flozz/rivalcfg/tree/189ff05f4022d58b9bac5cf388ad4a4b4892fc7f/rivalcfg/devices)（WTFPL v2），两来源有继承关系。

## 接入边界

仅监听符合接口条件的输入报告。需要设备自行上报或其他程序触发应答，独立运行可能始终没有读数。只有完整匹配且百分比有效才认领。静默不判离线，连接方式保持未知。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [实测记录](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/docs/steelseries-testing.md)
- [src/steelseries/aerox3-wireless.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/steelseries/aerox3-wireless.ts)
- [src/drivers/steelseries/aerox3-wireless-hid.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/steelseries/aerox3-wireless-hid.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

## 空电量与无效码

两个 PID 共用分级表，接收器只覆盖回显字节。低七位 01 代表 0%，00 和大于 21 的码无效。仅此目录中匹配的接口按规格放宽读数下限，仍沿用突变过滤。首次认领和持续监听应一致。未从设备缓存或驱动默认值填入 DPI、档位或回报率。

[外部协议说明](https://github.com/flozz/rivalcfg/blob/189ff05f4022d58b9bac5cf388ad4a4b4892fc7f/rivalcfg/devices/aerox3_wireless_wired.py) 支持一基换算，零电量边界未取得真机样本。回归用例覆盖两个回显各 256 种状态字节，并用只读内存流模拟错回显、无效码和充电首档连续到达。拔出及停用时清理协议缓存。
