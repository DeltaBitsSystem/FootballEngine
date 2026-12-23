namespace FootballEngine.World.Supervisors

open System
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Pulse

/// The scouting department's day. A commissioned assignment starts working the day after it was given, and on its due
/// day it produces one report on its player. The report is a range around the truth, drawn from the execution seed and
/// the assignment, so the same world replays the same report.
module ScoutingSupervisor =

    let private assignmentNumber (assignment: ScoutingAssignment) =
        let (ScoutingAssignmentId id) = assignment.Id
        id

    /// A scout who has left the club still leaves a report, cut at the widest range: the work is not lost, only unjudged.
    let private judging (scout: Staff option) : int * int =
        match scout with
        | Some s -> s.Knowledge.JudgingPlayerAbility, s.Knowledge.JudgingPlayerPotential
        | None -> 0, 0

    /// The width a judge can hold a rating to: judging narrows it linearly, and a longer look narrows it by the square
    /// root of its length. Rounded up so the stated width never claims more precision than the formula gives.
    let halfWidth (cfg: ScoutingConfig) (judging: int) (days: int) : int =
        let skill = Math.Clamp(float judging, 0.0, cfg.JudgingCeiling)
        let judgingFactor = 1.0 - skill / cfg.JudgingCeiling
        let lengthFactor = sqrt (cfg.ReferenceDays / float (max 1 days))

        max cfg.MinHalfWidth (int (ceil (cfg.BaseHalfWidth * judgingFactor * lengthFactor)))

    /// `half` as it stands for the ceiling of `player`: wider for every year he still has to grow.
    let ceilingHalfWidth (cfg: ScoutingConfig) (today: DateTime) (player: Player) (half: int) : int =
        let yearsToGrow = max 0 (Player.grownAge - Player.age today player)
        int (Math.Round(float half * (1.0 + cfg.YoungDoubtPerYear * float yearsToGrow)))

    /// The centre misses the truth by at most half the width, so a report is informative rather than an exact reading,
    /// and the truth always stays inside the range.
    let private rangeAround (seed: uint64) (truth: int) (half: int) : int * int =
        let offset =
            int (Math.Truncate((2.0 * PulseRandom.roll seed - 1.0) * float half / 2.0))

        let centre = truth + offset

        // A rating cannot read below zero, and the truth is never negative, nor above the top of the scale, so the clamps keep the truth inside.
        max 0 (centre - half), min Player.maxSkill (centre + half)

    let private evidence
        (cfg: ScoutingConfig)
        (today: DateTime)
        (target: ScoutingTarget)
        (player: Player)
        : string list =
        let change = player.CurrentSkill - player.SeasonStartSkill

        let form =
            if change >= cfg.FormSwing then "form:rising"
            elif change <= -cfg.FormSwing then "form:falling"
            else "form:steady"

        let age = Player.age today player

        let ageBand =
            if age < cfg.YoungMaxAge then "age:young"
            elif age >= cfg.VeteranMinAge then "age:veteran"
            else "age:prime"

        // A report on a named player has no position to fit against, so the fit line is for position searches only.
        let fit =
            match target with
            | PositionTarget position when player.Position = position -> [ "fit:on-target" ]
            | PositionTarget _ -> [ "fit:off-target" ]
            | PlayerTarget _ -> []

        [ form; ageBand ] @ fit

    let private reportFor
        (cfg: ScoutingConfig)
        (seed: uint64)
        (assignment: ScoutingAssignment)
        (scout: Staff option)
        (player: Player)
        (today: DateTime)
        : RecruitmentReport =
        // Length is counted in calendar days, and a commission on the due day itself cannot be shorter than one.
        let days = max 1 (assignment.Due.Date - assignment.Started.Date).Days
        let judgingAbility, judgingPotential = judging scout

        let currentHalf = halfWidth cfg judgingAbility days

        let potentialHalf =
            halfWidth cfg judgingPotential days |> ceilingHalfWidth cfg today player


        // The potential draw takes the next seed so the two ranges move independently of each other.
        let currentRange = rangeAround seed player.CurrentSkill currentHalf
        let potentialRange = rangeAround (seed + 1UL) player.PotentialSkill potentialHalf

        let low, high = currentRange

        let knowledge: PlayerKnowledge =
            { Player = player.Id
              CurrentSkillRange = currentRange
              PotentialRange = potentialRange
              WageRange = Player.playerSalary low, Player.playerSalary high
              Confidence = max 0.0 (min 1.0 (1.0 - float currentHalf / cfg.BaseHalfWidth))
              ObservedOn = assignment.Due
              Sources = [ assignment.Scout ]
              ReportKey = PlayerKnowledge.stableKey assignment
              Evidence = evidence cfg today assignment.Target player }

        { Assignment = assignment.Id
          Player = player.Id
          Knowledge = knowledge
          Evidence = knowledge.Evidence }

    let private withStatus (assignment: ScoutingAssignment) (status: ScoutingAssignmentStatus) (game: GameState) =
        { game with
            Market =
                { game.Market with
                    Assignments = game.Market.Assignments.Add(assignment.Id, { assignment with Status = status }) } }

    let private finish (cfg: ScoutingConfig) (assignment: ScoutingAssignment) (game: GameState) : GameState =
        let ready = withStatus assignment AssignmentReady

        match assignment.Target with
        | PositionTarget _ -> ready game
        | PlayerTarget playerId ->
            match game.Players.TryFind playerId with
            | None -> ready game
            | Some player ->
                let seed =
                    PulseRandom.seedFor game.ExecutionSeed assignment.Due "scouting" (assignmentNumber assignment)

                let scout = game.Staff.TryFind assignment.Scout
                let built = reportFor cfg seed assignment scout player game.CurrentDate

                // The academy reveal runs on the report itself, so a report is the only way a secret leaves the world.
                let revealed, withReveal = Academy.revealFromReport game built

                let knowledge =
                    { built.Knowledge with
                        Evidence = withReveal.Evidence }

                let report =
                    { withReveal with
                        Knowledge = knowledge }

                let market =
                    TransferMarket.addReport game.UserClubId report revealed.Market
                    |> Result.defaultValue revealed.Market

                let withMarket = { revealed with Market = market } |> ready

                let revealedAcademy = withReveal.Evidence.Length > built.Evidence.Length

                GameState.addInboxMessage
                    (Inbox.create
                        game.CurrentDate
                        (InboxContent.ScoutingReport(
                            player.Id,
                            knowledge.CurrentSkillRange,
                            knowledge.PotentialRange,
                            int (knowledge.Confidence * 100.0),
                            revealedAcademy
                        ))
                        InboxMessageCategory.Transfer
                        false)
                    withMarket

    /// Runs once a day over the managed club's commissioned assignments. An assignment is worked from the day after it
    /// was given until its due day, then reported once; a ready assignment is never worked again.
    let resolve (ctx: WorldContext) (game: GameState) : GameState =
        let cfg = ctx.Engine.Scouting
        let today = game.CurrentDate.Date

        game.Market.Assignments
        |> Map.values
        |> List.ofSeq
        |> List.filter (fun a -> a.Status = AssignmentAssigned || a.Status = AssignmentInProgress)
        |> List.fold
            (fun acc (assignment: ScoutingAssignment) ->
                if today >= assignment.Due.Date then
                    finish cfg assignment acc
                elif today > assignment.Started.Date && assignment.Status = AssignmentAssigned then
                    withStatus assignment AssignmentInProgress acc
                else
                    acc)
            game
