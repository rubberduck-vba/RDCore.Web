Attribute VB_Name = "Factories"
'@ModuleDescription("Makes each service that Program.Run registers. RDWeb calls these functions, and gives each parameter the service its type names.")
Option Explicit

Public Function PriceList() As IPriceList
    Set PriceList = ShopPrices.Create()
End Function

Public Function RequestNotes() As IQuoteNotes
    Set RequestNotes = QuoteNotes.Create()
End Function

Public Function Calculator(ByVal prices As IPriceList, ByVal notes As IQuoteNotes) As IQuoteCalculator
    Set Calculator = QuoteCalculator.Create(prices, notes)
End Function
