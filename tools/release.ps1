# Publishes a GitHub release: builds the single-file exe, zips it as Prumo-<version>-win-x64.zip
# (Prumo.exe at the zip root, same format the in-app updater expects) and creates the release with gh.
# Needs gh logged in (gh auth login). Run from anywhere:
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1 [-Notes "texto"] [-NoUpload]
param([string]$Notes = '', [switch]$NoUpload)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$csproj = Join-Path $repo 'src\Prumo\Prumo.csproj'
$version = ([xml](Get-Content $csproj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$tag = "v$version"
$zipName = "Prumo-$version-win-x64.zip"
$out = Join-Path $repo 'publish'
$stage = Join-Path $out "release-$tag"

if (git -C $repo status --porcelain) { throw 'Commit or stash the changes first.' }

Write-Host "1/3 Building $tag..."
dotnet publish $csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o $out -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

Write-Host "2/3 Packing $zipName..."
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $out 'Prumo.exe') (Join-Path $stage 'Prumo.exe') -Force
$zip = Join-Path $out $zipName
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage 'Prumo.exe') -DestinationPath $zip -Force
Remove-Item $stage -Recurse -Force

if ($NoUpload) { Write-Host "Zip ready at $zip (not uploaded)."; return }

Write-Host "3/3 Publishing $tag on GitHub..."
if (-not (git -C $repo tag --list $tag)) { git -C $repo tag $tag }
git -C $repo push origin HEAD --tags
if ($LASTEXITCODE -ne 0) { throw 'git push failed.' }
if (-not $Notes) { $Notes = "Prumo $version" }
$notesFile = Join-Path $env:TEMP "prumo-release-$version.md"
Set-Content -Path $notesFile -Value $Notes -Encoding UTF8
$existing = & gh release view $tag -R iSamigor/Prumo 2>$null
if ($LASTEXITCODE -eq 0) { & gh release upload $tag $zip -R iSamigor/Prumo --clobber }
else { & gh release create $tag $zip -R iSamigor/Prumo --title $tag --notes-file $notesFile }
if ($LASTEXITCODE -ne 0) { throw 'gh release failed.' }
Write-Host "Released $tag."
