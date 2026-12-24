Attribute VB_Name = "Program"
'@ModuleDescription("The entry point of the quotes service: the services it is made of.")
Option Explicit

'@Description("Registers the services. The host runs this once, when it starts, and serves requests once it returns.")
Public Sub Run(ByVal builder As RDWeb.WebApplicationBuilder)
    ' the type a parameter asks for, then the function that makes one.
    builder.Services.AddScoped "IPriceList", "Factories.PriceList"
    builder.Services.AddScoped "IQuoteNotes", "Factories.RequestNotes"
    builder.Services.AddScoped "IQuoteCalculator", "Factories.Calculator"
End Sub
