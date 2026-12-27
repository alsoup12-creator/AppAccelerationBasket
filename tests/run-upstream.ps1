# Explicit live test, not part of offline suite.
param([switch]$Live)
if(!$Live){Write-Output 'SKIP public requests (requires -Live)';return}
$ErrorActionPreference = 'Stop'
foreach($port in 15235,15236){
    $listener=Get-NetTCPConnection -State Listen -LocalAddress 127.0.0.1 -LocalPort $port -ErrorAction Stop
    if((Get-Process -Id $listener.OwningProcess).Name -ne 'Veee'){throw "unexpected proxy on port $port"}
}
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
    (Join-Path $PSScriptRoot 'BrowserFixture.cs') (Join-Path $projectRoot 'src\AppAccelerationBasket.cs') `
    (Join-Path $projectRoot "src\Wire.cs") (Join-Path $projectRoot "src\Recovery.cs") (Join-Path $projectRoot "src\TaskSession.cs") (Join-Path $projectRoot "src\Management.cs") (Join-Path $projectRoot "src\Control.cs") (Join-Path $projectRoot "src\Diagnostics.cs") (Join-Path $projectRoot "src\Scenes.cs") (Join-Path $projectRoot "src\LiveEngine.cs") (Join-Path $projectRoot "src\LaunchTree.cs") (Join-Path $projectRoot "src\AppGroup.cs") (Join-Path $projectRoot "src\PackagedProxy.cs") (Join-Path $projectRoot 'src\SystemProxySession.cs')
if ($LASTEXITCODE -ne 0) { throw 'UI test compilation failed.' }

$cli = Join-Path $outputDirectory 'basketctl.exe'
Copy-Item "$projectRoot\dist\basketctl.exe" $cli

Copy-Item "$projectRoot\dist\Measure-BasketTask.ps1" $outputDirectory
python -B "$PSScriptRoot\browsers.py" "$outputDirectory" --live-veee
if($LASTEXITCODE){throw "trial failed"}




