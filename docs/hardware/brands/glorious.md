# 格洛瑞 Glorious · Model O 2 PRO 4K/8K

[258A:201B 的验证状态](../support-matrix.md)。本页记录 CORE 2 Feature 和 DPI 按键输入，不向同品牌其他设备继承。

FFFF/0000，未编号 Feature。离线解析器复用被动字段描述，输入是剥离报告号的 64 字节 GET 正文，并非 Input Report。仅接受成功、鼠标目标、2 字节、系统页、电池寄存器。保留原始零值，不模拟界面最低 1%。原始记录 A1 00 02 02 00 83 00 64。需先 SET_REPORT 再 GET_REPORT，未开放该事务。2035 接收器和 D2 分支不继承。

## 接入边界

只处理离线样本。没有开启枚举、认领、轮询或写入。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [captures/glorious-o2-pro-4k8k-wired/core-session.hex](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/captures/glorious-o2-pro-4k8k-wired/core-session.hex)
- [src/glorious-core2/index.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/glorious-core2/index.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

## 接口 1 的 DPI 按键录制

[2026-10-08 USBPcap 整理记录](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/captures/glorious-o2-pro-4k8k-wired/dpi-button-reports.hex) 给出 11 次设备上报，正文有四种不同的档位与坐标轴组合。报告号来自记录说明，解码入口要求调用方提供含报告号的 9 字节输入。04 01 后跟一基档位、两个大端 u16 和两个保留零字节。X、Y 单独读取，不推算总档数。

仅接受 258A:201B、接口 1 的录制。尚缺 Windows 顶层集合及最大输入长度，不能按接口号猜测运行时路由。接口 2 的 Feature 事务与此独立。[CORE 会话](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/captures/glorious-o2-pro-4k8k-wired/README.md) 中回报率来自主机配置，不能作为设备回读。未增加 HID 操作或运行时能力。
