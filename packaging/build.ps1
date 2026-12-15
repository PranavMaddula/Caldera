# Publishes one self-contained win-x64 folder and packages it as a portable ZIP and, when Inno Setup is available, an installer.
# Usage: .\packaging\build.ps1 [-Iscc C:\path\to\ISCC.exe]
param([string]$Iscc = "")
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $repo "artifacts"
$app = Join-Path $out "Caldera"

$userDotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { "dotnet" } elseif (Test-Path $userDotnet) { $userDotnet } else { throw "The .NET 10 SDK was not found." }

$project = Join-Path $repo "src\Caldera\Caldera.csproj"
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Select-Object -First 1

if (Test-Path $app) { Remove-Item $app -Recurse -Force }
& $dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=none -o $app --nologo
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

# Notices: Caldera is GPL-3.0; the folder also redistributes the .NET runtime (MIT and third-party notices).
Copy-Item (Join-Path $repo "LICENSE"), (Join-Path $repo "THIRD-PARTY-NOTICES.md") $app
# The packaged README has no repository around it, so its images and links to other pages point to GitHub.
$github = "PranavMaddula/Caldera"
$readme = [IO.File]::ReadAllText((Join-Path $repo "README.md"))
$readme = $readme -replace '(?<=[("])docs/images/', "https://raw.githubusercontent.com/$github/v$version/docs/images/"
$readme = $readme -replace '(?<=[("])(CHANGELOG|CONTRIBUTING)\.md', "https://github.com/$github/blob/v$version/`$1.md"
[IO.File]::WriteAllText((Join-Path $app "README.md"), $readme)
$dotnetRoot = Split-Path (Get-Command $dotnet).Source -Parent
New-Item -ItemType Directory -Force "$app\licenses" | Out-Null
Copy-Item "$dotnetRoot\LICENSE.txt" "$app\licenses\dotnet-LICENSE.txt"
Copy-Item "$dotnetRoot\ThirdPartyNotices.txt" "$app\licenses\dotnet-ThirdPartyNotices.txt"

$zip = Join-Path $out "Caldera-$version-win-x64-portable.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $app -DestinationPath $zip
"ZIP: $zip"

if (-not $Iscc) {
    $Iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) { Write-Warning "Inno Setup was not found, so no installer was built. Pass -Iscc <path to ISCC.exe>."; return }
& $Iscc /Qp "/DAppVersion=$version" "/DSourceDir=$app" "/O$out" (Join-Path $PSScriptRoot "Caldera.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed." }
"Installer: $out\Caldera-$version-win-x64-setup.exe"
