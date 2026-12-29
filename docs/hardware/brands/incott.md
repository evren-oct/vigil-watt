# 因科特 G23

> 身份查询独立授权。型号确认只允许当前句柄本轮读取电量。型号失配请求重探，读取失败不判离线。

[支持矩阵](../support-matrix.md) · [贡献者 #127](https://github.com/evren-oct/vigil-watt/issues/127)

依据 incott-g23-submission.zip 的协议记录、设备列表及日志。只匹配 PIXART Wireless Gaming Mouse 的 093A:522C、MI_02 Col02、FF05:0001、33/33/9、输出 ID 09。Col01 无 Feature，排除有线 622C。接收器共用，不能凭 PID 命名。

每轮通过 IdentityQuery 与 BatteryRead 分步发送 Feature 09，载荷为单字节命令加七个零。先 8F，回显示例 `09 8F 01 02 01 00 F0 00 00` 的偏移 3 必须为 02。再 89，示例 `09 89 43 01 00 01 00 01 5A`，偏移 7 须为 1，偏移 2 低七位须在 0–100。旧回显只重读，首次等 30 ms，后两次各等 20 ms。无应答不判离线，不根据最高位发布充电。

Windows 复测时比较官方读数与原始百分比，检查关机、换鼠标、重新连接和撤销授权后不再更新旧值。

## 共享型号表

[网页驱动](https://incott.net/mouse/index.html)与 [OpenMouse 身份字段](https://github.com/OpenMouse-Project/mouse-protocol/blob/fbb6b751/src/incott/index.ts)交叉核对。8F 含 ID 偏移 2 必须为 01。除 02 外，01 Ghero、03 G24、06 Zero 29、08 / 0E G23V2、09 Zero 39 均只登记。G23V2 的 [09 推送实测](https://github.com/OpenMouse-Project/mouse-protocol/blob/fbb6b751/docs/incott-testing.md)不能授权 G23 的 89 查询；同 PID 还有 Wraith。无 DPI、档位或回报率授权。
