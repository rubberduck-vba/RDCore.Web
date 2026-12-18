VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "Quiet"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@ModuleDescription("A class whose default member, Value, answers 42.")
Option Explicit

Public Function Value() As Long
Attribute Value.VB_UserMemId = 0
    Value = 42
End Function
