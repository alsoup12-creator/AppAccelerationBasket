# basketctl 0.1.17 · schema 2

CLI 语法为 dist\basketctl.exe 操作名 参数列表，参数按表中顺序逐个传递。成功退出码 0，失败为 1，标准输出一行 UTF-8 JSON。先查 status 和 capabilities。字段包括 schema、ok、code、data、routingVerified。旧单次写入回执含 operation、request，后者对应本次 approval。成功回执须配合只读查询验证。版本 0.1.13 的专用启动名称 launch 保留。

| 工具 | CLI 参数顺序 / MCP 字段名 | 返回或核验方法 |
|---|---|---|
| session | 无 | active、session、expiresUtc、operations、generation、entries。只读，不创建或延长会话 |
| batch-preview | session enable disable select | 按授权范围预览，返回 plan、generation、entries，含 enabled/nextEnabled、selected/nextSelected |
| batch-apply | session plan | 提交预览内容，返回 plan、generation、entries、persisted、audited、liveChanged=false |
| plan | id mode | mode 是 proxy 或 direct。只读预览，检查 state、requiresRestart、applyCommand、observed 与 unknown 相关字段 |
| direct | id approval | 使用 permissions.direct 启动一次，取 treeId 后核对 evidence |
| evidence | id | 返回 observed.nodes、请求模式、采样时间、撤销记录、推测和未知。仅本次获准路由 Job |
| revoke | id approval | 使用 permissions.revoke 撤销余下 launch、direct、revoke 权限，不修改进程或系统 |
| status | 无 | version、pid、apps、loadShape、loadError、retryRequired、网络会话和忙状态。读取失败时 apps=null，其他列表查询返回 load_failed，应停止写操作并由用户核对后在 GUI 重试 |
| capabilities | 无 | 支持的操作、字段、写入标记与有效期 |
| apps | 无 | 所有登记项，含 id、selected、manageable、eligible、permissions |
| config | id | 单项配置、lan、customArguments、lastMode、trackedRootRunning、dedicatedReady |
| pending | 无 | registrations 候选列表与 draftApproval |
| proxy | 无 | current、draft、apply |
| diagnose | 无 | 仅当前配置最近一次手测结果和 UTC 时间，unknown 表示无匹配记录，activeProbe=false |
| tree | id | treeId、rootPid、nodes、health。仅最近一次获准代理或直连 Job，父进程已离开时 parentPid 可空 |
| register | id approval | 使用 pending.registrations 的对应项，复查 config |
| select | id approval | config.selected 应为 true |
| enable | id approval | config.enabled 应为 true |
| disable | id approval | config.enabled 应为 false |
| remove | id approval | apps 不再含该 ID，文件不删除 |
| configure | id approval lan | 复查 config.lan，仅改变下次专用启动直连例外 |
| normal | id approval | pid 与 config.lastMode=Normal，再看 trackedRootRunning |
| launch | id approval | pid 与 treeId，核对 tree 与 config.lastMode=Special |
| draft | approval protocol host port | 取 pending.draftApproval；回执 applied=false，复查 proxy.draft，等待用户本人审阅 |

在旧的单次授权接口中，除 register 与 draft 外，授权值从目标项 permissions 中按同名操作取。launch 同时保留旧字段 approval。id 与 approval 均为 32 位小写十六进制字符串，不能代用。lan 用英文逗号连接最多 32 个唯一私网 IPv4 地址，仅允许 10/8、172.16/12、192.168/16，清空传 clear。protocol 取 HTTP 或 SOCKS5，host 取 127.0.0.1 或 ::1，port 取 1–65535 的整数。其余参数均为字符串。CLI 不接受额外参数。

plan 返回 ready 时仍需执行对应命令才会启动。proxy 对应 launch，direct 对应 direct。approval_required 等待本人授权，manual_test_required 由本人判断是否手测，restart_required 停止写操作，not_supported 不扫描替代程序。证据中的 networkLibraries 数组仅表示发现的常见网络组件，空数组没有匹配，null 表示未采样、不可读或成员超过 64。parentPid 来自父 PID 与创建时间核对，不能证明环境继承。revoked 是本次 Job 有过明确撤销的标记，当前剩余权限以 config 为准。

