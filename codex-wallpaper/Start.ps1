$ErrorActionPreference = 'Stop'
$cacheDir = Join-Path $env:LOCALAPPDATA 'CodexWallpaper'
New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Sort-Object Name
$hashes = (($sources | Get-FileHash -Algorithm SHA256) | ForEach-Object { $_.Hash.Substring(0,12) }) -join ''
$exe = Join-Path $cacheDir ("CodexWallpaper-" + $hashes + ".exe")
if (!(Test-Path -LiteralPath $exe)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $tempExe = Join-Path $cacheDir ("build-" + [guid]::NewGuid() + ".exe")
    try {
        & $compiler /nologo /target:winexe /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/lib:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF" /reference:UIAutomationClient.dll /reference:UIAutomationTypes.dll /reference:WindowsBase.dll "/out:$tempExe" $sources.FullName
        if ($LASTEXITCODE) { throw "Compilation failed ($LASTEXITCODE)" }
        if (!(Test-Path -LiteralPath $exe)) { Move-Item -LiteralPath $tempExe -Destination $exe }
    } finally {
        if (Test-Path -LiteralPath $tempExe) { Remove-Item -LiteralPath $tempExe }
    }
}
Start-Process -FilePath $exe -WindowStyle Hidden


