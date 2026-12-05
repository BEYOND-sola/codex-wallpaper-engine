$ErrorActionPreference = 'Stop'
if (-not ('DisplayProfile' -as [type])) { Add-Type -Path "$PSScriptRoot\codex-wallpaper\DisplayProfile.cs" }
Write-Host ([DisplayProfile]::Read([IntPtr]::Zero).Recommendation)
& codex plugin marketplace add $PSScriptRoot
if ($LASTEXITCODE) { throw '无法注册本地插件市场。' }
& codex plugin add 'codex-wallpaper@wallpaper-engine-local'
if ($LASTEXITCODE) { throw '插件安装失败。' }
Write-Host '屏幕切换时会自动匹配图标。打开 Codex 后说「打开壁纸面板」即可启动。'
