# 美商海盗船 Corsair · SCIMITAR ELITE WIRELESS SE

[1B1C:2B22 的验证状态](../support-matrix.md)。本页仅记录 Bragi GET，不向同品牌其他设备继承。

直连接口 1，FF42/01，未编号的 64 字节正文。外部记录 08 02 0F → 00 02 00 0C 03 对应 780‰；08 02 10 返回 1。应答不回显属性编号，必须由独占且有序的请求上下文配对。不能把电量、状态或其他属性的回复混用。离线解码仅接受调用方已关联的相邻查询对，不能防止其他客户端插帧。接收器 2B00 的槽位和会话不在范围。禁止为读数切换软件模式。另核对 [ckb-next](https://github.com/ckb-next/ckb-next/blob/e22eaf2fba7f93764b4c6d4413bb83eeca75d10a/src/daemon/device_bragi.c)（GPL v2 许可文本）。

## 接入边界

只处理离线样本。没有开启枚举、认领、轮询或写入。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [captures/corsair-scimitar-elite-wireless-se/properties.hex](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/captures/corsair-scimitar-elite-wireless-se/properties.hex)
- [src/corsair/bragi.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/corsair/bragi.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

## 直连属性录制

[同型号的有线与接收器属性记录](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/captures/corsair-scimitar-elite-wireless-se/sweeps.txt) 包含状态码及回复字节 3 到 6。按无符号小端 32 位读完整值，不能截断高位。只解码 2B22 直连槽 0 的已配对样本。测试用零填充恢复未展示的尾部，未把它作为原始全帧。

属性 01 记录值 4，对应设置 1000 Hz。码表取自 Bragi 通用协议，不推断本机支持全部速率。4F 的原始值为 0，按五个物理槽保留零基索引，具体含义尚未与 iCUE 比对。1F、21、22 返回状态 5，不从板载配置推算生效 DPI。接收器、未知属性、错误状态、非零请求填充和缺少配对上下文的孤立应答均不在接入范围。
