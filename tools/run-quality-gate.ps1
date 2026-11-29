<#
.SYNOPSIS
    诊所处方系统上线质量门禁（一键入口）。

.EXAMPLE
    .\tools\run-quality-gate.ps1
    执行完整检测：构建 + 单元/集成测试 + 覆盖率 + 依赖漏洞 + 部署检查。

.EXAMPLE
    .\tools\run-quality-gate.ps1 -Fast
    仅执行静态检查，数秒完成，适合提交前自检。

.EXAMPLE
    .\tools\run-quality-gate.ps1 -FailOn major
    CI 场景：重大项即判定失败。
#>
param(
    [switch]$Fast,
    [switch]$Open,
    [ValidateSet('blocker', 'major', 'none')]
    [string]$FailOn = 'blocker'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

Push-Location $root
try {
    $cliArgs = @('run', '--project', 'tools/Clinic.QualityGate/Clinic.QualityGate.csproj', '-c', 'Release', '--')
    if ($Fast) { $cliArgs += @('--profile', 'fast') }
    if ($Open) { $cliArgs += '--open' }
    $cliArgs += @('--fail-on', $FailOn)

    & dotnet @cliArgs
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
