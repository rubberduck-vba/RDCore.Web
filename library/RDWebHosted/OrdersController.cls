VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "OrdersController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@Controller("api/orders")
'@ModuleDescription("The orders of RDCore.Web's hosted tests: each action is served by RDCore.Web.Host from this project's composition.")
Option Explicit

'@Description("Makes the controller of a request.")
Public Function Create() As OrdersController
    Set Create = New OrdersController
End Function

'@Description("The order of the route's id, in the format the query string gives.")
'@HttpGet("{id}")
Public Function GetOrder(ByVal id As Long, Optional ByVal format As String = "short") As String
    GetOrder = "order " & CStr(id * 10) & " (" & format & ")"
End Function

'@Description("Adds the body's line to the order of the route's id, and answers the line, its quantity doubled when the query string asks for it.")
'@HttpPost("{id}/lines")
'@FromBody("line")
Public Function AddLine(ByVal id As Long, ByVal line As OrderLine, Optional ByVal twice As Boolean) As OrderLine
    If twice Then line.Quantity = line.Quantity * 2
    line.Item = line.Item & " on order " & CStr(id)
    Set AddLine = line
End Function

'@Description("Divides by the route's divisor: 0 is a run-time error.")
'@HttpGet("ratio/{divisor}")
Public Function Ratio(ByVal divisor As Long) As Double
    Ratio = 1 / divisor
End Function
