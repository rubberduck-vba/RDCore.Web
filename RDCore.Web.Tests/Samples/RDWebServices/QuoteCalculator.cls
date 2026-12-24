VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "QuoteCalculator"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@PredeclaredId
'@ModuleDescription("Quotes from a price list, with a discount for a dozen or more, which it notes.")
Option Explicit

Implements IQuoteCalculator

Private Const Dozen As Long = 12

Private mPrices As IPriceList
Private mNotes As IQuoteNotes

Public Function Create(ByVal prices As IPriceList, ByVal notes As IQuoteNotes) As IQuoteCalculator
    Dim made As QuoteCalculator
    Set made = New QuoteCalculator
    made.Inject prices, notes
    Set Create = made
End Function

Friend Sub Inject(ByVal prices As IPriceList, ByVal notes As IQuoteNotes)
    Set mPrices = prices
    Set mNotes = notes
End Sub

Private Function IQuoteCalculator_QuoteFor(ByVal item As String, ByVal quantity As Long) As Quote
    If Not mPrices.Sells(item) Then Exit Function

    Dim offer As Quote
    Set offer = New Quote
    offer.Item = item
    offer.Quantity = quantity
    offer.Total = mPrices.PriceOf(item) * quantity

    If quantity >= Dozen Then
        offer.Total = offer.Total * 0.9
        mNotes.Add "10% off for a dozen or more."
    End If

    Set IQuoteCalculator_QuoteFor = offer
End Function
