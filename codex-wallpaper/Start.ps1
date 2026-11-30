param([switch]$LaunchCodex)
$ErrorActionPreference = 'Stop'
$cacheDir = Join-Path $env:LOCALAPPDATA 'CodexWallpaper'
New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Sort-Object Name
$icons = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'assets') -Filter '*.svg' | Sort-Object Name
$inputs = @($sources) + @($icons)
$hashes = (($inputs | Get-FileHash -Algorithm SHA256) | ForEach-Object { $_.Hash.Substring(0,8) }) -join ''
$exe = Join-Path $cacheDir ("CodexWallpaper-" + $hashes + ".exe")
if (!(Test-Path -LiteralPath $exe)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $tempExe = Join-Path $cacheDir ("build-" + [guid]::NewGuid() + ".exe")
    try {
        $resources = @($icons | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" })
        & $compiler @resources /nologo /target:winexe /optimize+ /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll /r:System.Xml.Linq.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/lib:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF" /reference:UIAutomationClient.dll /reference:UIAutomationTypes.dll /reference:WindowsBase.dll "/out:$tempExe" $sources.FullName
        if ($LASTEXITCODE) { throw "Compilation failed ($LASTEXITCODE)" }
        if (!(Test-Path -LiteralPath $exe)) { Move-Item -LiteralPath $tempExe -Destination $exe }
    } finally {
        if (Test-Path -LiteralPath $tempExe) { Remove-Item -LiteralPath $tempExe }
    }
}
Start-Process -FilePath $exe -WindowStyle Hidden
if ($LaunchCodex) {
    $app = Get-StartApps | Where-Object AppID -Like 'OpenAI.Codex_*!App' | Select-Object -First 1
    if (!$app) { throw '未找到 Codex 桌面应用。' }
    Start-Process explorer.exe -ArgumentList ("shell:AppsFolder\" + $app.AppID) -WindowStyle Hidden
}
