param([switch]$TestsOnly, [switch]$NoPublish, [string]$OutputDirectory = 'build')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root $OutputDirectory
# In a linked git worktree (where .git is a file), the build goes under the main checkout's build folder, as
# build\worktrees\<worktree folder>, so one antivirus exclusion for that build folder covers every worktree.
# An -OutputDirectory given on the command line is used as it is.
$gitFile = Join-Path $root '.git'
if (-not $PSBoundParameters.ContainsKey('OutputDirectory') -and (Test-Path -LiteralPath $gitFile -PathType Leaf)) {
    $gitLine = Get-Content -LiteralPath $gitFile -TotalCount 1
    if ($gitLine -match '^gitdir:\s*(.+)$') {
        $mainRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent ([IO.Path]::GetFullPath($Matches[1].Trim()))))
        if (Test-Path -LiteralPath (Join-Path $mainRoot '.git') -PathType Container) { $out = Join-Path $mainRoot ('build\worktrees\' + (Split-Path -Leaf $root)) }
    }
}
New-Item -ItemType Directory -Force -Path $out | Out-Null
# Tests that read files of this repository (tests\data) find it here, wherever the test programs are built.
$env:AIUSAGEMANAGER_REPO_ROOT = $root
Write-Output "Build folder: $out"
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.Net.Http.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')
$core = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Where-Object { $_.Name -notin @('Program.cs','PopupForm.cs','TrayContext.cs') } | ForEach-Object { $_.FullName })
& $csc /nologo /utf8output /warn:4 /warnaserror /optimize+ /target:exe "/out:$out\Tests.exe" @refs @core "$root\tests\Tests.cs" "$root\tests\ProviderTests.cs" "$root\tests\GrokWebTests.cs" "$root\tests\WidgetTests.cs" "$root\tests\AlertTests.cs" "$root\tests\ForecastTests.cs" "$root\tests\SnapshotTests.cs" "$root\tests\StatusTests.cs" "$root\tests\WaitingTests.cs" "$root\tests\StartupTests.cs" "$root\tests\NowDoingTests.cs" "$root\tests\NowDoingActionTests.cs" "$root\tests\AiDoneTests.cs" "$root\tests\AiDoneDetailTests.cs" "$root\tests\ReminderTests.cs" "$root\tests\NowDoingCurrentTests.cs" "$root\tests\SharedUsageTests.cs" "$root\tests\AntigravityTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Test compile failed' }
& "$out\Tests.exe"
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
if (!$TestsOnly) {
    $icon = Join-Path $root 'assets\app.ico'
    if (!(Test-Path -LiteralPath $icon)) { throw 'Missing assets/app.ico. Run tools/generate-icon.ps1 first.' }
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
    & $csc /nologo /utf8output /warn:4 /warnaserror /optimize+ /target:winexe /platform:anycpu "/win32manifest:$root\app.manifest" "/win32icon:$icon" "/resource:$icon,AIUsageManager.App.ico" "/out:$out\AIUsageManager.exe" @refs @sources
    if ($LASTEXITCODE -ne 0) { throw 'Application compile failed' }
    Copy-Item -LiteralPath "$root\app.config" -Destination "$out\AIUsageManager.exe.config" -Force
    & $csc /nologo /utf8output /warn:4 /warnaserror /optimize+ /target:exe /main:UiTests "/win32manifest:$root\app.manifest" "/resource:$icon,AIUsageManager.App.ico" "/out:$out\UiTests.exe" @refs @sources "$root\tests\UiTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'UI test compile failed' }
    Copy-Item -LiteralPath "$root\app.config" -Destination "$out\UiTests.exe.config" -Force
    & "$out\UiTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'UI tests failed' }
    & $csc /nologo /utf8output /warn:4 /warnaserror /optimize+ /target:exe "/out:$out\Diagnostics.exe" "/r:$out\AIUsageManager.exe" @refs "$root\tests\Diagnostics.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Diagnostics compile failed' }
    Copy-Item -LiteralPath "$root\app.config" -Destination "$out\Diagnostics.exe.config" -Force
    if (!$NoPublish) {
        Copy-Item -LiteralPath "$out\AIUsageManager.exe" -Destination "$root\AIUsageManager.exe" -Force
        Copy-Item -LiteralPath "$out\AIUsageManager.exe.config" -Destination "$root\AIUsageManager.exe.config" -Force
    }
    Write-Output "Built $out\AIUsageManager.exe"
}
