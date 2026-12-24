VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "ReleasesController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/releases")
'@ModuleDescription("The releases of a site: rows read, added and changed with values of the request, and the errors a visitor is answered with.")
Option Explicit

Private Const SqlLatestReleases As String = _
    "SELECT version, published_on, downloads, notes " & _
    "FROM release WHERE is_public ORDER BY published_on DESC LIMIT 20"
Private Const SqlOne As String = _
    "SELECT id, version, published_on FROM release WHERE version = @Version"
Private Const SqlAdd As String = _
    "INSERT INTO release (version, published_on, notes) " & _
    "VALUES (@Version, @PublishedOn, @Notes) RETURNING id"
Private Const SqlRename As String = _
    "UPDATE release SET version = @NewVersion WHERE id = @Id"

'@Description("The latest public releases, the newest first; 503 while the database can't be reached.")
'@HttpGet
Public Function Latest() As RDWeb.Result
    Dim found As RDWeb.Rows
    On Error GoTo Failed
    Set found = RDWeb.Databases.Item("site").Execute(SqlLatestReleases)
    On Error GoTo 0

    Dim releases As Collection
    Set releases = New Collection
    Dim entry As Object
    Dim i As Long
    For i = 1 To found.Count
        Set entry = CreateObject("Scripting.Dictionary")
        entry("version") = found(i)("version")
        entry("publishedOn") = found(i)("published_on")
        entry("downloads") = found(i)("downloads")
        entry("notes") = found(i)("notes")
        releases.Add entry
    Next
    Set Latest = RDWeb.Results.Ok(releases)
    Exit Function

Failed:
    If Err.Number <> RDWeb.DataError.dataUnavailable Then Err.Raise Err.Number, Err.Source, Err.Description
    Set Latest = RDWeb.Results.Status(503, "The releases can't be read at the moment.")
End Function

'@Description("The date of a version; 404 when it is not listed.")
'@HttpGet("{version}")
Public Function One(ByVal version As String) As RDWeb.Result
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Version") = version

    Dim found As RDWeb.Rows
    Set found = RDWeb.Databases.Item("site").Execute(SqlOne, values)
    If found.Count = 0 Then
        Set One = RDWeb.Results.NotFound()
    Else
        Set One = RDWeb.Results.Ok(found(1)("published_on"))
    End If
End Function

'@Description("Adds the body's release, whose members are the values; 409 when its version is already listed.")
'@HttpPost
Public Function Add(ByVal body As Release) As RDWeb.Result
    Dim added As RDWeb.Rows
    On Error GoTo Failed
    Set added = RDWeb.Databases.Item("site").Execute(SqlAdd, body)
    On Error GoTo 0
    Set Add = RDWeb.Results.Created("/api/releases/" & added(1)("id"), body)
    Exit Function

Failed:
    If Err.Number <> RDWeb.DataError.dataUniqueViolation Then Err.Raise Err.Number, Err.Source, Err.Description
    Set Add = RDWeb.Results.Status(409, "This version is already listed.")
End Function

'@Description("Changes the version of a release; 404 when there is none of the id.")
'@HttpPut("{id}")
Public Function Rename(ByVal id As Long, ByVal newVersion As String) As RDWeb.Result
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Id") = id
    values("NewVersion") = newVersion
    If RDWeb.Databases.Item("site").Execute(SqlRename, values).Affected = 0 Then
        Set Rename = RDWeb.Results.NotFound()
    Else
        Set Rename = RDWeb.Results.NoContent()
    End If
End Function
