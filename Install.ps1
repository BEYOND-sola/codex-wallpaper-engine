$ErrorActionPreference = 'Stop'
if (-not ('DisplayProfile' -as [type])) { Add-Type -Path "$PSScriptRoot\codex-wallpaper\DisplayProfile.cs" }
Write-Host ([DisplayProfile]::Read([IntPtr]::Zero).Recommendation)
& codex plugin marketplace add $PSScriptRoot
if ($LASTEXITCODE) { throw '无法注册本地插件市场。' }
& codex plugin add 'codex-wallpaper@wallpaper-engine-local'
if ($LASTEXITCODE) { throw '插件安装失败。' }
& "$PSScriptRoot\codex-wallpaper\Start.ps1" -InstallShortcut
Write-Host '已安装 Codex-Wallpaper。双击桌面入口可启动 Codex，点击右下角三个点打开壁纸库。'
