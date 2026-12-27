$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $projectRoot ('dist\test-results\'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$uiTest = Join-Path $outputDirectory 'Recovery.exe'
$wpf = Join-Path (Split-Path -Parent $compiler) 'WPF'
$manifest = Join-Path $projectRoot 'src\AppAccelerationBasket.manifest'
& $compiler /nologo /target:exe /platform:x64 /warn:4 /define:MOCK_STATE /main:BasketForm /out:$uiTest "/win32manifest:$manifest" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Management.dll `
    /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll `
    "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" "/reference:$wpf\WindowsBase.dll" `
    (Join-Path $PSScriptRoot 'Recovery.cs') (Join-Path $projectRoot 'src\AppAccelerationBasket.cs') `
    (Join-Path $projectRoot "src\Wire.cs") (Join-Path $projectRoot "src\Recovery.cs") (Join-Path $projectRoot "src\TaskSession.cs") (Join-Path $projectRoot "src\Management.cs") (Join-Path $projectRoot "src\Control.cs") (Join-Path $projectRoot "src\Diagnostics.cs") (Join-Path $projectRoot "src\Scenes.cs") (Join-Path $projectRoot "src\LiveEngine.cs") (Join-Path $projectRoot "src\LaunchTree.cs") (Join-Path $projectRoot "src\AppGroup.cs") (Join-Path $projectRoot "src\PackagedProxy.cs") (Join-Path $projectRoot 'src\SystemProxySession.cs')
if ($LASTEXITCODE -ne 0) { throw 'UI test compilation failed.' }

& $uiTest
if($LASTEXITCODE){throw "recovery tests failed"}
foreach($step in 'seed','reload','verify') {
    & $uiTest $step
    if($LASTEXITCODE){throw "Failed $step"}
}
$exe=Join-Path $outputDirectory '应用加速箩筐.exe'
$cli=Join-Path $outputDirectory 'basketctl.exe'
Copy-Item $uiTest $exe
Copy-Item "$projectRoot\dist\basketctl.exe" $cli
$p=Start-Process $exe -WindowStyle Hidden -ArgumentList serve -PassThru
try {
    for($i=0;$i -lt 100 -and !(Test-Path "$outputDirectory\visible");$i++){Start-Sleep -Milliseconds 50}
    $n=[int](Get-Content "$outputDirectory\visible")
    $status=(& $cli status|ConvertFrom-Json).data
    $items=(& $cli apps|ConvertFrom-Json).data
    if($status.pid -ne $p.Id -or $status.apps -ne 3 -or $n -ne 3 -or $items.Count -ne 3 -or $status.loadShape -ne 'array' -or $status.retryRequired){throw "CLI mismatch"}
    "PASS fourth independent startup GUI rows = CLI status.apps = CLI apps length = 3"
} finally {
    Set-Content "$outputDirectory\finish" done
    if(!$p.WaitForExit(5000)){throw "fixture timeout"}
}
