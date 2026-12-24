<#
.SYNOPSIS
Publishes RDCore.Web.Host as the RDWeb extension of an RDCore platform.

.DESCRIPTION
The host is published to <PlatformRoot>/Extensions/RDCore.Web/, and `rdc describe-ext` writes its extension.manifest.json there: the language server
discovers the extension by that manifest, and loads it when "RDCore.Web" is in its Allowed list. The manifest records the SHA-512 of the executable, so
nothing may change the executable after this script runs.

The host is published and described in <PlatformRoot>/.publish/Extensions/RDCore.Web/, which then takes the place of the extension's folder, so that no
file of an earlier publish stays in it. A publish that fails leaves the extension that was there as it was. <PlatformRoot>/.publish is deleted at the end.
When the previous extension cannot be put back, it stays in <PlatformRoot>/.publish/previous and the script says so. A program that runs RDWeb from the
extension's folder has to be stopped first.

The platform's rdc describes the extension, through the dotnet host (`dotnet runtime/rdc.dll`, the root's rdc being one file), so a tree published for
another system is described the same way.
It describes it as an unsigned local build (`--unsafe-dev-mode`), as PlatformPublish.ps1 does for the extensions it publishes.
Before 1.0, the platform's RDCore.SDK must have the same major and minor version as the one RDCore.Web is built on: a platform does not load an extension
built on another minor version. The script does not check it.

.PARAMETER PlatformRoot
The folder of the platform: the one that holds rdc, runtime/ and Extensions/.

.PARAMETER Configuration
The build configuration: Release unless given.

.PARAMETER RuntimeIdentifier
The system the extension is published for (win-x64, linux-x64, osx-arm64); the .NET SDK's own unless given. Only that system's native files are copied.

.PARAMETER SdkVersion
The RDCore.SDK package version to build on, when it is not the one Directory.Build.props sets.

.PARAMETER HostingVersion
The RDCore.Runtime.Hosting package version to build on, when it is not the one Directory.Build.props sets.

.PARAMETER Feed
A package folder or feed to restore from as well, for an RDCore.SDK or RDCore.Runtime.Hosting package that is not published.

.EXAMPLE
./PublishExtension.ps1 -PlatformRoot C:/rdcore
#>
param(
    [Parameter(Mandatory)] [string] $PlatformRoot,
    [string] $Configuration = "Release",
    [string] $RuntimeIdentifier,
    [string] $SdkVersion,
    [string] $HostingVersion,
    [string] $Feed
)

$ErrorActionPreference = "Stop"

# the provider's path, which .NET's methods read too.
$root = (Resolve-Path -LiteralPath $PlatformRoot).ProviderPath
if (-not (Test-Path -LiteralPath (Join-Path $root "runtime/rdc.dll")))
{
    throw "'$root' is not the folder of a platform: it has no runtime/rdc.dll."
}

$extensions = Join-Path $root "Extensions"
$extensionFolder = Join-Path $extensions "RDCore.Web"
# the publish is made and described here, outside Extensions/, where the language server would read its manifest. describe-ext describes only an extension
# in a folder of the Extensions/ of the root it is given, so .publish has one and is that root. Only .publish and the extension's folder are deleted or moved.
$work = Join-Path $root ".publish"
$staging = Join-Path $work "Extensions/RDCore.Web"
$previous = Join-Path $work "previous"

# Puts the previous extension back when its place is empty (a swap that failed or was cut off), then deletes .publish. It throws before the delete when
# the previous extension cannot be put back: the only copy is never deleted.
function Clear-PublishFolder
{
    if ((Test-Path -LiteralPath $previous) -and -not (Test-Path -LiteralPath $extensionFolder))
    {
        try
        {
            [IO.Directory]::CreateDirectory($extensions) | Out-Null
            [IO.Directory]::Move($previous, $extensionFolder)
        }
        catch { throw "The previous extension is in '$previous' and could not be moved back to '$extensionFolder': $($_.Exception.Message)" }
    }
    if (Test-Path -LiteralPath $work)
    {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}

# Windows renames a folder whose program is running, which would leave that program without its files. An executable or a library that cannot be opened
# for writing is in use.
function Assert-NotInUse
{
    if (-not (Test-Path -LiteralPath $extensionFolder)) { return }
    foreach ($file in Get-ChildItem -LiteralPath $extensionFolder -Recurse -File -Force | Where-Object { $_.Extension -in ".exe", ".dll", "" })
    {
        try { [IO.File]::Open($file.FullName, "Open", "ReadWrite", "None").Close() }
        catch [IO.IOException] { throw "'$($file.FullName)' is in use. Stop the program that runs RDWeb from '$extensionFolder', then publish again." }
        catch [UnauthorizedAccessException] { } # a read-only file.
    }
}

$project = Join-Path $PSScriptRoot "RDCore.Web.Host/RDCore.Web.Host.csproj"
# without a system, a publish copies the native files of every system.
if (-not $RuntimeIdentifier)
{
    $RuntimeIdentifier = "$(& dotnet msbuild $project "-getProperty:NETCoreSdkPortableRuntimeIdentifier")".Trim()
    if ($LASTEXITCODE -ne 0 -or -not $RuntimeIdentifier)
    {
        throw "The .NET SDK did not say which system it runs on (exit $LASTEXITCODE): pass -RuntimeIdentifier."
    }
}

Clear-PublishFolder
Assert-NotInUse

$arguments = @("publish", $project, "-c", $Configuration, "-o", $staging, "-r", $RuntimeIdentifier, "--self-contained", "false")
if ($SdkVersion) { $arguments += "-p:RDCoreSdkVersion=$SdkVersion" }
if ($HostingVersion) { $arguments += "-p:RDCoreHostingVersion=$HostingVersion" }
if ($Feed) { $arguments += "-p:RestoreAdditionalProjectSources=$Feed" }

try
{
    & dotnet @arguments | Out-Host
    if ($LASTEXITCODE -ne 0)
    {
        throw "dotnet publish failed (exit $LASTEXITCODE)."
    }

    # the executable has the .exe of Windows when it is published for Windows.
    $forWindows = $RuntimeIdentifier.StartsWith("win", [StringComparison]::OrdinalIgnoreCase)
    $executable = if ($forWindows) { "RDCore.Web.Host.exe" } else { "RDCore.Web.Host" }

    # relative to the folder it runs in, so that no folder name of the platform root is in the path. The root describe-ext is given is .publish, two folders
    # up; the platform's rdc is one folder above that.
    Push-Location -LiteralPath $staging
    try
    {
        & dotnet "../../../runtime/rdc.dll" describe-ext $executable --description "RDCore.Web: the diagnostics of the endpoints of RD-VBA controllers." `
            --overwrite --unsafe-dev-mode --platform-root "../.." | Out-Host
        if ($LASTEXITCODE -ne 0)
        {
            throw "describe-ext failed (exit $LASTEXITCODE)."
        }
    }
    finally
    {
        Pop-Location
    }

    # the swap is two renames, each done whole or not at all: Move-Item moves file by file when one is held, which splits the folder.
    Assert-NotInUse
    [IO.Directory]::CreateDirectory($extensions) | Out-Null
    if (Test-Path -LiteralPath $extensionFolder)
    {
        [IO.Directory]::Move($extensionFolder, $previous)
    }
    [IO.Directory]::Move($staging, $extensionFolder)
}
finally
{
    try { Clear-PublishFolder }
    catch { Write-Warning $_.Exception.Message }
}

Write-Host "🧩 $(Join-Path $extensionFolder 'extension.manifest.json')"
