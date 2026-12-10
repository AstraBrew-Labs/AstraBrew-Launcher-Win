# 更新失败现场诊断：把「更新完打不开」需要看的东西一次性收集到桌面。
#
# 用法（用户机器上）：
#   powershell -NoProfile -ExecutionPolicy Bypass -File diagnose-update.ps1
# 产物：桌面\astrabrew-update-report.txt，直接把这个文件发回来即可。
#
# 只读：不改注册表、不动任何程序文件。

$ErrorActionPreference = 'SilentlyContinue'
$report = New-Object System.Text.StringBuilder

function Write-Section([string]$title) {
    [void]$report.AppendLine('')
    [void]$report.AppendLine('===== ' + $title + ' =====')
}

function Write-Line([string]$text) {
    [void]$report.AppendLine($text)
}

[void]$report.AppendLine('AstraBrew Launcher · 更新诊断')
[void]$report.AppendLine('时间: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
[void]$report.AppendLine('系统: ' + [System.Environment]::OSVersion.VersionString + ' · ' + $env:PROCESSOR_ARCHITECTURE)
[void]$report.AppendLine('用户: ' + $env:USERNAME)

# ---------------------------------------------------------------- 1. 安装形态

Write-Section '1. 安装形态'

$exeCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\AstraBrew Launcher\AstraBrew Launcher.exe'),
    (Join-Path $env:ProgramFiles 'AstraBrew Launcher\AstraBrew Launcher.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'AstraBrew Launcher\AstraBrew Launcher.exe')
) | Where-Object { $_ -and (Test-Path $_) }

if ($exeCandidates.Count -eq 0) {
    Write-Line '常规位置没找到 exe（可能是便携版解压在别处）。'
} else {
    foreach ($e in $exeCandidates) {
        $ver = (Get-Item $e).VersionInfo
        Write-Line "找到: $e"
        Write-Line ("  版本: " + $ver.ProductVersion + " · 修改时间: " + (Get-Item $e).LastWriteTime)
    }
}

$inst = (Get-ItemProperty 'HKCU:\Software\AstraBrew Labs\AstraBrew Launcher' -ErrorAction SilentlyContinue).InstallLocation
Write-Line ('注册表 InstallLocation: ' + $(if ($inst) { $inst } else { '(无)' }))

$uninst = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue |
    ForEach-Object { Get-ItemProperty $_.PSPath } |
    Where-Object { $_.DisplayName -like '*AstraBrew*' } |
    Select-Object DisplayName, DisplayVersion, InstallLocation

if ($uninst) {
    foreach ($u in $uninst) {
        Write-Line ("已注册程序: " + $u.DisplayName + ' ' + $u.DisplayVersion + ' → ' + $u.InstallLocation)
    }
} else {
    Write-Line 'ARP 里没有 AstraBrew 记录（说明是便携版，或已被卸载）'
}

# ---------------------------------------------------------------- 2. 目录完整性

Write-Section '2. 程序目录完整性'

foreach ($e in $exeCandidates) {
    $dir = Split-Path -Parent $e
    $files = Get-ChildItem $dir -Recurse -File -ErrorAction SilentlyContinue
    Write-Line ("目录: $dir · 文件数: " + $files.Count)

    foreach ($need in @('AstraBrew Launcher.exe', 'AstraBrew Launcher.dll', 'AstraBrewLauncher.Updater.exe', 'Assets\Fonts\Nowar-Warcraft-Rounded-CN-Regular.ttf')) {
        $p = Join-Path $dir $need
        Write-Line ("  " + $need + ": " + $(if (Test-Path $p) { '在' } else { '缺失' }))
    }

    foreach ($residue in @('.old', '.new')) {
        $p = $dir + $residue
        if (Test-Path $p) {
            Write-Line ("  残留目录 " + $residue + ": 存在（" + (Get-ChildItem $p -Recurse -File -ErrorAction SilentlyContinue).Count + " 个文件）")
        }
    }

    # 便携版常见的「同级 .old / .new」
    $parent = Split-Path -Parent $dir
    Get-ChildItem $parent -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like ((Split-Path -Leaf $dir) + '.*') } |
        ForEach-Object { Write-Line ("  同级残留: " + $_.FullName) }
}

# ---------------------------------------------------------------- 3. 更新日志

Write-Section '3. 更新日志（关键）'

$updateLog = Join-Path $env:TEMP 'astrabrew-launcher\update.log'
if (Test-Path $updateLog) {
    Write-Line ("文件: $updateLog · 大小 " + (Get-Item $updateLog).Length)
    Write-Line '--- 最后 40 行 ---'
    Get-Content $updateLog -Tail 40 | ForEach-Object { Write-Line $_ }
} else {
    Write-Line '没有 update.log（说明这台机器上没有走过更新器的更新流程）'
}

# ---------------------------------------------------------------- 4. 启动器日志

Write-Section '4. 启动器运行日志'

$runtimeDir = Join-Path $env:APPDATA 'AstraBrew Launcher\logs\runtime'
if (Test-Path $runtimeDir) {
    $latest = Get-ChildItem $runtimeDir -Filter 'launcher-*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($latest) {
        Write-Line ("文件: " + $latest.FullName + ' · 修改时间 ' + $latest.LastWriteTime)
        Write-Line '--- 最后 30 行 ---'
        Get-Content $latest.FullName -Tail 30 | ForEach-Object { Write-Line $_ }
    }
} else {
    Write-Line "没有运行日志目录: $runtimeDir"
}

# ---------------------------------------------------------------- 5. 进程 / 互斥量

Write-Section '5. 进程与更新锁'

foreach ($name in @('AstraBrew Launcher', 'AstraBrewLauncher.Updater')) {
    $p = Get-Process -Name $name -ErrorAction SilentlyContinue
    Write-Line ($name + ': ' + $(if ($p) { '在运行 pid=' + ($p.Id -join ',') } else { '未运行' }))
}

$hasMutex = $false
try {
    $m = [System.Threading.Mutex]::OpenExisting('Local\AstraBrewLauncher.Updating')
    $hasMutex = $true
    $m.Dispose()
} catch { }
Write-Line ('更新互斥量 Local\AstraBrewLauncher.Updating: ' + $(if ($hasMutex) { '仍被持有（更新未结束 / 更新器残留）' } else { '未持有' }))

# ---------------------------------------------------------------- 6. 事件日志

Write-Section '6. 最近的程序错误事件'

$start = (Get-Date).AddDays(-7)
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $start; Level = 2 } -ErrorAction SilentlyContinue |
    Where-Object { $_.Message -like '*AstraBrew*' } |
    Select-Object -First 8 |
    ForEach-Object {
        Write-Line ('[' + $_.TimeCreated + '] ' + $_.ProviderName)
        Write-Line ('  ' + (($_.Message -split "`n")[0..2] -join ' '))
    }

# ---------------------------------------------------------------- 输出

$out = Join-Path ([Environment]::GetFolderPath('Desktop')) 'astrabrew-update-report.txt'
[System.IO.File]::WriteAllText($out, $report.ToString(), (New-Object System.Text.UTF8Encoding($true)))

Write-Host ''
Write-Host '诊断报告已生成：' -ForegroundColor Green
Write-Host "  $out"
Write-Host ''
Write-Host '把这个文件发回来即可定位问题。' -ForegroundColor DarkGray
