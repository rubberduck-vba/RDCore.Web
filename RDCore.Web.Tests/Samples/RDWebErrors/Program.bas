Attribute VB_Name = "Program"
'@ModuleDescription("The entry point of the errors sample.")
Option Explicit

'@Description("Registers the services, the filter and the exception handler. The host runs this once, when it starts.")
Public Sub Run(ByVal builder As RDWeb.WebApplicationBuilder)
    builder.Services.AddScoped "IPart", "Parts.MakePart"
    builder.Services.AddScoped "Broken", "Broken"
    builder.UseFilter "Filters.Check"
    builder.UseExceptionHandler "Errors.AnswerTo"
End Sub
