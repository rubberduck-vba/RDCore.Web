VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "QuotesController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@Controller("api/quotes")
'@PredeclaredId
'@ModuleDescription("Answers what an order would cost.")
Option Explicit

Private mCalculator As IQuoteCalculator
Private mNotes As IQuoteNotes

'@Description("Makes the controller of a request. RDWeb calls it, and gives it the services Program.Run registered.")
Public Function Create(ByVal calculator As IQuoteCalculator, ByVal notes As IQuoteNotes) As QuotesController
    Dim made As QuotesController
    Set made = New QuotesController
    made.Inject calculator, notes
    Set Create = made
End Function

Friend Sub Inject(ByVal calculator As IQuoteCalculator, ByVal notes As IQuoteNotes)
    Set mCalculator = calculator
    Set mNotes = notes
End Sub

'@Description("The quote for a quantity of an item, with its notes.")
'@HttpGet("{item}/{quantity}")
Public Function GetQuote(ByVal item As String, ByVal quantity As Long) As RDWeb.Result
    Dim offer As Quote
    Set offer = mCalculator.QuoteFor(item, quantity)

    If offer Is Nothing Then
        Set GetQuote = RDWeb.Results.NotFound()
    Else
        Set offer.Notes = mNotes.All
        Set GetQuote = RDWeb.Results.Ok(offer)
    End If
End Function
