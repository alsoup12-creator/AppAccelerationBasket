$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $projectRoot ('dist\test-results\'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$uiTest = Join-Path $outputDirectory '应用加速箩筐.exe'
$wpf = Join-Path (Split-Path -Parent $compiler) 'WPF'
$manifest = Join-Path $projectRoot 'src\AppAccelerationBasket.manifest'
& $compiler /nologo /target:winexe /platform:x64 /warn:4 /define:MOCK_STATE /main:Fixture /define:FIXTURE /out:$uiTest "/win32manifest:$manifest" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Management.dll `
    /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll `
    "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" "/reference:$wpf\WindowsBase.dll" `
    (Join-Path $PSScriptRoot 'Fixture.cs') (Join-Path $projectRoot 'src\AppAccelerationBasket.cs') `
    (Join-Path $projectRoot "src\Wire.cs") (Join-Path $projectRoot "src\Recovery.cs") (Join-Path $projectRoot "src\TaskSession.cs") (Join-Path $projectRoot "src\Management.cs") (Join-Path $projectRoot "src\Control.cs") (Join-Path $projectRoot "src\Diagnostics.cs") (Join-Path $projectRoot "src\Scenes.cs") (Join-Path $projectRoot "src\LiveEngine.cs") (Join-Path $projectRoot "src\LaunchTree.cs") (Join-Path $projectRoot "src\AppGroup.cs") (Join-Path $projectRoot "src\PackagedProxy.cs") (Join-Path $projectRoot 'src\SystemProxySession.cs')
if ($LASTEXITCODE -ne 0) { throw 'UI test compilation failed.' }

$cli = Join-Path $outputDirectory 'basketctl.exe'
Copy-Item "$projectRoot\dist\basketctl.exe" $cli
function Assert-Basket($ok,$what) { if(!$ok){throw $what}; "PASS $what" }
function Read-Basket { & $cli @args | ConvertFrom-Json }
function Wait-Marker($name) {
    for($i=0;$i -lt 100;$i++){if(Test-Path "$outputDirectory\$name"){return}; Start-Sleep -Milliseconds 60}
    throw "timeout $name"
}
$fixture = Start-Process $uiTest -ArgumentList 'mock' -PassThru -WindowStyle Hidden
try {
    Wait-Marker ready
    $state,$pipe=Get-Content "$outputDirectory\ready"
    $status=Read-Basket status
    Assert-Basket ($status.ok -and $status.data.pid -eq $fixture.Id -and !$status.data.networkWrite) "same running fixture, no network writes $($status.code)"
    $app=(Read-Basket apps).data[0]
    $id=$app.id
    $key=$app.approval
    $preview=(Read-Basket plan $id proxy).data
    Assert-Basket ($preview.state -eq 'ready' -and !$preview.systemChange -and !$preview.liveMutation -and !$preview.observed) 'proxy preview before launch'
    Assert-Basket ((Read-Basket plan $id anything).code -eq 'invalid_arguments') 'strict routing enum'
    Assert-Basket ($app.name -eq '夹具' -and $key.Length -eq 32 -and !$app.path) 'UTF8, approval, redacted paths'
    $diag=Read-Basket diagnose
    Assert-Basket ($diag.data.lastHandshake -eq 'passed' -and !$diag.routingVerified) 'mock handshake, no routing claim'
    Assert-Basket ((Read-Basket launch $id ('a'*32)).code -eq 'not_authorized') 'invalid approval denied'
    Assert-Basket ((Read-Basket tree $id).code -eq 'not_tracked') 'no side effect'
    Assert-Basket ((Read-Basket launch $id $key extra).code -eq 'invalid_arguments') 'no extra arguments'
    Assert-Basket ((Read-Basket switch).code -eq 'invalid_arguments') 'no system switch'
    foreach($n in 0,999999){
        $client=[IO.Pipes.NamedPipeClientStream]::new('.',$pipe,[IO.Pipes.PipeDirection]::InOut)
        $client.Connect(1000)
        if($n){$client.Write([BitConverter]::GetBytes($n),0,4)}
        $client.Dispose()
    }
    Assert-Basket ((Read-Basket status).ok) 'disconnect and oversized IPC'
    Set-Content "$outputDirectory\pause" pause
    Wait-Marker paused
    Assert-Basket ((Read-Basket launch $id $key).code -eq 'timeout') 'queued write timeout'
    Start-Sleep -Milliseconds 1500
    Assert-Basket ((Read-Basket tree $id).code -eq 'not_tracked') 'expired write cancelled'
    $procs=foreach($n in 1..4) {
        Start-Process $cli -ArgumentList "launch $id $key" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$outputDirectory\$n.json"
    }
    foreach($proc in $procs){if(!$proc.WaitForExit(8000)){throw 'client timeout'}}
    $results=foreach($n in 1..4){Get-Content "$outputDirectory\$n.json" -Raw | ConvertFrom-Json}
    Assert-Basket (($results|Where-Object ok).Count -eq 4 -and ($results.data.pid|Sort-Object -Unique|Measure-Object).Count -eq 1) 'concurrent requests return same receipt'
    Wait-Marker helper-ok
    Assert-Basket (!((Read-Basket evidence $id).data.observed.nodes.name -contains 'GameHelper')) 'no cross-image visibility before review'
    Set-Content "$outputDirectory/review-job" 'review'
    Wait-Marker review-done
    Assert-Basket ((Get-Content "$outputDirectory/review-done") -eq 'True' -and (Read-Basket config $id).data.reviewActive) 'ordinary job review, cancellation and protected exclusion'
    $sample=(Read-Basket evidence $id).data.observed.nodes|Where-Object name -eq 'GameHelper'
    Assert-Basket ($sample.finding -eq "proxy_endpoint_seen") "identify the network helper"
    Assert-Basket ($sample.network.tcpEstablished -ge 1 -and $sample.network.tcpToProxy -eq 1) 'helper established proxy endpoint observed'
    Assert-Basket ($sample.network.udpBound -ge 1 -and $sample.network.udpTraffic -eq 'unknown' -and $sample.network.actualRoute -eq 'unknown') 'UDP binding without claiming packets or route'
    Assert-Basket ($diag.data.target -eq 'api.openai.com' -and $diag.data.proxyPortState -eq 'connected' -and !$diag.data.activeProbe) 'handshake target distinct from proxy port'
    Copy-Item "$projectRoot/dist/Measure-BasketTask.ps1" $outputDirectory
    $measured=& "$outputDirectory/Measure-BasketTask.ps1" -Name '夹具' -Samples 3
    Assert-Basket ($measured.nodes[0].name -eq 'GameHelper' -and $measured.nodes[0].proxySamples -eq 3 -and !$measured.routeVerified -and !$measured.changesApplied) 'three samples by application name highlight helper only'
    Assert-Basket ($measured.trialPlan.state -eq 'candidate' -and $measured.trialPlan.pid -eq $measured.nodes[0].pid -and !$measured.trialPlan.changesApplied) 'preview identifies one stable endpoint candidate'
    Assert-Basket ($measured.trialPlan.reviewedSameImage -eq 1 -and $measured.trialPlan.ruleScope -eq 'image_path_not_window') 'single helper path scope reported without promising PID isolation'
    Set-Content "$outputDirectory/manual-review" 'review'
    Wait-Marker manual-done
    Assert-Basket ((Get-Content "$outputDirectory/manual-done") -eq 'True') 'manual job read-only limits and withdrawal'
    $game=(Read-Basket plan $id proxy).data
    $main=$game.observed.nodes|Where-Object name -eq 'GameMain'
    $helper=$game.observed.nodes|Where-Object name -eq 'GameHelper'
    Assert-Basket ($main.parentPid -eq $game.observed.rootPid -and $helper.parentPid -eq $main.pid -and $helper.action -eq 'inherit_only') 'launcher main helper edges and inherited proxy marker at loopback mock'
    Assert-Basket ($game.independentLauncher -eq 'unknown' -and $game.externalServices -eq 'excluded' -and $game.actualTraffic -eq 'unknown') 'no inferred external routing'
    $game | ConvertTo-Json -Depth 9 | Set-Content "$outputDirectory\game-plan.json" -Encoding utf8
    $tree=Read-Basket tree $id
    Assert-Basket ($tree.data.nodes.pid -contains $results[0].data.pid -and !$tree.routingVerified) 'live job membership'
    Assert-Basket ((Get-Content "$outputDirectory\gui" -Raw) -match '直连.*可启动') 'GUI revoke and preview menu'
    Assert-Basket ((Read-Basket plan $id direct).data.requiresRestart -and (Read-Basket direct $id $app.permissions.direct).code -eq 'restart_required') 'no in-place reroute'
    $direct=(Read-Basket apps).data|Where-Object name -eq '直连夹具'
    $did=$direct.id
    Assert-Basket ((Read-Basket plan $did direct).data.state -eq 'ready' -and (Read-Basket plan $did proxy).data.state -eq 'approval_required') 'per mode scoped plan'
    Assert-Basket ((Read-Basket direct $did $key).code -ne 'ok') 'wrong launch credential rejected'
    $started=Read-Basket direct $did $direct.permissions.direct
    Assert-Basket ($started.ok -and !$started.routingVerified) "direct request $($started.code)"
    Wait-Marker child-result
    Assert-Basket ((Get-Content "$outputDirectory\child-result" -Raw) -eq 'DIRECT') 'child inherited direct hints and reached loopback origin'
    $obs=(Read-Basket evidence $did).data
    Assert-Basket ($obs.observed.nodes.parentPid -contains $started.data.pid -and $obs.unknown -contains 'actual_route' -and $obs.inferred.Count -gt 0) 'job child and uncertainty'
    $cancel=Read-Basket revoke $did $direct.permissions.revoke
    Assert-Basket ($cancel.ok -and !$cancel.data.liveChanged -and (Read-Basket evidence $did).data.revoked -and (Read-Basket tree $did).data.nodes.Count -ge 2) 'revoke preserves live job'
    Assert-Basket ((Read-Basket revoke $id $app.permissions.revoke).ok -and !(Read-Basket config $id).data.permissions.direct) 'revoke cancels unused grants'
    Assert-Basket (!@((Read-Basket evidence $did).data.observed.nodes|Where-Object network).Count) 'revocation disables network samples'
    $after=(Read-Basket plan $id proxy).data.observed
    Assert-Basket (!$after.reviewActive -and !($after.nodes.name -contains 'GameHelper') -and !@($after.nodes|Where-Object network).Count) 'withdrawal removes helpers and plan samples'
    $messages=@(
        '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}'
        '{"jsonrpc":"2.0","method":"notifications/initialized"}'
        '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
        ('{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"tree","arguments":{"id":"'+$id+'"}}}')
        '{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"launch","arguments":{"path":"no"}}}'
        ('x'*17000)
        '{'
        '{"jsonrpc":"2.0","id":5,"method":"ping"}'
    )
    $messages+=('{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"plan","arguments":{"id":"'+$did+'","mode":"proxy"}}}')
    $messages+=('{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"evidence","arguments":{"id":"'+$did+'"}}}')
    $rpc=@($messages| & $cli mcp | ForEach-Object {ConvertFrom-Json -InputObject $_})
    Assert-Basket ($rpc.Count -eq 9 -and $rpc[7].result.structuredContent.data.requiresRestart -and $rpc[8].result.structuredContent.data.revoked -and $rpc[1].result.tools.Count -eq 26 -and $rpc[2].result.structuredContent.data.treeId -eq $tree.data.treeId) 'MCP handshake, tools, shared tree'
    Assert-Basket ($rpc[3].error.code -eq -32602 -and $rpc[4].error.code -eq -32600 -and $rpc[5].error.code -eq -32700 -and $rpc[6].id -eq 5) 'MCP malformed and oversized frames recover'
    Assert-Basket ((Select-String -Path "$state\ai-audit.log" -Pattern ' started ').Count -eq 2) 'two audited starts'
    $cap=(Read-Basket capabilities).data
    Assert-Basket ($cap.operations.Count -eq 26 -and $cap.applyDraft -eq 'gui_only') 'discover 26 operations'
    $pending=(Read-Basket pending).data
    $c=$pending.registrations[0]
    $cid=$c.id
    Assert-Basket ((Read-Basket register $cid ('f'*32)).code -eq 'not_authorized') 'reject unapproved registration'
    $registered=Read-Basket register $cid $c.approval
    Assert-Basket ($registered.ok -and $registered.data.persisted) "register selected candidate $($registered.code)"
    Assert-Basket ((Read-Basket register $cid $c.approval).ok -and (Read-Basket apps).data.Count -eq 4) 'registration replay without duplicate'
    $conf=(Read-Basket config $cid).data
    $auth=$conf.permissions
    Assert-Basket (!$conf.eligible -and $conf.manageable -and $auth.select) 'registered app manageable without execution permission'
    Assert-Basket ((Read-Basket select $id $auth.select).code -eq 'not_authorized') 'reject wrong app'
    Assert-Basket ((Read-Basket normal $cid $auth.select).code -eq 'not_authorized') 'reject wrong operation'
    Assert-Basket ((Read-Basket select $cid $auth.select).ok -and (Read-Basket config $cid).data.selected) 'GUI selection reflected in CLI'
    $file=Join-Path $state 'basket.json'
    $initial=(Get-FileHash $file).Hash
    $disk=[IO.File]::ReadAllBytes($file)
    [IO.File]::AppendAllText($file,' ')
    Assert-Basket ((Read-Basket disable $cid $auth.disable).code -eq 'state_conflict' -and (Read-Basket config $cid).data.enabled) 'external edit preserved'
    [IO.File]::WriteAllBytes($file,$disk)
    Assert-Basket ((Read-Basket disable $cid $auth.disable).ok -and !(Read-Basket config $cid).data.enabled) 'disable'
    Assert-Basket ((Read-Basket enable $cid $auth.enable).ok -and (Read-Basket config $cid).data.enabled) 'enable'
    Assert-Basket ((Read-Basket configure $cid $auth.configure '8.8.8.8').code -eq 'invalid_lan') 'reject public bypass'
    $lan='192.168.1.6,10.0.0.2'
    $change=Read-Basket configure $cid $auth.configure $lan
    Assert-Basket ($change.ok -and ((Get-Content $file -Raw|ConvertFrom-Json).Apps|Where-Object Id -eq $cid).Lan -eq $lan) 'atomic private LAN update'
    Assert-Basket ((Read-Basket configure $cid $auth.configure clear).code -eq 'replay_conflict') 'replay payload mismatch'
    $hash=(Get-FileHash $file).Hash
    $oldProxy=(Read-Basket proxy).data.current
    Assert-Basket ((Read-Basket draft $pending.draftApproval HTTP remote 1080).code -eq 'invalid_arguments') 'reject remote proxy proposal'
    $draftRpc=@($messages[0],$messages[1],('{"jsonrpc":"2.0","id":44,"method":"tools/call","params":{"name":"draft","arguments":{"approval":"'+$pending.draftApproval+'","protocol":"SOCKS5","host":"127.0.0.1","port":1080}}}'))
    $draftRes=@($draftRpc| & $cli mcp|ForEach-Object{ConvertFrom-Json -InputObject $_})
    $proxy=(Read-Basket proxy).data
    Assert-Basket ($draftRes[1].result.structuredContent.ok -and $proxy.draft.protocol -eq 'SOCKS5' -and $proxy.current.port -eq $oldProxy.port -and $hash -eq (Get-FileHash $file).Hash) 'MCP typed draft does not apply or persist'
    $normal=(Read-Basket apps).data | Where-Object name -eq '普通夹具'
    $locked=[IO.File]::Open($file,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try {
        $failed=Read-Basket disable $normal.id $normal.permissions.disable
        Assert-Basket ($failed.code -eq 'save_failed' -and (Read-Basket config $normal.id).data.enabled -and $hash -eq (Get-FileHash $file).Hash) "locked file rollback $($failed.code)"
    } finally {$locked.Dispose()}
    Assert-Basket ((Read-Basket disable $normal.id $normal.permissions.disable).code -eq 'save_failed') 'failed receipt cannot execute on replay'
    $receipt=Read-Basket normal $normal.id $normal.permissions.normal
    Assert-Basket ($receipt.ok -and (Read-Basket config $normal.id).data.trackedRootRunning -and !$receipt.routingVerified) "normal process launch $($receipt.code)"
    Assert-Basket ((Read-Basket normal $normal.id $normal.permissions.normal).data.pid -eq $receipt.data.pid) 'normal receipt replay'
    Assert-Basket ((Read-Basket remove $cid $auth.remove).ok -and (Read-Basket config $cid).code -eq 'unknown_app' -and (Test-Path "$outputDirectory\CandidateFixture.exe")) 'remove keeps executable'
    Set-Content "$outputDirectory\simulate-review" 'fixture only'
    Wait-Marker simulated
    $saved=Get-Content $file -Raw|ConvertFrom-Json
    Assert-Basket ($saved.Proxy.Port -eq 1080 -and $saved.Proxy.Type -eq 'SOCKS5' -and !(Read-Basket proxy).data.draft -and (Read-Basket diagnose).data.lastHandshake -eq 'unknown') 'simulated GUI confirmation commits preview profile and invalidates handshake'
    Assert-Basket ((Get-ChildItem $state -Filter '*.tmp'|Measure-Object).Count -eq 0) 'no pending temporary state files'
} finally {
    Set-Content "$outputDirectory\stop" stop
    if(!$fixture.WaitForExit(6000)){throw 'fixture exit timeout'}
}
Assert-Basket ((Read-Basket status).code -eq 'offline') 'offline after graceful shutdown'
