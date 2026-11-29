VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "StatusController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/status")
'@ModuleDescription("The only controller of the plain hosted tests: a class with no default instance, and nothing else the dispatch needs.")
Option Explicit

'@Description("The state of the service the route names: the database is down, and any other service is up.")
'@HttpGet("{service}")
Public Function State(ByVal service As String) As RDWeb.Result
    If service = "database" Then
        Set State = RDWeb.Results.Status(503, "The database is down.")
    Else
        Set State = RDWeb.Results.Status(200, service & " is up.")
    End If
End Function
