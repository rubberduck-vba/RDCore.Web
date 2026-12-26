Attribute VB_Name = "Parts"
'@ModuleDescription("The factory of a service that cannot be made.")
Option Explicit

'@Description("Fails, so that no part is made.")
Public Function MakePart() As IPart
    Err.Raise vbObjectError + 3, "Parts.MakePart", "No part."
End Function
