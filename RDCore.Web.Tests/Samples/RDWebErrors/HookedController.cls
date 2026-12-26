VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "HookedController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/hooked")
'@ModuleDescription("A controller whose OnError does not answer.")
Option Explicit
Implements RDWeb.IController
Implements RDWeb.IErrorHook

'@HttpGet("silent")
Public Function Silent() As String
    Err.Raise vbObjectError + 5, "HookedController.Silent", "Silent."
End Function

'@HttpGet("raises")
Public Function Raises() As String
    Err.Raise vbObjectError + 6, "HookedController.Raises", "Raises."
End Function

Private Function IErrorHook_OnError(ByVal request As RDWeb.RequestContext, ByVal number As Long, ByVal description As String) As RDWeb.Result
    If number = vbObjectError + 6 Then Err.Raise vbObjectError + 7, "HookedController", "The hook failed."
End Function
