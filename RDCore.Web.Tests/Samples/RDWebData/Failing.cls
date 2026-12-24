VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "Failing"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@ModuleDescription("Parameters whose Property Get raises an error, though the SQL does not name it.")
Option Explicit

Public Id As Long

'@Description("Raises an error of the program's own.")
Public Property Get Broken() As Long
    Err.Raise vbObjectError + 513, "Failing", "This member can't be read."
End Property
