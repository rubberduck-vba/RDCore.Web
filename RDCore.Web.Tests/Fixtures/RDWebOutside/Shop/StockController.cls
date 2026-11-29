VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "StockController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/stock")
'@ModuleDescription("A project outside RDCore.Web's library workspace: its workspace lists the RDWeb folder that RDCore.Web.Host ships.")
Option Explicit

'@Description("The stock of the route's item: ducks are out of stock, and any other item has 12.")
'@HttpGet("{item}")
Public Function Stock(ByVal item As String) As RDWeb.Result
    If item = "ducks" Then
        Set Stock = RDWeb.Results.Status(404, "No ducks in stock.")
    Else
        Set Stock = RDWeb.Results.Ok(12)
    End If
End Function
