param([switch]$LaunchCodex,[switch]$InstallShortcut)
$ErrorActionPreference = 'Stop'
# Keep the executable outside versioned plugin caches and MSIX LocalAppData redirection.
$cacheDir = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.codex\wallpaper-runtime'
$legacyDir = Join-Path $env:LOCALAPPDATA 'CodexWallpaper'
New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Sort-Object Name
$assets = Join-Path $PSScriptRoot 'assets'
$page = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'Glass.xaml')
$shader = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'Galaxy.hlsl')
$icons = @(Get-ChildItem -LiteralPath (Join-Path $assets 'intro') -Recurse -File | Sort-Object FullName)
$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot '.codex-plugin\plugin.json') -Raw -Encoding UTF8 | ConvertFrom-Json).version
# Serialize setup so two starts cannot race an executable or shortcut replacement.
$setup = [Threading.Mutex]::new($false,'Local\CodexWallpaperSetup')
try { $locked=$setup.WaitOne(30000) } catch [Threading.AbandonedMutexException] { $locked=$true }
if (!$locked) { $setup.Dispose(); throw '壁纸插件正在更新，请稍后再试。' }
try {
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $manifest = foreach ($file in (@($sources) + $icons + $page + $shader + (Get-Item -LiteralPath $PSCommandPath))) {
        $stream = $file.OpenRead()
        try { $file.FullName.Substring($PSScriptRoot.Length) + '=' + [BitConverter]::ToString($sha.ComputeHash($stream)) }
        finally { $stream.Dispose() }
    }
    $hash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($manifest -join "|")))).Replace('-','')
} finally { $sha.Dispose() }
$exe = Join-Path $cacheDir 'CodexWallpaper.exe'
$stamp = Join-Path $cacheDir 'build.txt'
$build = "$version-$hash"
$update = !(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath $stamp) -or ([IO.File]::ReadAllText($stamp) -ne $build)
if ($update) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $tempExe = Join-Path $cacheDir ("build-" + [guid]::NewGuid() + ".exe")
    try {
        $resources = @($icons | ForEach-Object { $name = $_.FullName.Substring($assets.Length+1).Replace('\','.')
            "/resource:$($_.FullName),$name" })
        & $compiler @resources "/resource:$($shader.FullName),Galaxy.hlsl" "/resource:$($page.FullName),Glass.xaml" /r:WindowsFormsIntegration.dll /nologo /target:winexe /unsafe /optimize+ /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll /r:System.Xml.Linq.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/lib:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF" /reference:UIAutomationClient.dll /reference:UIAutomationTypes.dll /reference:WindowsBase.dll "/out:$tempExe" $sources.FullName
        if ($LASTEXITCODE) { throw "Compilation failed ($LASTEXITCODE)" }
        # Close only the earlier companion, after a successful build.
        if (!('WallpaperSetupWindow' -as [type])) {
            Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class WallpaperSetupWindow {
    [DllImport("user32",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(IntPtr cls,string name);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h,out int id);
    [DllImport("shell32",CharSet=CharSet.Unicode,ExactSpelling=true)] public static extern void SHChangeNotify(int ev,int flags,string path,IntPtr unused);
    [DllImport("user32")] public static extern bool PostMessage(IntPtr h,int message,IntPtr w,IntPtr l);
}
"@
        }
        $window=[WallpaperSetupWindow]::FindWindow([IntPtr]::Zero,'Codex 壁纸控制')
        if ($window -ne [IntPtr]::Zero) {
            $ownerId=0
            [void][WallpaperSetupWindow]::GetWindowThreadProcessId($window,[ref]$ownerId)
            $owner=Get-Process -Id $ownerId -ErrorAction SilentlyContinue
            if ($owner -and ($owner.Path -eq $exe -or $owner.Path -match '\\CodexWallpaper\\CodexWallpaper-[a-f0-9]{24,96}\.exe$')) {
                if (![WallpaperSetupWindow]::PostMessage($window,16,[IntPtr]::Zero,[IntPtr]::Zero) -or !$owner.WaitForExit(7000)) {
                    throw '旧版插件未退出，保留原版。请退出壁纸插件后重试。'
                }
            }
        }
        if (Test-Path -LiteralPath $exe) {
            [IO.File]::Replace($tempExe,$exe,(Join-Path $cacheDir 'previous.bak'))
        } else { [IO.File]::Move($tempExe,$exe) }
        [IO.File]::WriteAllText($stamp,$build)
    } finally {
        if (Test-Path -LiteralPath $tempExe) { Remove-Item -LiteralPath $tempExe }
    }
}
$settings=Join-Path $cacheDir 'settings.json'
if (!(Test-Path -LiteralPath $settings)) {
    $legacy=Join-Path $legacyDir 'settings.json'
    if (Test-Path -LiteralPath $legacy) { Copy-Item -LiteralPath $legacy -Destination $settings }
}
$shell=New-Object -ComObject WScript.Shell
$desktop=[Environment]::GetFolderPath('DesktopDirectory')
$main=Join-Path $desktop 'Codex-Wallpaper.lnk'
$login=Join-Path ([Environment]::GetFolderPath('Startup')) 'Codex 壁纸后台.lnk'
$icon=Join-Path $cacheDir 'Codex-HD.ico'

function Update-WallpaperIcon {
    # Keep all native sizes, including the 256px PNG. ExtractAssociatedIcon
    # would save just the current small shell image and lose the other sizes.
    if (!$update -and (Test-Path -LiteralPath $icon)) { return }
    try {
        $app=Get-Process ChatGPT,Codex -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -like '*\OpenAI.Codex_*' } | Select-Object -First 1
        $appDir=if ($app) { Split-Path -Parent $app.Path } else {
            $package=Get-AppxPackage -Name OpenAI.Codex -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($package) { Join-Path $package.InstallLocation 'app' }
        }
        if (!$appDir) { return }
        foreach ($file in 'icon-chatgpt.ico','chatgpt-app-dark.ico') {
            $source=Join-Path $appDir "resources\$file"
            if (!(Test-Path -LiteralPath $source)) { continue }
            if (!(Test-Path -LiteralPath $icon) -or (Get-FileHash $icon).Hash -ne (Get-FileHash $source).Hash) {
                Copy-Item -LiteralPath $source -Destination $icon -Force
            }
            return
        }
    } catch { Write-Warning '未能更新 Codex 高清图标，保留现有图标。' }
}

