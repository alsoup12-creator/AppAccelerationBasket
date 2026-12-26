# 增强版 0.1.25 本地验证

- tests/run-scenes.ps1 的 11 项检查通过。覆盖启动器单独命中、非回环同端口、UDP 绑定、IPv6 回环、缺失数据、Skydive 回复未知、Edge 控制通道未知、四种场景的界面范围和当前进程真实 TCP / UDP 套接字计数。场景结论用构造数据测试。
- 轻量版运行时通过 dist/场景诊断.cmd 打开独立诊断窗口，窗口有响应，正常关闭。未使用真实游戏或远程控制会话。
- 统计依据见微软的 [TCP 所属进程字段](https://learn.microsoft.com/en-us/windows/win32/api/tcpmib/ns-tcpmib-mib_tcprow_owner_pid) 和 [UDP 所属进程字段](https://learn.microsoft.com/en-us/windows/win32/api/udpmib/ns-udpmib-mib_udprow_owner_pid)。

- tests/run-hot.ps1 使用真实 Chrome、Edge、独立 Mihomo 和临时浏览器资料。测试专用规则仅接受 basket.test，模拟上游仅返回合成数据。保持原始 HTML 连接打开，依次加载三个脚本。两个浏览器的新连接均实测 HTTP → SOCKS5 → HTTP，全程 treeId 相同，初始连接继续送达页面内容。错误授权、direct 及失效授权均被拒绝。Chrome 调用全部撤销，Edge 注入 600 秒的已用时间测试到期分支，未实际等待十分钟。进程组退出后代理监听已关闭。
- tests/engine-smoke.ps1 加载打包用的程序，验证本机 Veee 程序路径和双端口归属，独立启动引擎，切至 SOCKS5 并切回 HTTP，两次回读均符合预期。没有借此访问外部网站。
- 回归测试通过 177 项。控制接口 64，配置恢复 54，名单会话 25，进程树 11，基础测试 19，试验场景 4。
- 未验证真实账号登录、实际出口、性能、所有已建立连接、Brave 或 Vivaldi。未操作日用名单、快捷方式或系统代理。
