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
'@HttpHead("{id}")
'@HttpOptions("{id}")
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

'@Description("Replaces the line at the route's index with the body's line, as a POST binds it: the first parameter the route does not bind.")
'@HttpPut("{id}/lines/{index}")
Public Function ReplaceLine(ByVal id As Long, ByVal index As Long, ByVal line As OrderLine) As OrderLine
    line.Item = line.Item & " at " & CStr(index) & " on order " & CStr(id)
    Set ReplaceLine = line
End Function

'@Description("Adds the route's index to the quantity of the body's line, bound as a PUT's.")
'@HttpPatch("{id}/lines/{index}")
Public Function PatchLine(ByVal id As Long, ByVal index As Long, ByVal line As OrderLine) As OrderLine
    line.Quantity = line.Quantity + index
    line.Item = line.Item & " patched on order " & CStr(id)
    Set PatchLine = line
End Function

'@Description("Removes the order of the route's id: a DELETE binds no body without '@FromBody, so reason comes from the query string or is its default.")
'@HttpDelete("{id}")
Public Function RemoveOrder(ByVal id As Long, Optional ByVal reason As String = "none") As String
    RemoveOrder = "removed " & CStr(id) & " (" & reason & ")"
End Function

'@Description("Removes the body's line from the order of the route's id: '@FromBody gives a DELETE its body.")
'@HttpDelete("{id}/lines")
'@FromBody("line")
Public Function RemoveLine(ByVal id As Long, ByVal line As OrderLine) As String
    RemoveLine = "removed " & line.Item & " from order " & CStr(id)
End Function

'@Description("The state of the order of the route's id: order 7 is not found, with a message, and any other is accepted, with one.")
'@HttpGet("{id}/state")
Public Function State(ByVal id As Long) As RDWeb.Result
    If id = 7 Then
        Set State = RDWeb.Results.Status(404, "No order 7.")
    Else
        Set State = RDWeb.Results.Status(202, "Order " & CStr(id) & " is queued.")
    End If
End Function

'@Description("Divides by the route's divisor: 0 is a run-time error.")
'@HttpGet("ratio/{divisor}")
Public Function Ratio(ByVal divisor As Long) As Double
    Ratio = 1 / divisor
End Function
