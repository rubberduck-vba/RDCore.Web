VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "GamesController"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api/games/{game}")
'@KeptMachine("game")
'@ModuleDescription("The only controller of the kept program tests: a score kept for each game, and nothing of a user.")
Option Explicit

'@Description("Makes the game of the route's key.")
'@HttpPost("new")
'@NewMachine
Public Sub NewGame()
End Sub

'@Description("Adds the route's points to the score, and answers it: points that are no number are refused before the procedure runs.")
'@HttpPost("add/{points}")
Public Function Add(ByVal points As Long, ByVal request As RDWeb.RequestContext) As Long
    Game.Score = Game.Score + points
    Add = Game.Score
End Function

'@Description("Raises an error that nothing handles.")
'@HttpPost("fail")
Public Sub Fail()
    Err.Raise 5
End Sub

'@Description("The name of the user the request's context gives.")
'@HttpGet("caller")
Public Function Caller(ByVal request As RDWeb.RequestContext) As String
    Caller = request.User.Name
End Function