## 管理会话工作流

1. 读取 status 和 session，核对 active、有效期、授权操作及目标名称对应的唯一 ID。user 只需在 GUI 批准一次普通名单。会话令牌不能用作其他操作的 approval。
2. batch-preview 的四个字段都是必填字符串。enable 和 disable 使用英文逗号连接的 ID，不含空格。select 为一个 ID。每个无需改变的字段传 "-"。禁止重复、交叉、空操作或越权。session 和 plan 都是 32 位小写十六进制标识。MCP tools/call 与命令行共用相同字段和状态。
3. 预览后检查所有变动与任务一致。仅当用户明确要求执行时，用当次 session 和 plan 执行 batch-apply。选择仅更改界面，启用状态一次性原子写入。开启或禁用涉及的条目会清除旧启动授权。失败时回退选中项；文件写入失败保留旧名单。执行前审计不可用会结束会话。结果审计失败时 audited=false，先只读核对，勿重放。
4. 再查 session，核对代数、范围、逐项状态与预览。一次提交推进一个 generation。竞争预览会返回 stale_plan；同一个已完成的 plan 重放原回执。每个会话最多缓存 128 份计划，失效后不重放。unknown_plan、session_inactive、outside_scope、stale_plan、save_failed 等错误均停止写入，先重新读状态。不要复用其他会话或请求额外权限。平台审批边界不变。

## PowerShell 示例

先在应用内批准对应操作，仅执行用户明确指定的命令。以下示例仅提交一个回环草稿。

~~~powershell
$ctl = (Resolve-Path .\dist\basketctl.exe).Path
$permit = (& $ctl pending | ConvertFrom-Json).data.draftApproval
if ($permit) {
    & $ctl draft $permit SOCKS5 127.0.0.1 1080
    & $ctl proxy
}
~~~

## MCP stdio

宿主配置的 command 使用 dist\basketctl.exe 的绝对路径，args 使用 ["mcp"]。每行一条 UTF-8 JSON-RPC 消息，输入上限 16 KiB。支持 initialize、notifications/initialized、ping、tools/list 和 tools/call。用 tools/list 获取 JSON Schema。示例按行发送。

~~~json
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"local","version":"1"}}}
{"jsonrpc":"2.0","method":"notifications/initialized"}
{"jsonrpc":"2.0","id":2,"method":"tools/list"}
{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"apps","arguments":{}}}
~~~

检查 JSON-RPC error、result.isError 与 result.structuredContent.ok。content[0].text 同样包含 JSON 回执。MCP 和 CLI 共用权限、窗口与回执缓存，不能利用另一入口重试授权。

## 故障与一致性

- offline、untrusted_host 表示未找到可用的同目录预览版。CLI 不自动启动界面，不要关闭其他版本以抢占实例。
- invalid_arguments、invalid_lan、unknown_app、not_tracked、not_authorized、not_supported、candidate_changed、busy、already_running 需按原请求核对。禁止伪造参数或授权。
- state_conflict 表示检测到配置变更或无法确认基线，停止写入。配置保存使用同目录临时文件、刷盘和原子替换，替换前校验磁盘版本。不能与任意第三方写入者实现跨程序事务。save_failed 时管理操作回滚。audit_failed 时拒绝执行。ai-audit.log 记录授权、操作意图及结果，结果日志为尽力写入，同一用户可以修改。
- 旧单次授权和每份批量方案最多执行一次。进程内最多保存 256 条近期回执，同载荷重放原回执，更改载荷返回 replay_conflict。已消耗的授权在缓存淘汰后或重启后失效。未进入执行阶段的参数错误或临时忙状态不会消耗授权。
- 连接 1.2 秒，排队 2 秒，服务 I/O 4.5 秒，客户端 6 秒。timeout、disconnected、outcome_unknown 时只读核查，不自动重试。已进入启动阶段无法强制取消。
- 本机命名管道按用户 SID、会话和程序目录区分，拒绝网络身份，4 个接收线程，UI 线程串行执行，请求 1 KiB、响应 256 KiB。过大返回 too_large 或 unavailable。