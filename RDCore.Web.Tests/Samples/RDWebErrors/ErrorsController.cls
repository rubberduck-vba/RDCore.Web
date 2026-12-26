VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "ErrorsController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/errors")
'@ModuleDescription("Actions that fail, with no hook of their own.")
Option Explicit
Implements RDWeb.IController

'@HttpGet("action")
Public Function Action() As String
    Err.Raise vbObjectError + 1, "ErrorsController.Action", "The action failed."
End Function

'@HttpGet("filtered")
Public Function Filtered() As String
    Filtered = "not reached"
End Function

'@HttpGet("unwritable")
Public Function Unwritable() As Variant
    Unwritable = CVErr(2042)
End Function

'@HttpGet("declined")
Public Function Declined() As String
    Err.Raise vbObjectError + 901, "ErrorsController.Declined", "Declined."
End Function

'@HttpGet("failed")
Public Function Failed() As String
    Err.Raise vbObjectError + 902, "ErrorsController.Failed", "Failed."
End Function
