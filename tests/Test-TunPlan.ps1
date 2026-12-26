#requires -Version 7
# Parse only. Never start a TUN instance on this machine.
$ErrorActionPreference='Stop'
$exe=Join-Path $env:ProgramFiles 'Clash Verge\verge-mihomo.exe'
if((Get-FileHash $exe).Hash -ne '98986B574E41F92B22ED65AA42A61AD8CADF886CC7B3F76B722CD73A3A52D878'){throw 'Unverified engine'}
$root=New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot ("../dist/test-results/tun-plan-"+[guid]::NewGuid().ToString('N')))
$cfg=Join-Path $root.FullName 'parser-input.yaml'
function Get-BasketLabRoutes {
    Get-NetRoute -AddressFamily IPv4 -PolicyStore ActiveStore | Where-Object DestinationPrefix -in '0.0.0.0/0','192.0.2.123/32' |
        ForEach-Object {"$($_.DestinationPrefix) $($_.InterfaceIndex) $($_.NextHop) $($_.RouteMetric)"} | Sort-Object
}
$before=@(Get-BasketLabRoutes)
$yaml=@'
mode: rule
allow-lan: false
ipv6: false
find-process-mode: always
tun:
  enable: true
  device: BasketLabOnly
  stack: mixed
  auto-route: true
  strict-route: false
  route-address: [192.0.2.123/32]
  dns-hijack: []
dns: {enable: false}
proxies:
  - {name: LocalRelay, type: socks5, server: 127.0.0.1, port: 65534, udp: true}
rules:
  - 'AND,((IP-CIDR,192.0.2.123/32,no-resolve),(PROCESS-PATH,C:\Lab\GameSample.exe),(NETWORK,UDP)),LocalRelay'
  - 'AND,((IP-CIDR,192.0.2.123/32,no-resolve),(PROCESS-PATH,C:\Lab\GameSample.exe),(NETWORK,TCP)),LocalRelay'
  - MATCH,DIRECT
'@
try {
    foreach($valid in @($true,$false)){
        $inputText=if($valid){$yaml}else{$yaml.Replace(')),LocalRelay',')),UndefinedRelay')}
        Set-Content -LiteralPath $cfg -Value $inputText -Encoding utf8NoBOM
        & $exe -t -d $root.FullName -f $cfg *> (Join-Path $root.FullName "parse-$valid.txt")
        if(($LASTEXITCODE -eq 0) -ne $valid){throw "Unexpected parse result, valid=$valid"}
    }
    $global:LASTEXITCODE=0
}finally{
    if(Test-Path -LiteralPath $cfg){Remove-Item -LiteralPath $cfg}
}
if(($before -join '|') -ne (@(Get-BasketLabRoutes) -join '|')){throw 'Route snapshot changed during test'}
'PASS parser accepted scoped sample and rejected unknown relay. Default and test IPv4 routes unchanged. No TUN started.'
