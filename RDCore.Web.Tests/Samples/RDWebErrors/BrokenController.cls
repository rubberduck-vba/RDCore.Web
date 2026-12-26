VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "BrokenController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@Controller("api/broken")
'@PredeclaredId
'@ModuleDescription("A controller given a service that cannot be made.")
Option Explicit

Public Function Create(ByVal service As Broken) As BrokenController
    Set Create = New BrokenController
End Function

'@HttpGet
Public Function GetBroken() As String
    GetBroken = "not reached"
End Function
