# 黑爵 Ajazz · NJ07 MC

[A8A4:2167 的验证状态](../support-matrix.md)。本页仅记录 nj07-v1，不向同品牌其他设备继承。

接口 FF01/0010，Windows 输入长度 64 字节（含报告号）。仅直连身份。外部资料给出面板 nacodex.yjx2012.com 的 V1 命令 30，正文偏移 7、8 为电量及充电。输入报告号 F0 仅有外部测试支持，待复测。接收器 A8A5 和共享 3151:402D 不纳入。与 [AK870](../devices/ak870-ml903.md) 分流，鼠标禁止走键盘 Feature 查询，键盘无应答只退避。

## 接入边界

仅监听符合接口条件的输入报告。需要设备自行上报或其他程序触发应答，独立运行可能始终没有读数。只有完整匹配且百分比有效才认领。静默不判离线，连接方式保持未知。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [src/ajazz/index.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/ajazz/index.ts)
- [src/drivers/ajazz/hid.test.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/ajazz/hid.test.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

[NACODEX 面板](https://nacodex.yjx2012.com/) 为外部资料列出的入口，未取得可核验版本。仅映射充电码 0 和 1，其他值保留未知。
