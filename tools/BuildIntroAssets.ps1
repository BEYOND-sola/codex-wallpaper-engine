$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$output = Join-Path $env:TEMP ("CodexIntroAssets-" + [guid]::NewGuid() + ".exe")
try {
    & "$framework\csc.exe" /nologo /optimize+ "/out:$output" "/lib:$framework\WPF" /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Xml.Linq.dll "$PSScriptRoot\BuildIntroAssets.cs"
    if ($LASTEXITCODE) { throw 'Asset generator compilation failed' }
    & $output "$PSScriptRoot\..\codex-wallpaper\assets"
    if ($LASTEXITCODE) { throw 'Asset generation failed' }
} finally {
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }
}
