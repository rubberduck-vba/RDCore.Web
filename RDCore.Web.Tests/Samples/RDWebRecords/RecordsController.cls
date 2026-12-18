VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "RecordsController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/records")
'@ModuleDescription("The only controller of the records tests: an object held in a record's field, read by Let through its default member.")
Option Explicit

Private Type Holder
    C As Quiet
End Type

'@Description("The default member's value of the object a record's field holds, read as a Variant by Let.")
'@HttpGet("field")
Public Function FieldValue() As Long
    Dim p As Holder
    Dim v As Variant
    Set p.C = New Quiet
    v = p.C
    FieldValue = v
End Function
