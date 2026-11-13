$ErrorActionPreference = 'Stop'

$roots = @('Directory\Background', 'Directory', 'Drive')
$removed = 0

foreach ($root in $roots) {
    $key = "HKCU:\Software\Classes\$root\shell\CmdDockHere"
    if (Test-Path -LiteralPath $key) {
        Remove-Item -LiteralPath $key -Recurse -Force
        $removed++
    }
}

Write-Host "已移除 $removed 个 CmdDock 右键菜单项"
