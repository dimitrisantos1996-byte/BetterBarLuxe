param(
    [Parameter(Mandatory=$true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [string]$OutputDir = (Join-Path $PSScriptRoot 'Releases')
)
$ErrorActionPreference = 'Stop'
$OutputDir = [IO.Path]::GetFullPath($OutputDir)
if ((Test-Path $OutputDir) -and @(Get-ChildItem -LiteralPath $OutputDir -Force).Count -gt 0) {
    throw "Output directory must be empty: $OutputDir"
}
$stage = Join-Path ([IO.Path]::GetTempPath()) ("BBL-pack-"+[Guid]::NewGuid())
$tools = Join-Path $stage 'tools'
$publish = Join-Path $stage 'publish'
try {
    dotnet tool install vpk --version 1.2.0 --tool-path $tools
    if ($LASTEXITCODE) { throw 'Velopack tool installation failed' }
    dotnet publish (Join-Path $PSScriptRoot 'BetterBarApp/BetterBarApp.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false "-p:Version=$Version" -o $publish
    if ($LASTEXITCODE) { throw 'Publish failed' }
    foreach ($name in @('LICENSE','THIRD-PARTY-NOTICES.md')) {
        Copy-Item (Join-Path $PSScriptRoot $name) (Join-Path $publish $name)
    }
    $vpk = Join-Path $tools 'vpk.exe'
    & $vpk pack --packId BetterBarLuxe --packTitle BetterBarLuxe --packVersion $Version --packDir $publish --mainExe BetterBarApp.exe --channel win --outputDir $OutputDir --icon (Join-Path $PSScriptRoot 'BetterBarApp/app.ico')
    if ($LASTEXITCODE) { throw 'Velopack packaging failed' }
    $assets = @(Get-ChildItem -LiteralPath $OutputDir -File)
    if (-not ($assets | Where-Object Name -like '*-Setup.exe') -or -not ($assets | Where-Object Name -like '*-full.nupkg') -or -not (Test-Path (Join-Path $OutputDir 'releases.win.json'))) {
        throw 'Incomplete installer/update feed'
    }
    # Verify that the feed is valid JSON and actually names the full package.
    $feed = Get-Content (Join-Path $OutputDir 'releases.win.json') -Raw | ConvertFrom-Json
    $full = @($assets | Where-Object Name -like '*-full.nupkg')
    if ($full.Count -ne 1 -or -not ($feed.Assets | Where-Object FileName -eq $full[0].Name)) {
        throw 'Release feed does not reference its full package'
    }
    Write-Host "BBL $Version installer and update feed: $OutputDir"
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
