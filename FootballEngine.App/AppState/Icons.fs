namespace FootballEngine.Icons

open FootballEngine
open Fenix.Icons

module MatchEvent =
    let goal = IconKind.BallFootball
    let ownGoal = IconKind.SoccerField
    let assist = IconKind.Shoe
    let yellowCard = IconKind.RectangleVertical
    let redCard = IconKind.RectangleVerticalFilled
    let injury = IconKind.Ambulance

    let corner = IconKind.FlagFilled
    let pass = IconKind.ArrowsExchange

    let dribble = IconKind.Run

    let tackle = IconKind.Shoe

    let cross = IconKind.Flag2
    let longBall = IconKind.ChartAreaLine

    let save = IconKind.HandStop
    let foul = IconKind.Whistle

module Nav =

    let rewind = IconKind.PlayerTrackPrev
    let prev = IconKind.ChevronLeft
    let next = IconKind.ChevronRight
    let fastForward = IconKind.PlayerTrackNext

    let play = IconKind.PlayerPlay
    let pause = IconKind.PlayerPause
    let stop = IconKind.PlayerStop

module IconName =
    let home = IconKind.Home
    let squad = IconKind.UsersGroup
    let tactics = IconKind.SoccerField
    let calendar = IconKind.CalendarMonth
    let league = IconKind.Trophy
    let settings = IconKind.Settings
    let simulate = IconKind.CircleCaretRight
    let search = IconKind.Search
    let close = IconKind.X
    let add = IconKind.Plus
    let remove = IconKind.Minus
    let edit = IconKind.Pencil
    let save = IconKind.DeviceFloppy
    let refresh = IconKind.Refresh
    let info = IconKind.InfoCircle
    let warning = IconKind.AlertTriangle
    let success = IconKind.CircleCheck
    let error = IconKind.CircleX
    let sort = IconKind.SortDescending
    let filter = IconKind.Filter
    let expand = IconKind.ChevronDown
    let collapse = IconKind.ChevronUp
    let menu = IconKind.Menu2
    let back = IconKind.ArrowLeft
    let next = IconKind.ArrowRight

    let training = IconKind.Barbell
    let chart = IconKind.ChartBar
    let inbox = IconKind.Mail

    let school = IconKind.School
    let bullhorn = IconKind.Speakerphone
    let decision = IconKind.HelpCircle

module PlayerIcon =
    let condition = IconKind.Heartbeat
    let morale = IconKind.MoodSmile
    let speed = IconKind.Bolt
    let stamina = IconKind.Run
    let skill = IconKind.Star
    let age = IconKind.Cake
    let contract = IconKind.FileText
    let value = IconKind.CurrencyDollar
    let position = IconKind.BallFootball
    let injured = IconKind.Bandage

module ClubIcon =
    let stadium = IconKind.BuildingStadium
    let finances = IconKind.BuildingBank
    let transfer = IconKind.ArrowsExchange
    let scouting = IconKind.Binoculars
    let staff = IconKind.Tie

module NotificationIcons =
    let win = IconKind.TrophyFilled
    let loss = IconKind.MoodSad
    let draw = IconKind.HeartHandshake
    let promotion = IconKind.CircleArrowUp
    let relegation = IconKind.CircleArrowDown
    let seasonComplete = IconKind.Flag2
    let swap = IconKind.ArrowsExchange2
    let newCareer = IconKind.BallFootball
    let loadGame = IconKind.DeviceFloppy
    let error = IconKind.AlertCircle
