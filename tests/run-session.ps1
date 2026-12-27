$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $projectRoot ('dist\test-results\'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$uiTest = Join-Path $outputDirectory '应用加速箩筐.exe'
$wpf = Join-Path (Split-Path -Parent $compiler) 'WPF'
$manifest = Join-Path $projectRoot 'src\AppAccelerationBasket.manifest'
& $compiler /nologo /target:winexe /platform:x64 /warn:4 /define:MOCK_STATE /main:BasketForm /out:$uiTest "/win32manifest:$manifest" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Management.dll `
    /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll `
    "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" "/reference:$wpf\WindowsBase.dll" `
    (Join-Path $PSScriptRoot 'SessionFixture.cs') (Join-Path $projectRoot 'src\AppAccelerationBasket.cs') `
    (Join-Path $projectRoot "src\Wire.cs") (Join-Path $projectRoot "src\Recovery.cs") (Join-Path $projectRoot "src\TaskSession.cs") (Join-Path $projectRoot "src\Management.cs") (Join-Path $projectRoot "src\Control.cs") (Join-Path $projectRoot "src\Diagnostics.cs") (Join-Path $projectRoot "src\Scenes.cs") (Join-Path $projectRoot "src\LiveEngine.cs") (Join-Path $projectRoot "src\LaunchTree.cs") (Join-Path $projectRoot "src\AppGroup.cs") (Join-Path $projectRoot "src\PackagedProxy.cs") (Join-Path $projectRoot 'src\SystemProxySession.cs')
if ($LASTEXITCODE -ne 0) { throw 'UI test compilation failed.' }


$cli=Join-Path $outputDirectory 'basketctl.exe'
Copy-Item "$projectRoot\dist\basketctl.exe" $cli
function Check-Session($ok,$label){if(!$ok){throw $label};"PASS $label"}
function Call-Session { & $cli @args | ConvertFrom-Json }
function Wait-Session($file){
    for($i=0;$i -lt 160;$i++){
        if(Test-Path "$outputDirectory\error"){throw (Get-Content "$outputDirectory\error" -Raw)}
        if(Test-Path "$outputDirectory\$file"){return}
        Start-Sleep -Milliseconds 50
    }
    throw "timeout $file"
}
function Send-Fixture($value){
    [IO.File]::WriteAllText("$outputDirectory\pending",$value)
    Move-Item "$outputDirectory\pending" "$outputDirectory\event"
    Wait-Session ack
    Remove-Item -LiteralPath "$outputDirectory\ack"
}
function Stop-Fixture($process){
    Set-Content "$outputDirectory\stop" stop
    if(!$process.WaitForExit(5000)){throw 'fixture timed out'}
}
$a='1'.PadLeft(32,'0');$b='2'.PadLeft(32,'0');$c='3'.PadLeft(32,'0');$m='4'.PadLeft(32,'0')
$file="$outputDirectory\basket.json"
$hostProcess=Start-Process $uiTest -WindowStyle Hidden -PassThru
try{
    Wait-Session ready
    Check-Session ((Call-Session session).data.reason -eq 'off') 'default off'
    Send-Fixture cancel
    Check-Session (!(Call-Session session).data.active) 'GUI cancel'
    Send-Fixture limited
    $restricted=(Call-Session session).data
    Check-Session ($restricted.active -and $restricted.operations.Count -eq 1 -and (Call-Session batch-preview $restricted.session $b - -).code -eq 'outside_scope') 'GUI operation subset'
    Send-Fixture grant
    $scope=(Call-Session session).data
    $sid=$scope.session
    Check-Session ($scope.entries.Count -eq 2 -and $scope.operations.Count -eq 3 -and !$scope.launchAllowed -and !$scope.networkAllowed) 'single GUI approval for two records'
    Check-Session ((Call-Session batch-preview $restricted.session - - $a).code -eq 'session_inactive') 'replaced grant rejected'
    Check-Session ((Call-Session batch-preview $sid $a $a -).code -eq 'invalid_arguments') 'overlap rejected'
    Check-Session ((Call-Session batch-preview $sid - $m -).code -eq 'outside_scope') 'manual record excluded'
    Check-Session ((Call-Session batch-preview $sid $b $c -).code -eq 'outside_scope') 'unapproved member rejects whole set'
    Check-Session ((Call-Session launch $a $sid).code -eq 'not_authorized' -and (Call-Session draft $sid HTTP 127.0.0.1 12345).code -eq 'not_authorized') 'no launch or network grant'
    $hash=(Get-FileHash $file).Hash
    $preview=(Call-Session batch-preview $sid $b $a $b).data
    Check-Session ($preview.entries[0].enabled -and !$preview.entries[0].nextEnabled -and (Get-FileHash $file).Hash -eq $hash) 'preview before and after without save'
    $lock=[IO.File]::Open($file,'Open','Read','Read')
    try{$failed=Call-Session batch-apply $sid $preview.plan}finally{$lock.Dispose()}
    $scope=(Call-Session session).data
    Check-Session ($failed.code -eq 'save_failed' -and (Get-FileHash $file).Hash -eq $hash -and $scope.entries[0].enabled -and !$scope.entries[1].selected) 'atomic rollback including selection'
    $plan=(Call-Session batch-preview $sid $b $a $b).data.plan
    $r=Call-Session batch-apply $sid $plan
    $disk=Get-Content $file -Raw|ConvertFrom-Json
    Check-Session ($r.ok -and $r.data.entries[1].selected -and $disk.Apps[1].Enabled -and !$disk.Apps[0].Enabled -and $disk.Apps[2].Enabled) 'batch commit, persisted, untouched third entry'
    Check-Session ((Call-Session batch-apply $sid $plan).data.generation -eq 1) 'replay same receipt'
    $second=(Call-Session batch-preview $sid $a $b $a).data.plan
    $rpc=@('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}','{"jsonrpc":"2.0","method":"notifications/initialized"}',('{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"batch-apply","arguments":{"session":"'+$sid+'","plan":"'+$second+'"}}}'),'{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"session","arguments":{}}}')
    $responses=@($rpc| & $cli mcp|ForEach-Object{ConvertFrom-Json -InputObject $_})
    $verify=$responses[2].result.structuredContent.data
    Check-Session ($responses[1].result.structuredContent.ok -and $verify.generation -eq 2 -and $verify.entries[0].selected -and $verify.entries[0].enabled -and !$verify.entries[1].enabled) 'MCP repeated select and reverse changes, same session'
    $pair=@((Call-Session batch-preview $sid - - $a).data.plan,(Call-Session batch-preview $sid - - $b).data.plan)
    $clients=foreach($i in 0,1){Start-Process $cli -ArgumentList "batch-apply $sid $($pair[$i])" -WindowStyle Hidden -RedirectStandardOutput "$outputDirectory\$i.json" -PassThru}
    foreach($client in $clients){if(!$client.WaitForExit(7000)){throw 'client timeout'}}
    $codes=foreach($i in 0,1){(Get-Content "$outputDirectory\$i.json" -Raw|ConvertFrom-Json).code}
    Check-Session ($codes -contains 'ok' -and $codes -contains 'stale_plan') 'concurrent plans one winner'
    $helper=Join-Path $outputDirectory 'Invoke-BasketTask.ps1'
    Copy-Item "$projectRoot\Invoke-BasketTask.ps1" $helper
    $before=(Call-Session session).data.generation
    $dry=& $helper -Enable Synthetic2 -Disable Synthetic1 -Select Synthetic2
    Check-Session ($dry.Count -eq 2 -and (Call-Session session).data.generation -eq $before) 'task by name defaults to preview only'
    $refused=$false
    try {& $helper -Enable Synthetic3 -Apply|Out-Null} catch {$refused=$true}
    Check-Session ($refused -and (Call-Session session).data.generation -eq $before) 'task by name outside scope stops'
    & $helper -Enable Synthetic2 -Disable Synthetic1 -Select Synthetic2 -Apply | Out-Null
    $result=(Call-Session session).data
    Check-Session ($result.generation -eq $before+1 -and $result.entries[1].selected -and $result.entries[1].enabled -and !$result.entries[0].enabled) 'named task applies and verifies'
    & $helper -Enable Synthetic1 -Disable Synthetic2 -Apply | Out-Null
    Send-Fixture revoke
    Check-Session ((Call-Session session).data.reason -eq 'revoked' -and (Call-Session batch-apply $sid $plan).code -eq 'session_inactive') 'GUI revoke invalidates receipts'
    Send-Fixture grant
    $failSession=(Call-Session session).data.session
    $deniedPlan=(Call-Session batch-preview $failSession - $a -).data.plan
    $auditLock=[IO.File]::Open("$outputDirectory\ai-audit.log",'Open','Read','Read')
    try{$denied=Call-Session batch-apply $failSession $deniedPlan}finally{$auditLock.Dispose()}
    Check-Session ($denied.code -eq 'audit_failed' -and (Call-Session session).data.reason -eq 'audit_failed' -and (Call-Session config $a).data.enabled) 'audit unavailable ends session without mutation'
    Send-Fixture grant
    Send-Fixture expire
    Check-Session ((Call-Session session).data.reason -eq 'expired') 'expiry with simulated clock boundary'
    Send-Fixture grant
    Send-Fixture change
    Check-Session ((Call-Session session).data.reason -eq 'state_changed') 'identity mutation invalidates grant'
    Send-Fixture grant
    $last=(Call-Session session).data.session
    Send-Fixture new
    Check-Session ((Call-Session batch-preview $last - - ('5'.PadLeft(32,'0'))).code -eq 'outside_scope') 'new registration not authorized'
    $audit=Get-Content "$outputDirectory\ai-audit.log" -Raw
    Check-Session ($audit.Contains('batch-rollback') -and $audit.Contains('session-denied') -and $audit.Contains('batch-done') -and !$audit.Contains($sid)) 'audit events without session secret'
}finally{Stop-Fixture $hostProcess}
Remove-Item -LiteralPath "$outputDirectory\stop","$outputDirectory\ready"
$hostProcess=Start-Process $uiTest -WindowStyle Hidden -PassThru
try{
    Wait-Session ready
    Check-Session (!(Call-Session session).data.active -and (Call-Session batch-preview $last - - $a).code -eq 'session_inactive') 'restart rejects old grant'
}finally{Stop-Fixture $hostProcess}
