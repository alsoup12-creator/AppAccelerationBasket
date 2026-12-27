$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$source = Join-Path $projectRoot "src\AppAccelerationBasket.cs"
$manifest = Join-Path $projectRoot "src\AppAccelerationBasket.manifest"
$outputDirectory = Join-Path $projectRoot "dist"
$output = Join-Path $outputDirectory "应用加速箩筐.exe"
$checksum = Join-Path $outputDirectory "SHA256SUMS.txt"

$compilerCandidates = @(
    "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)
$compiler = $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $compiler) {
    throw "没有找到 .NET Framework C# 编译器。"
}

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$wpf = Join-Path (Split-Path -Parent $compiler) "WPF"

& $compiler /nologo /target:winexe /platform:x64 /warn:4 /optimize+ /out:$output "/win32manifest:$manifest" `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Management.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Web.Extensions.dll `
    /reference:Microsoft.CSharp.dll `
    "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" "/reference:$wpf\WindowsBase.dll" `
    $source (Join-Path $projectRoot "src\Wire.cs") (Join-Path $projectRoot "src\Recovery.cs") (Join-Path $projectRoot "src\TaskSession.cs") (Join-Path $projectRoot "src\Management.cs") (Join-Path $projectRoot "src\Control.cs") (Join-Path $projectRoot "src\Diagnostics.cs") (Join-Path $projectRoot "src\Scenes.cs") (Join-Path $projectRoot "src\LiveEngine.cs") (Join-Path $projectRoot "src\LaunchTree.cs") (Join-Path $projectRoot "src\AppGroup.cs") (Join-Path $projectRoot "src\PackagedProxy.cs") (Join-Path $projectRoot "src\SystemProxySession.cs")

if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出代码：$LASTEXITCODE"
}

$cli = Join-Path $outputDirectory "basketctl.exe"
& $compiler /nologo /target:exe /platform:x64 /optimize+ /out:$cli /reference:System.Web.Extensions.dll (Join-Path $projectRoot "src\Wire.cs") (Join-Path $projectRoot "src\Cli.cs")
if ($LASTEXITCODE -ne 0) { throw "CLI build failed" }
$helper=Join-Path $outputDirectory "Invoke-BasketTask.ps1"
Copy-Item (Join-Path $projectRoot "Invoke-BasketTask.ps1") $helper -Force
$measure=Join-Path $outputDirectory 'Measure-BasketTask.ps1'
Copy-Item (Join-Path $projectRoot 'Measure-BasketTask.ps1') $measure -Force
$scenes=Join-Path $outputDirectory '场景诊断.cmd'
[IO.File]::WriteAllText($scenes,"@echo off`r`nchcp 65001 >nul`r`nstart `"`" `"%~dp0应用加速箩筐.exe`" --scenes`r`n",[Text.UTF8Encoding]::new($false))
$lines = foreach ($artifact in @($output,$cli,$helper,$measure,$scenes)) { "{0}  {1}" -f (Get-FileHash -LiteralPath $artifact).Hash,(Split-Path -Leaf $artifact) }
[IO.File]::WriteAllLines($checksum,$lines,[Text.UTF8Encoding]::new($false))
$lines
