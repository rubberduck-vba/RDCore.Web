VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "ExamplesController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/examples")
'@ModuleDescription("Runs each example of the documentation's page on databases.")
Option Explicit

'@Description("How many rows the first example reads.")
'@HttpGet("latest")
Public Function Latest() As Long
    Latest = Examples.Latest()
End Function

'@Description("The date of the version, or nothing.")
'@HttpGet("find/{version}")
Public Function Find(ByVal version As String) As Variant
    Dim found As RDWeb.Rows
    Set found = Examples.Find(version)
    Find = Null
    If found.Count > 0 Then Find = found(1)("published_on")
End Function

'@Description("Whether a release was renamed.")
'@HttpGet("rename/{id}/{newVersion}")
Public Function Rename(ByVal id As Long, ByVal newVersion As String) As Boolean
    Rename = Examples.Rename(id, newVersion)
End Function

'@Description("Adds the default row, and answers whether it was already there.")
'@HttpGet("default")
Public Function IsAlreadyThere() As Boolean
    IsAlreadyThere = Examples.IsAlreadyThere()
End Function
