VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "QuoteNotes"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@PredeclaredId
'@ModuleDescription("The notes of one request, in the order they were added.")
Option Explicit

Implements IQuoteNotes

Private mNotes As Collection

Public Function Create() As IQuoteNotes
    Set Create = New QuoteNotes
End Function

Private Sub Class_Initialize()
    Set mNotes = New Collection
End Sub

Private Sub IQuoteNotes_Add(ByVal note As String)
    mNotes.Add note
End Sub

Private Property Get IQuoteNotes_All() As Collection
    Set IQuoteNotes_All = mNotes
End Property
