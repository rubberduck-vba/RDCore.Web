VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "OutboundController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/outbound")
'@ModuleDescription("The controller of the HTTP client's end-to-end tests: each action calls the server the query string names.")
Option Explicit

'@Description("The status and text of the server's answer to a GET of the url.")
'@HttpGet("fetch")
Public Function Fetch(ByVal url As String) As String
    Dim request As RDWeb.HttpRequestMessage
    Set request = RDWeb.HttpClient.CreateRequest("GET", url)
    request.SetHeader "X-Caller", "RDWebHttp"
    Dim response As RDWeb.HttpResponseMessage
    Set response = RDWeb.HttpClient.Send(request)
    Fetch = response.StatusCode & " " & response.Text
End Function

'@Description("The error a GET of the url raises, handled: its number and its source; 0 when the server answers.")
'@HttpGet("trapped")
Public Function Trapped(ByVal url As String) As String
    Dim response As RDWeb.HttpResponseMessage
    On Error Resume Next
    Set response = RDWeb.HttpClient.Send(RDWeb.HttpClient.CreateRequest("GET", url))
    Trapped = Err.Number & " " & Err.Source
End Function
