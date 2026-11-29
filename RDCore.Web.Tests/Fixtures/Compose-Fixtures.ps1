<#
.SYNOPSIS
Rewrites the compositions the hosted tests serve, from the RD-VBA projects of library/.

.DESCRIPTION
RDCore.Web.Host loads a program from the composition `rdc compose` wrote, with no parser. The hosted tests (RDWebHostedControllerTests) serve
Fixtures/RDWebHosted.rdcomposition, composed from library/RDWebHosted and the RDWeb library it references. Run this after changing either project, or
after moving to an RDCore.Runtime.Hosting version whose composition format differs, with the rdc of the RDCore version that published that package.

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
$output = Join-Path $PSScriptRoot "RDWebHosted.rdcomposition"

& $Rdc compose (Join-Path $repoRoot "library/RDWebHosted") --output $output
if ($LASTEXITCODE -ne 0)
{
    throw "rdc compose failed with exit code $LASTEXITCODE"
}

& $Rdc --version
