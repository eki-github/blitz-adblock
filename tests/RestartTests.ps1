$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$fixture = Join-Path $repo ('work\tests\'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixture)
# A unique process name keeps a real Blitz session out of the test.
$name = 'FakeBlitz' + [guid]::NewGuid().ToString('N').Substring(0,8)
$fake = Join-Path $fixture ($name+'.exe')
$helper = Join-Path $fixture 'BlitzAdblock.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo "/out:$fake" (Join-Path $PSScriptRoot 'FakeBlitz.cs')
if ($LASTEXITCODE -ne 0) { throw 'Stand-in compilation failed.' }
& $compiler /nologo /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /main:BlitzAdblock.RestartHarness "/resource:$(Join-Path $repo 'src\filter.css'),filter.css" "/out:$helper" $sources (Join-Path $PSScriptRoot 'RestartHarness.cs')
if ($LASTEXITCODE -ne 0) { throw 'Harness compilation failed.' }

function Assert-Session([string]$Case, [string[]]$Expected) {
    $limit = (Get-Date).AddSeconds(20)
    do {
        Start-Sleep -Milliseconds 300
        $lines = @(if (Test-Path -LiteralPath $env:BLITZ_TEST_LOG) { Get-Content -LiteralPath $env:BLITZ_TEST_LOG })
    } while ($lines.Count -lt $Expected.Count -and (Get-Date) -lt $limit)
    Start-Sleep -Seconds 2
    $lines = @(Get-Content -LiteralPath $env:BLITZ_TEST_LOG)
    if (($lines -join '|') -cne ($Expected -join '|')) { throw "${Case}: $($lines -join ' | ')" }
    if (@(Get-Process -Name $name -ErrorAction SilentlyContinue).Count -ne 1) { throw "${Case}: expected one running session." }
}
function Stop-Fixture {
    # Stop helpers first so that none reacts to the stand-in closing.
    Get-Process -Name BlitzAdblock -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $helper } | Stop-Process -Force
    Get-Process -Name $name -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
}
try {
    $env:BLITZ_TEST_EXE = $fake
    $env:BLITZ_TEST_LOG = Join-Path $fixture 'update.log'
    [IO.File]::WriteAllText($env:BLITZ_TEST_LOG+'.pending','')
    Start-Process -FilePath $helper -ArgumentList 'launch' -WindowStyle Hidden
    Assert-Session 'Restart after update' @('patched','standard updated','patched updated')
    Stop-Fixture

    $env:BLITZ_TEST_LOG = Join-Path $fixture 'first.log'
    Start-Process -FilePath $fake -WindowStyle Hidden
    Start-Sleep -Milliseconds 700
    Start-Process -FilePath $helper -ArgumentList 'startup' -WindowStyle Hidden
    Assert-Session 'Blitz started first' @('standard','patched')
    # A second sign-in start must leave the filtered session alone.
    Start-Process -FilePath $helper -ArgumentList 'startup' -WindowStyle Hidden
    Assert-Session 'Already filtered' @('standard','patched')
    Write-Output 'Restart tests passed.'
} finally {
    Stop-Fixture
    $env:BLITZ_TEST_EXE = $null
    $env:BLITZ_TEST_LOG = $null
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
