<#
.SYNOPSIS
Rewrites the compositions the hosted tests serve, from the RD-VBA projects of Samples/.

.DESCRIPTION
RDCore.Web.Host loads a program from the composition `rdc compose` wrote, with no parser. The hosted tests serve a composition of each project, written
here as <project>.rdcomposition: RDWebHosted (RDWebHostedControllerTests), RDWebPlain (RDWebPlainControllerTests), RDWebHooks
(RDWebHooksControllerTests), RDWebRecords (RDWebRecordsControllerIntegrationTests), RDWebHttp (RDWebHttpClientEndToEndTests),
RDWebDates (RDWebDateParametersIntegrationTests), RDWebKept (RDWebKeptProgramIntegrationTests), RDWebServices
(RDWebServicesIntegrationTests), RDWebErrors (RDWebExceptionHandlerIntegrationTests) and RDWebData (RDWebDatabaseEndToEndTests). All but
RDWebRecords and RDWebDates reference the RDWeb library by name, so the rdc that composes them is the rdc of a platform where the RDWeb extension is
published (PublishExtension.ps1). Run this after changing a project or the library's description, or after moving to an RDCore.Runtime.Hosting version
whose composition format differs, with the rdc of the RDCore version that published that package.

.PARAMETER Rdc
The rdc to compose with: `rdc` on the PATH when it is not given.

.EXAMPLE
./RDCore.Web.Tests/Fixtures/Compose-Fixtures.ps1 -Rdc C:/RDCore/rdc.exe
#>
param(
    [string] $Rdc = "rdc"
)

$ErrorActionPreference = "Stop"
$samples = Resolve-Path (Join-Path $PSScriptRoot "../Samples")

# each compose empties the Symbols folder beside its output, and RDWebData alone references both RDWeb and RDJson: it goes last
foreach ($project in "RDWebHosted", "RDWebPlain", "RDWebHooks", "RDWebRecords", "RDWebHttp", "RDWebDates", "RDWebKept", "RDWebServices", "RDWebErrors", "RDWebData")
{
    & $Rdc compose (Join-Path $samples $project) --output (Join-Path $PSScriptRoot "$project.rdcomposition")
    if ($LASTEXITCODE -ne 0)
    {
        throw "rdc compose of $project failed with exit code $LASTEXITCODE"
    }
}

& $Rdc --version
