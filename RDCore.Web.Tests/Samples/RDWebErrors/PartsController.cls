VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "PartsController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@Controller("api/parts")
'@PredeclaredId
'@ModuleDescription("A controller given a service that cannot be made.")
Option Explicit

Public Function Create(ByVal part As IPart) As PartsController
    Set Create = New PartsController
End Function

'@HttpGet
Public Function GetPart() As String
    GetPart = "not reached"
End Function
