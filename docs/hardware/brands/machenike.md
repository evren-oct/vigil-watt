# 机械师 L7 Arctic / L7 Mix

[支持矩阵](../support-matrix.md) · [官方驱动 1.0.0.8 的分析与实录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/docs/machenike.md)

产品串 L7 Mix，接收器 248A:FF4C MI_01，有线 248A:FF4E MI_02，均为 008C:0001、33/33/1001。集合最大 Feature 长度 1001，实际 51 06 状态请求和应答均仅 21 字节。单发后每 10 ms 读一次，最多 20 次，200 ms 后停止继续读取。同步系统调用本身可能超时。

偏移含报告 ID。核对偏移 4 的 8A 24 4E FF，偏移 10 低三位无线为 1、有线为 0。无线还要求 bit3 置位。偏移 11 为百分比，12 为充电标记。外部实录中无线模式从 09 变为 01 时 40 仍保留，不能把旧值当本轮读数。无效帧不判离线。两条链路按接口独立跟踪，不按型号合并不同设备。

在 Windows 对照无线、有线充电、插线后接收器缓存、休眠恢复及禁用插件。核对历史列表是否保留双条目。回放测试见 VendorB5Tests。
