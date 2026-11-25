# Installs the build tools that are missing, then starts the hub. Existing tools are left alone.
$ErrorActionPreference = 'Stop'
function Has($n) { $c = Get-Command $n -ErrorAction SilentlyContinue | Where-Object { $_.Source -notmatch 'WindowsApps' }; return [bool]$c }
function Get-Pkg($id, $extra) {
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) { throw "winget не найден. Обновите 'Установщик приложений' в Microsoft Store или поставьте $id вручную." }
    Write-Host "Устанавливаю $id ..."
    & winget install --id $id -e --source winget --accept-source-agreements --accept-package-agreements @extra
    if ($LASTEXITCODE -ne 0) { throw "$id не установился (код $LASTEXITCODE)." }
}
try {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $vs = if (Test-Path $vswhere) { & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath }
    $need = @()
    if (-not (Has git) -and -not (Test-Path "$env:ProgramFiles\Git\cmd\git.exe")) { $need += 'Git' }
    if (-not (Has cmake) -and -not (Test-Path "$env:ProgramFiles\CMake\bin\cmake.exe")) { $need += 'CMake' }
    if (-not (Has python) -and -not (Has py)) { $need += 'Python' }
    if (-not $vs) { $need += 'Visual Studio Build Tools (C++), несколько ГБ' }
    if ($need.Count) {
        Write-Host "Не хватает: $($need -join ', ')"
        if ((Read-Host 'Установить через winget? (y/n)') -ne 'y') { exit }
        if ($need -contains 'Git') { Get-Pkg 'Git.Git' @() }
        if ($need -contains 'CMake') { Get-Pkg 'Kitware.CMake' @() }
        if ($need -contains 'Python') { Get-Pkg 'Python.Python.3.12' @() }
        if (-not $vs) { Get-Pkg 'Microsoft.VisualStudio.BuildTools' @('--override', '--passive --wait --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended') }
        $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
    } else { Write-Host 'Все инструменты на месте.' }
    Get-ChildItem $PSScriptRoot -Filter *.exe | Unblock-File
    Start-Process "$PSScriptRoot\HamloHub.exe"
} catch { Write-Host "ОШИБКА: $($_.Exception.Message)" -ForegroundColor Red }
