# 达摩鲨 Telink 与 Nordic

> 仅离线回放。无运行插件或开关。下文描述参考协议，待取得真实配对及本体应答再评估接入。

[支持矩阵](../support-matrix.md) · [贡献者 #152](https://github.com/evren-oct/vigil-watt/issues/152) · [协议参考](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/darmoshark.cpp)

Darmoshark Mouse 1.6.5 的 config.xml 将 M3、N3、M3S 分别映射为 FF12、FF10、FF18，三者共享 FF30 和 FF31。只匹配实录 248A:FF30 MI_01、008C:0001、33/33/1001、输出 B2、Darmoshark RF Dongle。8 条输入报告不能代替 Feature 应答，不把 54 E2 当百分比。

查询使用 Feature 51，原始 1001 字节合成缓冲仅用于兼容回归，不是传输长度。偏移含报告 ID。先 03，要求偏移 3 为 8A 24 12 FF 且偏移 7 非零。再 06，要求偏移 2 为 1、偏移 4 再次匹配同一身份、偏移 11 在 0–100。每步校验回显。54 E4 02 中止本轮。仅记录应答前缀，避开配对数据。协议有顺序依赖，使用离线回放验证，目录维护指纹及字段。

Windows 复测需保留脱敏的两步应答、两个不同电量点和官方同步显示，检查换绑 N3、休眠恢复及禁用开关。单测中的 Feature 帧均为构造。

## 短报告与不同平台

[Telink 协议资料](https://github.com/ayasaki-exs/darmoshark-battery/blob/8ae779765ad09f1cb0c2e13500db12c98997d930/docs/PROTOCOL.md)与 [N3 复测讨论](https://github.com/HeyOkay/HaloBattery/issues/616#issuecomment-7424258037)支持长度 21（含 51）。在 FF30/31 的单槽回放中核对两次 248A 与 FF10/12/18，要求连接位及无线模式，零值语义有冲突，短报告暂拒绝 0。无法证明同型号迟到应答属于新事务，不开运行查询。

Nordic 只回放 1915、FF0A:0001、65 字节（含 ID 00），载荷和模 256 为 A1。0723 对 41 00 8C 01 / 41 00 8E 01 分别映射 M3S Pro / M3 Pro Max；0725 和 0734 仅收 8C 的 M3 Pro。含 ID 偏移 7 为电量。072D 有线校验不同，排除。来源见上方协议参考。
