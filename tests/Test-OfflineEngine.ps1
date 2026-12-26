#requires -Version 7
param([string]$Engine='C:\Program Files\Clash Verge\verge-mihomo.exe')
$ErrorActionPreference='Stop'
$root=New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot ("../dist/test-results/engine-"+[guid]::NewGuid().ToString('N')))
$config=Join-Path $root.FullName 'preview.yaml'
# Parser test only. No interception, actual credentials, or live listeners.
$yaml=@'
mode: rule
allow-lan: false
tun:
  enable: false
dns:
  enable: false
proxies:
  - name: MockLocal
    type: socks5
    server: 127.0.0.1
    port: 65534
    udp: false
rules:
  - 'AND,((PROCESS-PATH,C:\BasketTest\SyntheticHelper.exe),(NETWORK,TCP)),MockLocal'
  - 'PROCESS-PATH,C:\BasketTest\SyntheticDirect.exe,DIRECT'
  - MATCH,DIRECT
'@
$yaml|Set-Content $config -Encoding utf8NoBOM
& $Engine -t -d $root.FullName -f $config
if($LASTEXITCODE){throw 'Synthetic rule parse failed'}
'PASS synthetic process-path and TCP rules accepted'
$yaml.Replace(')),MockLocal',')),MissingTarget')|Set-Content $config -Encoding utf8NoBOM
& $Engine -t -d $root.FullName -f $config
if(!$LASTEXITCODE){throw 'Invalid reference unexpectedly accepted'}
$yaml|Set-Content $config -Encoding utf8NoBOM
'PASS invalid reference rejected'
$global:LASTEXITCODE=0
