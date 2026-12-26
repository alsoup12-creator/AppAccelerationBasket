#requires -Version 7.0
[CmdletBinding()]
param([string[]]$Enable=@(),[string[]]$Disable=@(),[string]$Select,[switch]$Apply)
$ErrorActionPreference='Stop'
$ctl=Join-Path $PSScriptRoot 'basketctl.exe'
function Invoke-BasketCli {
    $reply=& $ctl @args | ConvertFrom-Json
    if($LASTEXITCODE -ne 0 -or !$reply.ok -or $reply.schema -ne 2){throw "basketctl $($args[0]) failed ($($reply.code)). Verify current state before any further writes."}
    return $reply.data
}
function Resolve-Entry([string]$name){
    $hits=@($scope.entries|Where-Object {$_.name -eq $name})
    if([string]::IsNullOrWhiteSpace($name) -or $hits.Count -ne 1 -or $hits[0].id -cnotmatch '^[a-f0-9]{32}$'){throw 'Each name must match exactly one approved entry.'}
    return $hits[0].id
}
function Join-EntryIds([string[]]$names){
    if(!$names.Count){return '-'}
    return (($names|ForEach-Object { Resolve-Entry $_ }) -join ',')
}
$state=Invoke-BasketCli status
if($state.version -ne '0.1.17' -or $state.retryRequired){throw 'Check preview version and list load status.'}
$scope=Invoke-BasketCli session
if(!$scope.active){throw 'No active GUI management session.'}
$on=Join-EntryIds $Enable
$off=Join-EntryIds $Disable
$focus=if($Select){Resolve-Entry $Select}else{'-'}
$preview=Invoke-BasketCli batch-preview $scope.session $on $off $focus
$preview.entries|Select-Object name,enabled,nextEnabled,selected,nextSelected
if(!$Apply){return}
$receipt=Invoke-BasketCli batch-apply $scope.session $preview.plan
$check=Invoke-BasketCli session
if(!$check.active -or $check.session -ne $scope.session -or $check.generation -ne $receipt.generation -or $receipt.liveChanged -or !$receipt.audited){throw 'State changed or audit incomplete. Review the session without retrying.'}
foreach($row in $preview.entries) {
    $actual=@($check.entries|Where-Object id -eq $row.id)
    if($actual.Count -ne 1 -or $actual[0].enabled -ne $row.nextEnabled -or $actual[0].selected -ne $row.nextSelected){throw 'Verification failed. Do not retry automatically.'}
}
Write-Information "Verified generation $($check.generation). No process or network change." -InformationAction Continue