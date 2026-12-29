# 现有厂商协议扩展

基线 dev 54aed683dfeb69872a78fd143e78c8557f2a16a5 含 #176（b9052ed）。分支 feat/vendor-protocol-expansion。只读静态研究及离线验证，未连接硬件。开发环境使用既有 #176 源码快照，按远端核对修改文件，.NET 8 Roslyn 单独编译 Core 和测试程序集并用 VSTest 执行，未执行 Windows 解决方案构建。

## 第一阶段

- 游狼 6 款 11 身份沿用两族，新增 USB 录制条件核对。拒绝 3817、错误集合、长度或报告号。参考 [Battery Hub](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js)，上游通用接收器标签不能证明配对型号。
- 达摩鲨按[公开实现](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/darmoshark.cpp)扩展 M3S 与 Nordic 回放。FF31 严格核对 FF18，FF30 仍只认 FF12。N3 缺少协议验证。1915 的 0723 区分 8C/8E，0725、0734 限 8C，拒绝 072D 有线和不同校验布局。共享通道缺少本轮应答归属及驱动共存验证。两品牌无运行授权，无新增 Supported，新增 4 款离线产品、4 个接收器路由，未把有线计作新产品。
- 公共层已有显式 Feature 长度、逐次 CanStart 与 PendingWrites。同步原生调用仍可能阻塞，未增加查询或重试。
- 基线 2569 通过，第一阶段 2581 通过。两次同为 2 失败（hid.dll 的 QueryRunner_WriteFailureReturnsNull、EnginePoll_InvalidPercent_ReturnsAnsweredWithNullPercent）及 1 跳过（Darkrim CRC）。新增均为构造测试。

## 第二阶段

第一阶段提交 a6ec438。因科特改为按型号代码维护能力和许可，已确认 G23 才允许第二步，换型重探。机械师显式验证 21 字节传输并删除完整报文日志。新增 Super Nova 接收器 3537:103E 只读离线匹配，未启用新操作。第二阶段 2582 通过，失败与跳过同基线。下一步核查共享键盘归属。

## 第三阶段

第二阶段提交 903e3c4。收窄共享接收器和报文授权。X87 只保留 MI_03、33/33、ID 0、X87 或历史产品串 2.4G Dongle；通用串仍不能唯一识别本体。S9 限 0/0/64。GANSS 按名单匹配。凌豹禁止跨键鼠复用，狼途同一设置键保留两个执行器，飞智不改变两代档位。2592 通过，失败与跳过同基线。下一步核对大目录及操作级校验。

## 第四阶段

第三阶段提交 886bef6。VGN 验证实际路径全部标记和被动回退规则。ATK 控制路径核对 ID 与长度。狼蛛 HERO 68 Air 逐片和 ACK 沿用本轮操作类型，等待结束复查时限与授权。公共 IsOutput 同时检查 ID、声明长度及实际字节，GetFeature 拒绝额外载荷。两次 2593、2594 通过，失败及跳过同基线。下一步为候选证据、回放与独立复查。

## 第五阶段与跨阶段补证

第四阶段提交 e43cfd5。复查外部实录后新增 GS3075T 运行路由和 23 款游狼 Feature 录制目录。新增独立的 21 字节 Telink 与共享 3854 回放。见[高斯](../hardware/brands/ganss.md)、[游狼](../hardware/brands/gwolves.md)、[达摩鲨](../hardware/brands/darmoshark.md)。候选工具与生产目录隔离。最终 2609 通过、2 失败、1 跳过。代码提交 04bd438，汇总见下。

## 本轮覆盖与证据边界

2026-12-29 完成 18 个品牌的本轮交叉核对。官方驱动页面常只有下载选项、脚本外壳或截断列表。未取得完整清单的格子写“未知”，不把目录条数当成产品数。未运行厂商二进制。证据依次区分真机实录、官方目录或静态实现、开源交叉参考、构造测试。仅按协议事实独立实现，保留既有作者署名。

新增 1 款条件运行产品，无新增插件或被动监听产品。GS3075T 复核外部真机测试，未在 VigilWatt 真机复测。新读数仅电量和充电，默认关。其余新条目的六类能力均未验证，主动许可为零。按独立产品名计，新增 Core 离线覆盖 23 款（游狼 17、达摩鲨 5、Super Nova 1），另有共享 3854 帧。按品牌内 USB 路由计，Core 回放新增 44 个身份（游狼 39、达摩鲨 4、小鸡 1）。GS3075T 使用已有共享号，不增加全项目唯一 USB 编号。独立研究工具另计，禁止相加。

