VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "Reading"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@ModuleDescription("Parameters held by an object of the project: a public variable, a Property Get, and a member the SQL does not name.")
Option Explicit

Public Title As String
Public Unused As Collection

'@Description("A value made as it is read.")
Public Property Get Length() As Long
    Length = Len(Title)
End Property
