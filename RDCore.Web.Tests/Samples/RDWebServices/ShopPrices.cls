VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "ShopPrices"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@PredeclaredId
'@ModuleDescription("The shop's own price list.")
Option Explicit

Implements IPriceList

Private mPrices As Object

Public Function Create() As IPriceList
    Set Create = New ShopPrices
End Function

Private Sub Class_Initialize()
    Set mPrices = CreateObject("Scripting.Dictionary")
    mPrices.Add "duck", 2.5
    mPrices.Add "bathtub", 400
End Sub

Private Function IPriceList_Sells(ByVal item As String) As Boolean
    IPriceList_Sells = mPrices.Exists(item)
End Function

Private Function IPriceList_PriceOf(ByVal item As String) As Currency
    IPriceList_PriceOf = mPrices.Item(item)
End Function
