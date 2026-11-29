param(
    [string]$AppPath = (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) '..\dist\CmdDock.exe')
)

$ErrorActionPreference = 'Stop'

$resolvedApp = [IO.Path]::GetFullPath($AppPath)
if (-not (Test-Path -LiteralPath $resolvedApp -PathType Leaf)) {
    throw "找不到 CmdDock.exe：$resolvedApp"
}

$label = '在此目录下创建cmd'
$command = '"{0}" --directory "%V\."' -f $resolvedApp
$icon = '"{0}",0' -f $resolvedApp
$roots = @('Directory\Background', 'Directory', 'Drive')

foreach ($root in $roots) {
    $key = "HKCU:\Software\Classes\$root\shell\CmdDockHere"
    New-Item -Path $key -Force | Out-Null
    Set-Item -Path $key -Value $label
    New-ItemProperty -Path $key -Name 'Icon' -Value $icon -PropertyType String -Force | Out-Null
    New-ItemProperty -Path $key -Name 'Position' -Value 'Top' -PropertyType String -Force | Out-Null
    New-Item -Path "$key\command" -Force | Out-Null
    Set-Item -Path "$key\command" -Value $command
}

Write-Host "已添加资源管理器右键菜单：$label"
Write-Host "CmdDock：$resolvedApp"
