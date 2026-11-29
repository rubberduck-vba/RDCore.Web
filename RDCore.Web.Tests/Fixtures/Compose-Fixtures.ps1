<#
.SYNOPSIS
Rewrites the compositions the hosted tests serve, from the RD-VBA projects of library/.

.DESCRIPTION
RDCore.Web.Host loads a program from the composition `rdc compose` wrote, with no parser. The hosted tests serve a composition of each project, written
here as <project>.rdcomposition with the RDWeb library it references: RDWebHosted (RDWebHostedControllerTests) and RDWebPlain
(RDWebPlainControllerTests). Run this after changing a project or the library, or after moving to an RDCore.Runtime.Hosting version whose composition
format differs, with the rdc of the RDCore version that published that package.

.PARAMETER Rdc
The rdc to compose with: `rdc` on the PATH when it is not given.

.EXAMPLE
./RDCore.Web.Tests/Fixtures/Compose-Fixtures.ps1 -Rdc C:/RDCore/rdc.exe
#>
param(
    [string] $Rdc = "rdc"
)

$ErrorActionPreference = "Stop"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "../..")

foreach ($project in "RDWebHosted", "RDWebPlain")
{
    & $Rdc compose (Join-Path $repoRoot "library/$project") --output (Join-Path $PSScriptRoot "$project.rdcomposition")
    if ($LASTEXITCODE -ne 0)
    {
        throw "rdc compose of $project failed with exit code $LASTEXITCODE"
    }
}

& $Rdc --version
