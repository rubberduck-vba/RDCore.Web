VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "IQuoteCalculator"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@Interface
'@PredeclaredId
'@ModuleDescription("Works out what an order would cost.")
Option Explicit

'@Description("The quote for a quantity of an item, or Nothing for an item the shop does not sell.")
Public Function QuoteFor(ByVal item As String, ByVal quantity As Long) As Quote
End Function
