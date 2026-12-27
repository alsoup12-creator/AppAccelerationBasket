## 一次启动，查看哪些进程连过代理

这是 Windows x64 增强版预发布。日常只需轻量版的用户可以继续使用 [v0.1.18](https://github.com/alsoup12-creator/AppAccelerationBasket/releases/tag/v0.1.18)，无需切换。

### 使用方法

1. 下载 **enhanced-v0.1.28-windows-x64.zip**，解压到新目录，保留原安装目录。正常退出轻量版主程序，运行 `dist\应用加速箩筐.exe`。沿用原有名单与专用浏览器资料目录。
2. 选中应用，按原来的方式专用启动。主列表会显示类似「3 个进程 · 2 个连过代理」。鼠标悬停查看各进程状态。启动器退出后，仍在运行的子进程继续留在组内。
3. 遇到「有待确认的游戏」，点击「进程树」→「核对游戏」，核对程序路径后决定是否加入本次观察。启动后 5 分钟内可发现部分由平台代启动的 MapleStory 和 GTA 游戏进程。

### 使用范围

- 分组随本次启动生效，不重复添加名单项，不自动扩大 AI 权限。专用启动的子进程通常继承代理环境，程序也可能自行覆盖。确认组外游戏只增加观察范围，不会重启游戏或强制改变已有连接。
- 「连过代理」表示采样时曾看到该进程连接指定代理端口。短连接可能漏采，不能据此认定全部流量已转发或游戏已提速。
- 只想排查时可单独运行 `dist\场景诊断.cmd`，无需关闭轻量版。新增 UDP 协商检查、TCP 等待连接计数和共用目标地址提示。自动归组无需 TUN 或另装分流引擎。
- 已用模拟程序验证三代进程归组、无关进程排除和组外候选确认。尚未验证真实游戏、Skydive 指令或 Dot 远程控制的修复效果。

[测试报告](https://github.com/alsoup12-creator/AppAccelerationBasket/blob/enhanced-v0.1.28/TEST-REPORT.md) · [完整说明](https://github.com/alsoup12-creator/AppAccelerationBasket/blob/enhanced-v0.1.28/README.md)