function Test-WallpaperLink($link) {
    return ($link.TargetPath -eq $exe -or
        $link.TargetPath -match '\\CodexWallpaper\\CodexWallpaper-[a-f0-9]{24,96}\.exe$' -or
        ($link.TargetPath -match '\\(powershell|pwsh)\.exe$' -and $link.Arguments -match '[/\\]codex-wallpaper[/\\](?:[0-9.]+[/\\])?Start\.ps1'))
}
function Set-WallpaperLink([string]$path,[string]$arguments) {
    $link=$shell.CreateShortcut($path)
    $iconPath=if(Test-Path -LiteralPath $icon){$icon}else{$exe}
    if ($link.TargetPath -eq $exe -and $link.Arguments -ceq $arguments -and
        ($link.IconLocation -replace ',\s*0$', '') -eq $iconPath -and !$update) { return }
    $link.TargetPath=$exe
    $link.Arguments=$arguments
    $link.WorkingDirectory=$cacheDir
    $link.WindowStyle=1
    $link.IconLocation=$iconPath+',0'
    $link.Description="Codex-Wallpaper $version"
    $link.Save()
    if ('WallpaperSetupWindow' -as [type]) {
        # Notify Explorer about this item only; leave the rest of its cache intact.
        [WallpaperSetupWindow]::SHChangeNotify(0x2000,0x5,$path,[IntPtr]::Zero)
    }
    $saved=$shell.CreateShortcut($path)
    if ($saved.TargetPath -ne $exe -or $saved.Arguments -ne $arguments) { throw "快捷方式保存失败 $path" }
}
$managed=@(Get-ChildItem -LiteralPath $desktop -Filter '*.lnk' -File -Force | Where-Object {
    $_.BaseName -match '^Codex[- _]Wallpaper(?:$|[ ._(\-（])' -and (Test-WallpaperLink ($shell.CreateShortcut($_.FullName)))
})
if ($InstallShortcut -or $managed.Count) {
    if ((Test-Path -LiteralPath $main) -and !(Test-WallpaperLink ($shell.CreateShortcut($main)))) {
        throw "桌面存在同名的其他快捷方式，已保留 $main"
    }
    Update-WallpaperIcon
    Set-WallpaperLink $main '--launch'
    foreach ($duplicate in $managed) {
        if ($duplicate.FullName -ne $main) { Remove-Item -LiteralPath $duplicate.FullName }
    }
}
# Preserve the user's login preference; only repair an existing plugin entry.
if ((Test-Path -LiteralPath $login) -and (Test-WallpaperLink ($shell.CreateShortcut($login)))) {
    Set-WallpaperLink $login ''
}
if ($LaunchCodex) { Start-Process -FilePath $exe -ArgumentList '--launch' -WindowStyle Hidden }
else { Start-Process -FilePath $exe -WindowStyle Hidden }
} finally {
    $setup.ReleaseMutex()
    $setup.Dispose()
}
