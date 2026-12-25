Attribute VB_Name = "Filters"
'@ModuleDescription("The filter of the errors sample.")
Option Explicit

'@Description("Fails for one path.")
Public Function Check(ByVal request As RDWeb.RequestContext) As RDWeb.Result
    If request.Path = "/api/errors/filtered" Then Err.Raise vbObjectError + 2, "Filters.Check", "The filter failed."
End Function
