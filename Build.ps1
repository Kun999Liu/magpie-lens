param([switch]$Test, [switch]$Live, [string]$OutputPath, [string]$PreviewPath)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$sources = @('UsageLedger.cs', 'CodexChats.cs', 'TurnUsage.cs', 'History.cs', 'Desktop.cs', 'OverlayPlacement.cs', 'ComposerLayout.cs',
    'StatusView.cs', 'StatusStripWindow.cs', 'StatusGlyphs.cs', 'TrendChart.cs', 'Dashboard.cs', 'LensIcon.cs', 'Program.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$compilerArgs = @('/nologo', '/utf8output', '/codepage:65001', '/optimize+', '/warnaserror+',
    '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll', '/r:System.Xaml.dll')
$compilerArgs += @('WindowsBase', 'PresentationCore', 'PresentationFramework', 'WindowsFormsIntegration',
    'UIAutomationProvider', 'UIAutomationTypes') |
    ForEach-Object { '/r:' + (Join-Path $framework "WPF\$_.dll") }

if ($Test -or $Live -or $PreviewPath) {
    $testExe = Join-Path ([IO.Path]::GetTempPath()) ('MagpieLensTests-' + [Guid]::NewGuid().ToString('N') + '.exe')
    try {
        $testSources = @('Tests.cs', 'TurnUsageTests.cs', 'StatusStripTests.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
        & $compiler @compilerArgs /target:exe /main:Tests "/out:$testExe" @sources @testSources
        if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
        $testArgs = @(if ($Live) { '--live' })
        if ($PreviewPath) { $testArgs += @('--preview', [IO.Path]::GetFullPath($PreviewPath)) }
        & $testExe @testArgs
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    } finally {
        if (Test-Path -LiteralPath $testExe) { Remove-Item -LiteralPath $testExe }
    }
}

$exe = if ($OutputPath) { [IO.Path]::GetFullPath($OutputPath) } else { Join-Path $PSScriptRoot 'MagpieLens.exe' }
& $compiler @compilerArgs /target:winexe /main:Program "/out:$exe" @sources
if ($LASTEXITCODE -ne 0) { throw 'Magpie Lens build failed.' }
Write-Output ('Built ' + $exe)
