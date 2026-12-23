VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "DatesController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/dates")
'@ModuleDescription("The only controller of the dates tests: each action answers the Date it is given, from the route, the query string or the body.")
Option Explicit

'@Description("The Date of the route.")
'@HttpGet("route/{given}")
Public Function FromRoute(ByVal given As Date) As Date
    FromRoute = given
End Function

'@Description("The Date of the query string.")
'@HttpGet("query")
Public Function FromQuery(ByVal given As Date) As Date
    FromQuery = given
End Function

'@Description("The Date that is the body.")
'@HttpPost("body")
'@FromBody("given")
Public Function FromBody(ByVal given As Date) As Date
    FromBody = given
End Function

'@Description("The Date member of the object that is the body.")
'@HttpPost("member")
'@FromBody("reserved")
Public Function FromMember(ByVal reserved As Booking) As Date
    FromMember = reserved.Arrival
End Function

'@Description("Counts a visit: 1 on a machine that has just been made.")
'@HttpPost("visits")
Public Function Visit() As Long
    Visit = NextVisit()
End Function
