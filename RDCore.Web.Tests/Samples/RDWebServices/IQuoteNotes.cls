VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "IQuoteNotes"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@Interface
'@PredeclaredId
'@ModuleDescription("What the customer is told with a quote: any service of the request adds a note, and the controller sends them all.")
Option Explicit

Public Sub Add(ByVal note As String)
End Sub

Public Property Get All() As Collection
End Property
