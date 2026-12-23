VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "ValuesController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/values")
'@ModuleDescription("The values that travel to the database and back: each action answers what RD-VBA has, its type and its value.")
Option Explicit

Private Const SqlTyped As String = "SELECT @X AS back, pg_typeof(@X)::text AS sent"
Private Const SqlUntyped As String = "SELECT @X AS back, 'no type' AS sent"
Private Const SqlColumns As String = "SELECT * FROM each_column"
Private Const SqlMoment As String = _
    "INSERT INTO moment (tz, ts, d, t) VALUES (@At, @At, @At, @At) RETURNING tz, ts, d, t"
Private Const SqlDocument As String = _
    "INSERT INTO document (data) VALUES (@Data) RETURNING data"
Private Const SqlReading As String = _
    "SELECT @Title::text || ' has ' || @Length AS told"
Private Const SqlUuid As String = "SELECT @Given::uuid AS id"

'@Description("A value of the kind, sent and read back, with the type the server was given.")
'@HttpGet("sent/{kind}")
Public Function Sent(ByVal kind As String) As Object
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    Dim isTyped As Boolean
    isTyped = True
    Dim bytes(0 To 1) As Byte
    Dim none() As Byte
    Select Case kind
        Case "Byte": values("X") = CByte(200)
        Case "Integer": values("X") = CInt(-32768)
        Case "Long": values("X") = CLng(2147483647)
        Case "LongLong": values("X") = CLngLng(CDec("9223372036854775807"))
        Case "LongPtr": values("X") = CLngPtr(5)
        Case "Currency": values("X") = CCur("0.0001")
        Case "Decimal": values("X") = CDec("1234567890123456789012345.678")
        Case "Single": values("X") = CSng(1.5)
        Case "Double": values("X") = 0.1
        Case "Boolean": values("X") = True
        Case "Date": values("X") = #7/4/1776 10:20:30 AM#
        Case "FirstDate": values("X") = DateSerial(100, 1, 1)
        Case "Bytes"
            bytes(0) = 1
            bytes(1) = 255
            values("X") = bytes
        Case "NoBytes"
            none = vbNullString
            values("X") = none
        Case Else
            isTyped = False
            Select Case kind
                Case "String": values("X") = "caf" & ChrW$(233) & " '\ @x; DROP TABLE release; --"
                Case "EmptyString": values("X") = ""
                Case "Null": values("X") = Null
                Case "Empty": values("X") = Empty
                Case "Nothing": Set values("X") = Nothing
            End Select
    End Select

    Dim found As RDWeb.Rows
    If isTyped Then
        Set found = RDWeb.Databases.Item("site").Execute(SqlTyped, values)
    Else
        Set found = RDWeb.Databases.Item("site").Execute(SqlUntyped, values)
    End If
    Dim answer As Object
    Set answer = Described(found(1)("back"))
    answer("sent") = found(1)("sent")
    Set Sent = answer
End Function

'@Description("The value of a column of the view that has one of each type.")
'@HttpGet("column/{column}")
Public Function ColumnValue(ByVal column As String) As Object
    Set ColumnValue = Described(RDWeb.Databases.Item("site").Execute(SqlColumns)(1)(column))
End Function

'@Description("A Date stored in a column of each type that has a date or a time, and read back.")
'@HttpGet("moment")
Public Function Moment(ByVal at As Date) As Object
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("At") = at
    Dim stored As RDWeb.Row
    Set stored = RDWeb.Databases.Item("site").Execute(SqlMoment, values)(1)
    Dim answer As Object
    Set answer = CreateObject("Scripting.Dictionary")
    answer("tz") = stored("tz")
    answer("ts") = stored("ts")
    answer("d") = stored("d")
    answer("t") = stored("t")
    Set Moment = answer
End Function

'@Description("An object given to a jsonb column as its JSON text, and read back as an object.")
'@HttpGet("document")
Public Function Document() As Object
    Dim data As Object
    Set data = CreateObject("Scripting.Dictionary")
    data("name") = "rdcore"
    data("sizes") = Array(1, 2)
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Data") = JsonValue.Serialize(data)
    Set Document = Described(RDWeb.Databases.Item("site").Execute(SqlDocument, values)(1)("data"))
End Function

'@Description("The values of an object of the project: a public variable and a Property Get.")
'@HttpGet("reading")
Public Function ReadingOf() As String
    Dim given As Reading
    Set given = New Reading
    given.Title = "duck"
    ReadingOf = RDWeb.Databases.Item("site").Execute(SqlReading, given)(1)("told")
End Function

'@Description("The uuid the text is; the action handles no error.")
'@HttpGet("uuid/{given}")
Public Function UuidOf(ByVal given As String) As String
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Given") = given
    UuidOf = RDWeb.Databases.Item("site").Execute(SqlUuid, values)(1)("id")
End Function

Private Function Described(ByVal value As Variant) As Object
    Dim answer As Object
    Set answer = CreateObject("Scripting.Dictionary")
    answer("type") = TypeName(value)
    If IsObject(value) Then
        Set answer("value") = value
    Else
        answer("value") = value
    End If
    Set Described = answer
End Function
