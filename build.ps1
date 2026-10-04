# Builds the packaging project (and the native shell extension it pulls in) with VS2022's own
# MSBuild. dotnet build can't build a .wapproj or .vcxproj, and the quoted absolute path to
# MSBuild.exe matches permission rules badly, so every packaging build goes through here.
#
#   powershell -ExecutionPolicy Bypass -File ./build.ps1                     # Debug MSIX
#   powershell -ExecutionPolicy Bypass -File ./build.ps1 -Configuration Release
#
# -ExecutionPolicy Bypass because script execution is disabled on the dev machine.
#
# -CertificateThumbprint signs with a cert from CurrentUser\My instead of the package folder's
# .pfx — for when the .pfx has a password, which is deliberately kept out of this repo.
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string]$CertificateThumbprint = ''
)

$ErrorActionPreference = 'Stop'

$msbuild = 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe'
$wapproj = Join-Path $PSScriptRoot 'src\ClickToSpeech.Package\ClickToSpeech.Package.wapproj'
$appProject = Join-Path $PSScriptRoot 'src\ClickToSpeech.App\ClickToSpeech.App.csproj'
$shellExtensionProject = Join-Path $PSScriptRoot 'src\ClickToSpeech.ShellExtension\ClickToSpeech.ShellExtension.vcxproj'

# A plain `dotnet build` leaves restore output without the win-x64 target the wapproj needs, and
# the wapproj then fails NETSDK1047. Never -t:Restore the wapproj itself (NU1201).
dotnet restore $appProject -r win-x64
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# The shell extension takes WIL as a PackageReference, which the wapproj build doesn't restore for
# it; restore the vcxproj on its own, or pch.h fails on wil/resource.h (C1083).
& $msbuild $shellExtensionProject '-t:Restore' "-p:Configuration=$Configuration" '-p:Platform=x64' '-v:minimal'
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$signing = @()
if ($CertificateThumbprint) {
    $signing = @('-p:PackageCertificateKeyFile=', "-p:PackageCertificateThumbprint=$CertificateThumbprint")
}

& $msbuild $wapproj "-p:Configuration=$Configuration" '-p:Platform=x64' '-p:AppxBundle=Never' @signing '-m' '-v:minimal'
exit $LASTEXITCODE