A 为厂商级，B 为多协议族，C 为多产品共用协议，D 为单产品，E 为离线，F 为登记。下表运行数按支持矩阵具名产品统计，品牌内同型号不同链路合并。主动和监听用条件身份或具名条目计，包含早期已有实现。表中未列为运行的新增候选一律待验。大目录明细及官方快照口径见[覆盖审计](../hardware/reference/coverage-audit.md)。

| 厂商与检索入口 | 官方产品 / 身份 | 运行前→后 | 运行协议、主动 / 监听 | 等级与缺口 |
|---|---|---|---|---|
| [游狼](https://mouse.xyz/) | 未知 / 未知 | 0→0 | 0 / 0 | E。mouse.fit 转向动态页面。二手资料的 23 款均需分固件确认，3817 不定本体，3854 有实录仍属共享。 |
| [达摩鲨](https://darmoshark.com/pages/mouse) | 未知 / 未知 | 0→0 | 0 / 0 | E。另见 M2 Pro、M3XS Pro，未确认接口。M3、M3S、N3 与 Nordic 三款仅回放，1001 不能替代 21。 |
| [因科特](https://incott.net/mouse/index.html) | 网页列 5 款 / 未知 | 1→1 | Feature 09，1 / 0 | D。共 7 个代码，6 个代码对应 5 个待验产品，不能继承 89。 |
| [机械师](https://www.machenike.com/driver) | 未知 / 未知 | 1→1 | Feature 51，2 / 0 | D。L7 Arctic / Mix 作为同一签名。M7 Pro、L9 X1 不能继承 51，双链路无稳定本体标识不合并。 |
| [雷神](https://www.thunderobot.com/driver/download/?id=211) | 未知 / 未知 | 1→1 | A0 02，1 / 0 | D。ML903 NearLink Se 只收 A1 02、唯一 0225 及已知长度标签。ML903 其他版本及键盘缺同接口证据。 |
| [瓦尔基里](https://www.valkyrie.com.cn/index.html) | 未知 / 未知 | 1→1 | VK99 推送，0 / 1 | D。VK 87 V2、MAX V2、VK 99 Gaming 无同协议证明；共享 05AC:024F 不启用查询。 |
| [小鸡](https://gamesir.com/pages/gamesir-connect-software) | Connect 列 6 款 / 未知 | 1→1 | G7 心跳，2 / 0 | D。G7 Pro CE 保留。启明星 2 与 Super Nova 仅回放。G7 Pro 8K、Tarantula Pro、Cyclone 2、T3 Lite 需独立映射。 |
| [飞智](https://shops.flydigi.com/pages/game-center) | 未知 / 未知 | 2→2 | 心跳两布局，2 / 0 | C。APEX5 的 11 充电哨兵不能套用 APEX6。APEX4 的 #135 缺对应接口，APEX3、Vader 3/4 待采样。 |
| [高斯](https://www.ganss.cn/page/drives/) | 未知 / 未知 | 2→3 | 20 01 与 AA 10 18，3 / 0 | B。新增 GS3075T。GS3087T、GS104C、GS87C 仅产品资料。F108 Pro 计入狼蛛。 |
| [凌豹](https://www.lingbaoes.com/hub) | 未知 / 未知 | 2→2 | M5PRO Max、K98，2 / 0 | B。F7 与 13 会话隔离。K98 地区版缺实录，不能从同名授权。 |
| [狼途](https://www.langtucn.com/Support) | 未知 / 未知 | 2→2 | T87、T98，1 / 1 | B。保留同名开关和不同执行器，避免改变历史 ID、被动打开方式。T88、L98 三模待证，有线款未证实有电池。 |
| [前行者](https://www.eweadn.cn/driver) | 未知 / 未知 | 2→2 | X87、S9，2 / 0 | B。A5 Pro 仅 DPI 事件。DK 系列和 T75 有候选应答，FF87/88 路由不明。S7、X23 系列需硬件平台依据。 |
| [VGN](https://drive.vgnlab.com.cn/) | 未知 / 171 | 至少 13→至少 13 | 19 个目录族，16 / 89 | A。另有 66 仅登记。KC2、Y2、F1、YJX、WS 按证据分流。2A04/2A0A 保留监听，King 的配置读取不授权。 |
| [ATK / VXE](https://www.atk.store/blogs/news/atk-v-hub-instructions) | 未知 / 287 | 9→9 | FF02、FF05、VIA，16 / 0 | A。HUB 3.2.38 快照 15，另有社区 F58E。其余 272 未映射。11D9 不推断本体，11B6 的 FF04 非电量依据。A9 PRO MAX 可回放，X1、YOGO、Duckbill 不尝试备用命令。 |
| [狼蛛](https://www.aulastar.com/software-firmware/) | 未知 / 局部 52 | 至少 16→至少 16 | 扩展目录 6 / 5，另有独立实现 | B。局部键盘表 49 个未映射。HERO 分片按操作分流，F99 MAX 保留双页，SC360 归英菲克、F108 Pro 归高斯。A700 待证，MINI60 HE 仅回放。 |
| [西伯利亚](https://xiberia.net/h-col-101.html) | 未知 / 未知 | 0→0 | 0 / 0 | F。#94 的 36F9:AA20 两类帧没有双电量点。同名 X7 产品不能作身份依据。 |
| [IQUNIX](https://iqunix.com/pages/iqunix-super-custom-keyboard-kit-user-guide) | 未知 / 未知 | 0→0 | 0 / 0 | F。#87 的 Q101 为鼠标，不能套用键盘软件。A1 50 偏移 8 出现 BC，需第二读数与充电对照。 |
| [御斧](https://github.com/s0ng1v/Octans/issues/142) | 未知 / 未知 | 0→0 | 0 / 0 | E。R87 的 3151:4007 本体与 25A7:2420 接收器不同。FB 与 83 加 7C 校验无法按固件归属。仅回放已有应答。 |

### 离线复核

[研究目录](../hardware/reference/vendor-replay.json)与[脚本](../../scripts/vendor_replay.py)不嵌入应用。输入必须来自同一次脱敏录制并由采集人指明型号和集合。星号标示资料未提供 usage，不代表允许通配认领。返回候选数值，不发布在线状态。R87 仅核对含 ID 的 65 字节，双锚点不成立时拒绝旧值。示例前缀来自外部实录，其余字节补零。ATK 两步回放不能证明配对或时序。

- 运行 `python scripts/test_vendor_replay.py`，三组通过。外部协议依据和固定版本在目录 sources，精确型号与偏移见 replay。独立工具 5 条规则涉及 7 个 USB 身份，另有 10 组只登记资料，含交叉引用。
- 复查 F505/F506 时发现原生成器会覆盖 #172 的产品串和许可。已修生成器，`python scripts/build-vgn-routes.py --check` 逐字节一致。没有改写运行表。
- 复跑全量 2612 项，2609 通过、同基线 2 项缺 hid.dll 失败、1 项跳过。比基线多 40 项，另筛选 521 项协议、授权、归属、发现及回归测试全部通过。Roslyn 直接引用缓存 xUnit 依赖，基线和末轮均有 5 条 CS1701。未执行 MSBuild 解决方案、原生驱动、硬件并发或性能实测。

### 最终复查

按基线重新核对操作、句柄、路由、目录、测试和证据。没有发现仍开放的新增 P0。P1 已修复前行者跨品牌误匹配、高斯产品片段误命中、HERO 操作混用与 VGN 生成器漂移。高斯新路径另检查输入输出描述符、清理排队回复，忙或读错误时不发送。仍需 Windows 验收同型迟到应答、历史通用 X87 指纹与实际固件兼容性，见 CR-201/202。P2 为目录不完整、旧协议常量与狼途双执行器。未对没有证据的路径开放试探或硬件验证。没有新增线程、轮询频率或设备配置操作。

### Windows 验收

在 VS 2022 开发者命令提示符的仓库根目录执行。

```cmd
dotnet build VigilWatt.sln -c Debug -p:Platform=x64 -t:Rebuild
dotnet test src\tests\VigilWatt.Core.Tests\VigilWatt.Core.Tests.csproj -c Debug -p:Platform=x64 --no-build
python scripts/build-vgn-routes.py --check
python scripts/check-vendor-coverage.py --all --strict
python scripts/test_vendor_replay.py
```

1. 关闭品牌开关检查零发包。只在已授权设备上核对 GS3075T 放电、充电、满电和休眠，检查 X87、T87、F87、VK99 不受影响。
2. G23 换绑未知型号后应停在身份步骤，L7 插线后断链接收器不能复用旧值。检查 HERO 逐片撤权、F99 MAX 重复首页、T98 无主动写。
3. VGN F1 MOBA 和 ATK 共享接收器确认产品名、接口、开关、休眠恢复前后无串报。APEX5/6 分开检查充电哨兵。保留时间与脱敏状态字段，不记录路径、序列号或配对信息。
