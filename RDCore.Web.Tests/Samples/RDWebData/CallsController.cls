VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "CallsController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/calls")
'@ModuleDescription("The ways to call Execute, the calls that are not sent, and a command that waits.")
Option Explicit

Private Const SqlReach As String = "INSERT INTO reached (how) VALUES ('sent')"
Private Const SqlFind As String = "SELECT id FROM item WHERE id = @Id"
Private Const SqlDelete As String = "DELETE FROM item WHERE id = @id"
Private Const SqlUnread As String = "DELETE FROM item WHERE id <@Id"
Private Const SqlAddNote As String = _
    "INSERT INTO note (owner_id, title, body) VALUES (@OwnerId, @Title, @Body)"
Private Const SqlWait As String = "SELECT pg_sleep(600)"

'@Description("The error of a command sent the way the route says, handled: 0 when it ran.")
'@HttpGet("reach/{how}")
Public Function Reach(ByVal how As String) As Long
    Dim db As RDWeb.Database
    Set db = RDWeb.Databases.Item("site")
    Dim late As Object
    Set late = db
    On Error Resume Next
    Select Case how
        Case "typed"
            db.Execute SqlReach
        Case "Object"
            late.Execute SqlReach
        Case "CallByName"
            CallByName db, "Execute", VbMethod, SqlReach
        Case "With"
            With db
                .Execute SqlReach
            End With
    End Select
    Reach = Err.Number
End Function

'@Description("The id a call with named arguments finds, its arguments in the order the route says.")
'@HttpGet("named/{order}")
Public Function Named(ByVal order As String) As Long
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Id") = 2
    Dim found As RDWeb.Rows
    If order = "declared" Then
        Set found = RDWeb.Databases.Item(Name:="site").Execute(Sql:=SqlFind, Parameters:=values)
    Else
        Set found = RDWeb.Databases.Item(Name:="site").Execute(Parameters:=values, Sql:=SqlFind)
    End If
    Named = found(1)("id")
End Function

'@Description("The error of a call that is not sent, handled: its number and its source.")
'@HttpGet("refused/{reason}")
Public Function Refused(ByVal reason As String) As String
    Dim db As RDWeb.Database
    Set db = RDWeb.Databases.Item("site")
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    Dim failed As Failing
    Set failed = New Failing
    On Error Resume Next
    Select Case reason
        Case "Missing"
            values("Other") = 1
            db.Execute SqlDelete, values
        Case "LeftOut"
            db.Execute SqlDelete
        Case "Nothing"
            db.Execute SqlDelete, Nothing
        Case "NoOwner"
            db.Execute SqlAddNote, New Note
        Case "TwoKeys"
            values("Id") = 1
            values("ID") = 2
            db.Execute SqlDelete, values
        Case "Object"
            Set values("Id") = CreateObject("Scripting.Dictionary")
            db.Execute SqlDelete, values
        Case "Array"
            values("Id") = Array(1, 2)
            db.Execute SqlDelete, values
        Case "Collection"
            db.Execute SqlDelete, New Collection
        Case "Unreadable"
            values("Id") = 1
            db.Execute SqlUnread, values
        Case "NullCharacter"
            values("Id") = "1" & vbNullChar
            db.Execute SqlDelete, values
        Case "NoJsonValue"
            values("Id") = 1
            values("Other") = CVErr(2042)
            db.Execute SqlDelete, values
        Case "PropertyGet"
            failed.Id = 1
            db.Execute SqlDelete, failed
    End Select
    Refused = Err.Number & " " & Err.Source
End Function

'@Description("Waits in the database, with a handler that would answer the error's number if it ran.")
'@HttpGet("wait")
Public Function Wait() As String
    Dim found As RDWeb.Rows
    On Error Resume Next
    Set found = RDWeb.Databases.Item("site").Execute(SqlWait)
    Wait = "handled " & Err.Number
End Function
