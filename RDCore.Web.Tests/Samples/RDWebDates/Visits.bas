Attribute VB_Name = "Visits"
'@ModuleDescription("The state of the dates tests' program: how many visits it counted, which a kept machine keeps from one request to the next.")
Option Explicit

Private visitCount As Long

'@Description("Counts a visit, and gives how many there were.")
Public Function NextVisit() As Long
    visitCount = visitCount + 1
    NextVisit = visitCount
End Function
