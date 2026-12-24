Attribute VB_Name = "Program"
'@ModuleDescription("The entry point of the database tests' program: it names the scheme that signs in the users of NotesController.")
Option Explicit

'@Description("Names the program's one authentication scheme.")
Public Sub Run(ByVal builder As RDWeb.WebApplicationBuilder)
    builder.Authentication.JwtBearer "Site"
End Sub
