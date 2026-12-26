Attribute VB_Name = "Errors"
'@ModuleDescription("Answers the errors that no controller answered.")
Option Explicit

'@Description("A 409 with the error's number. Two numbers are not answered: one returns Nothing, one raises an error here.")
Public Function AnswerTo(ByVal request As RDWeb.RequestContext, ByVal number As Long, ByVal description As String) As RDWeb.Result
    Select Case number
        Case vbObjectError + 901
        Case vbObjectError + 902
            Err.Raise vbObjectError + 903, "Errors.AnswerTo", "The handler failed."
        Case Else
            Set AnswerTo = RDWeb.Results.Status(409, "error " & CStr(number))
    End Select
End Function
