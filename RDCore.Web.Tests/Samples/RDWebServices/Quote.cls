VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "Quote"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@ModuleDescription("A quote: the JSON object a response's body is.")
Option Explicit

Public Item As String
Public Quantity As Long
Public Total As Currency
Public Notes As Collection
