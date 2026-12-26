# 历史样例，0.1.15 测试记录，未在 0.1.16 重新运行。原始日志和 JSON 位于 0.1.15 归档。
# 任务示例与 0.1.15 验收记录

用户说「这个游戏打不开，看看哪些进程需要走已有代理，先给我方案。」

AI 从 apps 定位用户指定的唯一登记项，读 config 和 plan。无需询问进程名。若目标不在支持范围，报告 not_supported 并停止。以下为测试程序模拟的已授权普通游戏链，实际记录保存在 game-plan.json，不能据此承诺支持真实游戏。

| 观察对象 | 可核验事实 | 操作建议 |
| --- | --- | --- |
| GameLauncher | 本次授权的根，成员归属由 Job 确认 | 只对根应用启动方案 |
| GameMain | 父 PID 对应启动器，创建时间相符 | 让它由启动器创建，不单独运行 |
| GameHelper | 父 PID 对应主进程，加载 ws2_32.dll | 可能依赖网络，组件本身不证明流量路径 |
| 单独打开的程序 | 不在该 Job 可观察范围 | 维持未知，不扫描，不纳入 |
| 反作弊、安全服务、系统或控制通道 | 不支持自动路由 | 不操作 |

给用户的答复示例

> 我看到了启动器、游戏和辅助进程。建议只对启动器请求代理，让它创建的进程继承设置。现在程序仍在运行，切换方案要等你正常退出。我没有关闭程序。当前证据无法确定登录或对战流量走哪条线路。

## 如何复核

只读预览可在包根目录执行，目标 ID 取自 apps。下面不会启动应用。

~~~powershell
$ctl = (Resolve-Path .\dist\basketctl.exe).Path
(& $ctl apps | ConvertFrom-Json).data | Select-Object name,id,eligible
$id = Read-Host '选择已授权的普通应用 ID'
& $ctl plan $id proxy
& $ctl plan $id direct
& $ctl evidence $id
~~~

仅当用户明确要求启动、目标受支持且本人已批准时，按 plan 的 applyCommand 从 config.permissions 取同名授权，调用 launch 或 direct，之后核对 evidence 的 observed.treeId。state=restart_required 时不执行。若用户要求撤销，调用已授权的 revoke 或由本人右键撤销。撤销后现有进程的环境不变。

## 本次隔离结果

- control.txt 共 52 项。真实 CLI 和 stdio MCP 请求、隐藏测试窗体的右键菜单事件、单次授权、并发、重放及配置原子性通过。授权弹窗由测试分支模拟，不代表真人交互测试。游戏样例的三个进程逐级检查 HTTP_PROXY，辅助进程向模拟代理送达测试请求。模拟服务没有向外转发。独立直连样例检查清除代理变量和 NO_PROXY，再由子进程通过 curl 请求回环源站。
- regression.txt 共 19 项。模拟系统设置、故障恢复、界面等通过。排除了 VPN 窗口查找。tree.txt 共 11 项。受控三代进程通过回环服务测试代理和直连例外，独立进程隔离、根退出和 PID 复用防护通过。
- 合计 82 项。没有测试真实游戏、实际代理出口、独立登录器、UDP、反作弊或真实第三方 MCP 宿主。仅测试版额外识别 GameMain 和 GameHelper。正式版的应用范围和直接启动要求详见 README.md。
