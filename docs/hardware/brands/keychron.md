# 渴创 Keychron · M6

[3434:D060 的验证状态](../support-matrix.md)。本页仅记录 launcher-m6，不向同品牌其他设备继承。

接口 FFC1/0001，Windows 输入长度 64 字节（含报告号）。只接收直连 M6 的 B4 06。Launcher 模块 20706 的外部分析表明正文偏移 19 为低七位百分比和高位充电。档位和回报率依赖独立的工作模式与档位表，不能仅凭状态帧选择。Link-KM D029 需要配对身份，Z6 Ultra 8K D028 与 VIA 接口均排除。

## 接入边界

仅监听符合接口条件的输入报告。需要设备自行上报或其他程序触发应答，独立运行可能始终没有读数。只有完整匹配且百分比有效才认领。静默不判离线，连接方式保持未知。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [src/keychron/index.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/keychron/index.ts)
- [src/drivers/keychron/mouse-8k-hid.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/keychron/mouse-8k-hid.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。
