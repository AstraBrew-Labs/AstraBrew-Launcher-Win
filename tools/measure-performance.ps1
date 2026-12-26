<#
.SYNOPSIS
汇总启动器本地性能记录。只读取明确指定的日志，不启动应用、不访问网络。
.EXAMPLE
.\tools\measure-performance.ps1 -Path .\launcher-20261201.log -Last 30
.EXAMPLE
.\tools\measure-performance.ps1 -Path .\boot.log
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)] [string[]] $Path,
    [ValidateRange(1, 100000)] [int] $Last = 30
)
$ErrorActionPreference = 'Stop'
$series = @{}
function Add-Sample([string]$name, [double]$value) {
    if (!$series.ContainsKey($name)) {
        $series[$name] = New-Object 'System.Collections.Generic.Queue[double]'
    }
    $values = $series[$name]
    if ($values.Count -eq $Last) { [void]$values.Dequeue() }
    $values.Enqueue($value)
}

# 文件顺序由调用方控制；不猜冷启动还是热启动，也不假设所有数据目录在同一路径。
foreach ($file in $Path) {
    $resolved = (Get-Item -LiteralPath $file).FullName
    foreach ($line in [IO.File]::ReadLines($resolved)) {
        if ($line -match '^\[.+?\] overlay hidden after (\d+) ms$') {
            Add-Sample 'boot.overlay' $Matches[1]
            continue
        }
        if ($line -notmatch '^\d{4}-\d{2}-\d{2} [\d:.]+ INFO\s+perf ([A-Za-z0-9._]+) (?:count=\d+ )?(?:processMs|ms)=(\d+(?:\.\d+)?)(?: |$)') { continue }
        Add-Sample $Matches[1] $Matches[2]
        if ($line -match ' app.initMs=(\d+(?:\.\d+)?)$') { Add-Sample 'app.init' $Matches[1] }
    }
}
if (!$series.Count) { throw '没有找到性能记录，请指定 launcher-日期.log 或 boot.log。' }
foreach ($name in ($series.Keys | Sort-Object)) {
    [double[]]$data = $series[$name].ToArray()
    [Array]::Sort($data)
    $n = $data.Length
    $mid = [int][Math]::Floor($n / 2)
    [pscustomobject]@{
        Stage = $name
        Samples = $n
        MedianMs = ($data[$mid] + $data[$mid - 1 + ($n % 2)]) / 2
        P95Ms = $data[[int][Math]::Ceiling($n * 0.95) - 1]
        MaxMs = $data[-1]
    }
}
