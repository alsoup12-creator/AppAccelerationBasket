#requires -Version 7
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Name,[ValidateRange(1,10)][int]$Samples=4)
$ErrorActionPreference='Stop'
$ctl=Join-Path $PSScriptRoot 'basketctl.exe'
function Read-BasketSnapshot {
    $r=& $ctl @args | ConvertFrom-Json
    if($LASTEXITCODE -or !$r.ok -or $r.schema -ne 2){throw "无法读取本次观察记录 ($($r.code))"}
    $r.data
}
if((Read-BasketSnapshot status).version -ne '0.1.27'){throw '请检查配套版本'}
$apps=@(Read-BasketSnapshot apps | Where-Object name -eq $Name)
if($apps.Count -ne 1 -or !$apps[0].reviewActive){throw '请确认名称唯一，并在该项右键开启关联分析'}
$id=$apps[0].id
$tree=$null
$hits=@{}
for($n=0;$n -lt $Samples;$n++){
    if($n){Start-Sleep -Milliseconds 600}
    $result=Read-BasketSnapshot evidence $id
    $job=$result.observed
    if(!$job.reviewActive -or $result.revoked -or !$job.treeId -or ($tree -and $tree -cne $job.treeId)){
        throw '本次观察已结束或进程组改变，已停止采样'
    }
    $tree=$job.treeId
    foreach($node in $job.nodes){
        $key="$($node.pid)|$($node.name)"
        if(!$hits.ContainsKey($key)){
            $hits[$key]=[ordered]@{name=$node.name;pid=$node.pid;parentPid=$node.parentPid;seen=0;proxySamples=0;tcpSamples=0;otherTcpSamples=0;udpBoundSamples=0;unknownSamples=0}
        }
        $row=$hits[$key]
        $row.seen++
        $net=$node.network
        if($null -eq $net.tcpEstablished -or $null -eq $net.udpBound){$row.unknownSamples++}
        if($net.tcpEstablished -gt 0){$row.tcpSamples++}
        if($net.tcpToProxy -gt 0){$row.proxySamples++}
        if($null -ne $net.tcpToProxy -and $net.tcpEstablished -gt $net.tcpToProxy){$row.otherTcpSamples++}
        if($net.udpBound -gt 0){$row.udpBoundSamples++}
    }
}
$rows=foreach($item in $hits.Values){[pscustomobject]$item}
[pscustomobject]@{
    app=$Name; samples=$Samples; mode=$result.requested; treeId=$tree; trialPlan=$job.trialPlan
    nodes=@($rows|Sort-Object proxySamples,tcpSamples,udpBoundSamples -Descending)
    routeVerified=$false; businessResult='unknown'; changesApplied=$false
}

