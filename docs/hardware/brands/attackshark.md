# 鲨鱼 AttackShark · X11

[1D57:FA60 的验证状态](../support-matrix.md)。本页仅记录 x11-status，不向同品牌其他设备继承。

接口 000C/0001，Windows 输入长度 5 字节（含报告号）。共享接收器不能确定型号。仅接受消费者集合中 03 55 40、状态 01/03 和百分比；55 是 X11 内层身份，不接收 R1、X6 的十档值。外部 Windows 样本只证明集合存在，没有捕获电量。5 字节来自合成样本，若报告隐藏在受保护集合中则不接管。

## 接入边界

仅监听符合接口条件的输入报告。需要设备自行上报或其他程序触发应答，独立运行可能始终没有读数。只有完整匹配且百分比有效才认领。静默不判离线，连接方式保持未知。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [captures/attackshark-x11/README.md](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/captures/attackshark-x11/README.md)
- [src/drivers/attackshark/hid.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/attackshark/hid.ts)
- [src/drivers/attackshark/hid.test.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/attackshark/hid.test.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

[X11 说明书](https://support.attackshark.com/ATTACKSHARK/X11/X11UserManual.pdf) 仅作型号核对。共享接收器上每一帧均需重新检查内层型号，不得从 PID 得出 X11 电量或连接状态。
