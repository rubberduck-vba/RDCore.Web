VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "NotesController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/notes")
'@Authorize
Option Explicit

Private Const SqlAddNote As String = _
    "INSERT INTO note (owner_id, title, body) VALUES (@OwnerId, @Title, @Body) RETURNING id"

'@HttpPost
Public Function Add(ByVal draft As Note, ByVal request As RDWeb.RequestContext) As RDWeb.Result
    Dim owner As String
    owner = request.User.Claim("oid")
    If Len(owner) = 0 Then
        Set Add = RDWeb.Results.Forbid()
        Exit Function
    End If

    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("OwnerId") = owner
    values("Title") = draft.Title
    values("Body") = draft.Body

    Dim added As RDWeb.Rows
    Set added = RDWeb.Databases.Item("site").Execute(SqlAddNote, values)
    Set Add = RDWeb.Results.Created("/api/notes/" & added(1)("id"), draft)
End Function
