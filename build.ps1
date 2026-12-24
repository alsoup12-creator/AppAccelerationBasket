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
    $source (Join-Path $projectRoot "src\LaunchTree.cs") (Join-Path $projectRoot "src\PackagedProxy.cs") (Join-Path $projectRoot "src\SystemProxySession.cs")

if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出代码：$LASTEXITCODE"
}

$hash = Get-FileHash -LiteralPath $output -Algorithm SHA256
[IO.File]::WriteAllText($checksum, ("{0}  {1}`r`n" -f $hash.Hash, (Split-Path -Leaf $output)), [Text.UTF8Encoding]::new($false))

Write-Host "构建完成：$output"
Write-Host "SHA256：$($hash.Hash)"
