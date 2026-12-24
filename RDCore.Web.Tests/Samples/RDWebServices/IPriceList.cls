VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "IPriceList"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
'@Interface
'@PredeclaredId
'@ModuleDescription("What the shop sells, and for how much.")
Option Explicit

Public Function Sells(ByVal item As String) As Boolean
End Function

Public Function PriceOf(ByVal item As String) As Currency
End Function
