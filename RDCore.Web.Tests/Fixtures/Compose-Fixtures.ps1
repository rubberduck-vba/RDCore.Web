<#
.SYNOPSIS
Rewrites the compositions the hosted tests serve, from the RD-VBA projects of library/ and of Fixtures/RDWebOutside.

.DESCRIPTION
RDCore.Web.Host loads a program from the composition `rdc compose` wrote, with no parser. The hosted tests serve a composition of each project, written
here as <project>.rdcomposition with the RDWeb library it references: RDWebHosted (RDWebHostedControllerTests) and RDWebPlain
(RDWebPlainControllerTests), from library/, and RDWebOutside (RDWebOutsideProjectTests), from a workspace of its own that lists the RDWeb folder
RDCore.Web.Host ships, copied from the host's build output as a project outside this repository copies it. Run this after changing a project or the
library, with the host built, or after moving to an RDCore.Runtime.Hosting version whose composition format differs, with the rdc of the RDCore
version that published that package.

.PARAMETER Rdc
The rdc to compose with: `rdc` on the PATH when it is not given.

.PARAMETER HostOutput
The build output of RDCore.Web.Host, whose library/RDWeb folder RDWebOutside lists: its Debug output when it is not given.

.EXAMPLE
./RDCore.Web.Tests/Fixtures/Compose-Fixtures.ps1 -Rdc C:/RDCore/rdc.exe
#>
param(
    [string] $Rdc = "rdc",
    [string] $HostOutput = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "../..")
if ($HostOutput -eq "")
{
    $HostOutput = Join-Path $repoRoot "RDCore.Web.Host/bin/Debug/net11.0"
}

function Write-RDWebComposition([string] $project, [string] $output)
{
    & $Rdc compose $project --output $output
    if ($LASTEXITCODE -ne 0)
    {
        throw "rdc compose of $project failed with exit code $LASTEXITCODE"
    }
}

foreach ($project in "RDWebHosted", "RDWebPlain")
{
    Write-RDWebComposition (Join-Path $repoRoot "library/$project") (Join-Path $PSScriptRoot "$project.rdcomposition")
}

$shipped = Join-Path $HostOutput "library/RDWeb"
if (-not (Test-Path $shipped))
{
    throw "$shipped does not exist: build RDCore.Web.Host first."
}

$outside = Join-Path $PSScriptRoot "RDWebOutside"
$copy = Join-Path $outside "RDWeb"
if (Test-Path $copy)
{
    Remove-Item -Recurse -Force $copy
}

Copy-Item -Recurse $shipped $copy
Write-RDWebComposition (Join-Path $outside "Shop") (Join-Path $PSScriptRoot "RDWebOutside.rdcomposition")

& $Rdc --version
