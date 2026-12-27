# 增强版 0.1.28 本地验证

- tests/run-tree.ps1 通过 20 项。实际启动临时主程序、子进程、孙进程并使用回环代理，三代均继承代理环境、连接测试端口。独立同名程序未自动加入，系统控制台宿主不计入主列表。验证列表数字、悬停提示、主进程退出后后代继续归组。
- 组外候选通过测试专用随机文件名模拟，核对确认前后、身份过期拒绝、退出移除，以及不改变 Windows 作业成员和 AI 审阅权限。没有启动真实 Steam、MapleStory、GTA、Skydive 或 Dot。观察到代理端口连接不等于转发成功。

- 本轮另通过控制接口 64 项、基础测试 19 项、场景 23 项及 Chrome、Edge 各一次回环切换测试。

## 0.1.27 历史记录

- tests/run-scenes.ps1 的 23 项通过。修正 0.1.26 的格式化参数错位，已逐项核对八个计数。在同一快照内检查预设目标与相关程序已建立 TCP 连接的非回环 IP 交集，排除等待建立、范围外进程和跨快照重合。只输出命中快照次数。
- python -B tests/udp-routing.py --tunnel 使用两个路径不同、同名且内容相同的模拟程序。同一目标的 UDP 和 TCP 各测八次。直接发包均抵达本机目标，通过固定回环隧道时仅选定路径命中模拟中继。退出后两个监听端口能重新绑定，另四次直接请求均成功。此处程序主动连接隧道端口，没有透明接管系统流量。另行运行不带参数的六次 UDP 回送也通过。
- tests/Test-TunPlan.ps1 仅使用引擎 -t 解析单个测试地址的样例并拒绝不存在的代理。检查前后 IPv4 默认路由和测试地址路由快照一致。没有创建网卡、改路由或验证 TUN 启停恢复。配置解析通过不保证所有参数在运行时生效。
- Chrome 和 Edge 的本地模拟切换、进程树 11 项、基础测试 19 项和试验场景 4 项通过。未测试真实游戏、指令、账号或远程控制。
- 后续应在独立 Windows 环境检查虚拟网卡启用前后，同目标的无关程序、DNS、IPv6、引擎异常退出及系统路由恢复。参考 [TUN 路由范围](https://wiki.metacubex.one/config/inbound/tun/)、[路径规则](https://wiki.metacubex.one/config/rules/)与[固定隧道](https://wiki.metacubex.one/config/inbound/listeners/tunnel/)。

## 0.1.26 历史记录（场景摘要旧计数不可采用）

- tests/run-scenes.ps1 通过 17 项，包括等待连接独立计数、UDP 协商接受、拒绝、不支持、无效端口和截断响应。实际调用编译后程序中的 CheckLocalUdp，本机 Veee 接受协商。协议见 [RFC 1928](https://www.rfc-editor.org/rfc/rfc1928.html)。
- python -B tests/udp-routing.py 用两个独立路径的模拟程序和回环 SOCKS5 中继，在不开 TUN、不改系统代理的情况下运行。指定程序直接发包到达本地目标，经引擎发包命中模拟中继，其他程序经引擎仍走本地目标。三种情形各两次，均收到匹配的唯一载荷。仅验证 IPv4 及显式代理。没有通过真实 Veee 发送游戏数据。
- python -B tests/loopback.py 通过 12 次 TCP 请求，覆盖规则启用前、启用后、撤销后。Chrome 和 Edge 的模拟切换通过。进程树 11 项、基础测试 19 项、试验场景 4 项通过。
- 本轮未启用虚拟网卡或修改系统路由。进程路径规则只能处理已进入引擎的流量。若研究 [Mihomo TUN](https://wiki.metacubex.one/config/inbound/tun/)，应先在隔离环境核对路由影响、无关应用和退出恢复。

## 上一版 0.1.25 的记录

- tests/run-scenes.ps1 的 11 项检查通过。覆盖启动器单独命中、非回环同端口、UDP 绑定、IPv6 回环、缺失数据、Skydive 回复未知、Edge 控制通道未知、四种场景的界面范围和当前进程真实 TCP / UDP 套接字计数。场景结论用构造数据测试。
- 轻量版运行时通过 dist/场景诊断.cmd 打开独立诊断窗口，窗口有响应，正常关闭。未使用真实游戏或远程控制会话。
- 统计依据见微软的 [TCP 所属进程字段](https://learn.microsoft.com/en-us/windows/win32/api/tcpmib/ns-tcpmib-mib_tcprow_owner_pid) 和 [UDP 所属进程字段](https://learn.microsoft.com/en-us/windows/win32/api/udpmib/ns-udpmib-mib_udprow_owner_pid)。

- tests/run-hot.ps1 使用真实 Chrome、Edge、独立 Mihomo 和临时浏览器资料。测试专用规则仅接受 basket.test，模拟上游仅返回合成数据。保持原始 HTML 连接打开，依次加载三个脚本。两个浏览器的新连接均实测 HTTP → SOCKS5 → HTTP，全程 treeId 相同，初始连接继续送达页面内容。错误授权、direct 及失效授权均被拒绝。Chrome 调用全部撤销，Edge 注入 600 秒的已用时间测试到期分支，未实际等待十分钟。进程组退出后代理监听已关闭。
- tests/engine-smoke.ps1 加载打包用的程序，验证本机 Veee 程序路径和双端口归属，独立启动引擎，切至 SOCKS5 并切回 HTTP，两次回读均符合预期。没有借此访问外部网站。
- 回归测试通过 177 项。控制接口 64，配置恢复 54，名单会话 25，进程树 11，基础测试 19，试验场景 4。
- 未验证真实账号登录、实际出口、性能、所有已建立连接、Brave 或 Vivaldi。未操作日用名单、快捷方式或系统代理。
