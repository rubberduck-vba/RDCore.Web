Attribute VB_Name = "Examples"
'@ModuleDescription("The examples of the documentation's page on databases, as they are written there.")
Option Explicit

Private Const SqlLatestReleases As String = _
    "SELECT version, published_on FROM release WHERE is_public ORDER BY published_on DESC LIMIT 20"
Private Const SqlFind As String = _
    "SELECT version, published_on FROM release WHERE version = @Version"
Private Const SqlRename As String = _
    "UPDATE release SET version = @NewVersion WHERE id = @Id"
Private Const SqlInsertDefaultRow As String = _
    "INSERT INTO release (version) VALUES ('default')"

'@Description("The page's first example: how many rows its loop reads.")
Public Function Latest() As Long
    Dim found As RDWeb.Rows
    Set found = RDWeb.Databases.Item("site").Execute(SqlLatestReleases)
    Dim i As Long
    For i = 1 To found.Count
        Debug.Print found(i)("version"), found(i)("published_on")
    Next
    Latest = i - 1
End Function

Public Function Find(ByVal version As String) As RDWeb.Rows
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Version") = version
    Set Find = RDWeb.Databases.Item("site").Execute(SqlFind, values)
End Function

Public Function Rename(ByVal id As Long, ByVal newVersion As String) As Boolean
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Id") = id
    values("NewVersion") = newVersion
    Rename = RDWeb.Databases.Item("site").Execute(SqlRename, values).Affected > 0
End Function

'@Description("The page's example of an error: whether the row was already there.")
Public Function IsAlreadyThere() As Boolean
    Dim db As RDWeb.Database
    Set db = RDWeb.Databases.Item("site")
    Dim found As RDWeb.Rows
    On Error Resume Next
    Set found = db.Execute(SqlInsertDefaultRow)
    If Err.Number = DataError.dataUniqueViolation Then
        ' the row is already there
        IsAlreadyThere = True
    End If
End Function
