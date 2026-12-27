namespace FootballEngine.Core.Match

/// Traits derived from what the team actually does on the pitch, so the team's
/// behavior responds to its own play instead of only to the configured tactics.
module TeamEmergent =

    /// Fades the side's memory of its own attacks and adds what the match totals have gained since the last look.
    let private remember (cfg: IntelligenceConfig) (team: TeamWorld) (tick: int<subtick>) =
        let elapsed = float (tick - team.Emergent.CountedAt) / float cfg.DiagnosisHalfLife
        let fade = float32 (0.5 ** elapsed)

        let shots, crosses, cut =
            team.Stats.Shots, team.Stats.Crosses, team.Stats.Interceptions

        team.Emergent.RecentShots <- team.Emergent.RecentShots * fade + float32 (shots - team.Emergent.CountedShots)

        team.Emergent.RecentCrosses <-
            team.Emergent.RecentCrosses * fade
            + float32 (crosses - team.Emergent.CountedCrosses)

        team.Emergent.RecentInterceptions <-
            team.Emergent.RecentInterceptions * fade
            + float32 (cut - team.Emergent.CountedInterceptions)

        team.Emergent.CountedShots <- shots
        team.Emergent.CountedCrosses <- crosses
        team.Emergent.CountedInterceptions <- cut
        team.Emergent.CountedAt <- tick

    let private emergentTeam (ctx: MatchContext) (world: World) (side: ClubSide) (tick: int<subtick>) : unit =
        let cfg = ctx.Config.Team
        let team = MatchWorld.team world side
        let frame = team.Frame

        let cx, cy, n =
            let mutable sx = 0.0
            let mutable sy = 0.0
            let mutable n = 0

            for slot in MatchWorld.activeSlots frame do
                sx <- sx + float frame.PosX.[slot]
                sy <- sy + float frame.PosY.[slot]
                n <- n + 1

            if n = 0 then 0.0, 0.0, 0 else sx / float n, sy / float n, n

        let compactness =
            if n = 0 then
                1.0
            else
                let mutable sum = 0.0

                for slot in MatchWorld.activeSlots frame do
                    sum <-
                        sum
                        + MatchMath.dist
                            (MatchWorld.posX frame slot)
                            (MatchWorld.posY frame slot)
                            (cx * 1.0<meter>)
                            (cy * 1.0<meter>)

                let avg = sum / float n
                MatchMath.clamp01 (1.0 - avg / float cfg.EmergentSpreadRange)

        let foulsWindow =
            EventWindow.countInWindow team.EventWindow tick cfg.EmergentEventWindow EventKind.Foul

        let tacklesWindow =
            EventWindow.countInWindow team.EventWindow tick cfg.EmergentEventWindow EventKind.Tackle

        let triggerBoost =
            if team.Defense.PressTrigger <> NoTrigger && tick < team.Defense.PressTriggerUntil then
                ctx.Config.Intelligence.PressTriggerBoost
            else
                0.0

        let pressing =
            let pressBase = float (team.Tactics.PressIntensity)

            MatchMath.clamp01 (
                pressBase
                + triggerBoost
                + float (foulsWindow + tacklesWindow) * cfg.EmergentPressPerDuel
            )

        let crossesWindow =
            EventWindow.countInWindow team.EventWindow tick cfg.EmergentEventWindow EventKind.CrossAttempt

        let wingplay =
            MatchMath.clamp01 (
                float crossesWindow * cfg.EmergentWingPerCross
                + float team.Tactics.Width * cfg.EmergentWidthWeight
            )

        // R9 — adaptive channels: an EMA of the ball's corridor lets the team
        // bias its play toward the corridor that is actually producing attacks.
        let by = float world.State.Ball.Position.Y
        let edge = float cfg.EmergentChannelEdge
        let centerNudge = if abs by < edge then 1.0 else 0.0
        let leftNudge = if by <= -edge then 1.0 else 0.0
        let rightNudge = if by >= edge then 1.0 else 0.0
        let alpha = cfg.EmergentChannelSmoothing

        team.Emergent.ChannelCenter <-
            float32 (
                float team.Emergent.ChannelCenter
                + alpha * (centerNudge - float team.Emergent.ChannelCenter)
            )

        team.Emergent.ChannelLeft <-
            float32 (
                float team.Emergent.ChannelLeft
                + alpha * (leftNudge - float team.Emergent.ChannelLeft)
            )

        team.Emergent.ChannelRight <-
            float32 (
                float team.Emergent.ChannelRight
                + alpha * (rightNudge - float team.Emergent.ChannelRight)
            )

        // Only the relative distribution of the corridors matters, and the raw EMAs
        // drift with how often the ball is sampled; normalizing keeps the three
        // channels comparable as a fraction regardless of that.
        let cSum =
            float team.Emergent.ChannelCenter
            + float team.Emergent.ChannelLeft
            + float team.Emergent.ChannelRight

        if cSum > 0.0001 then
            team.Emergent.ChannelCenter <- float32 (float team.Emergent.ChannelCenter / cSum)
            team.Emergent.ChannelLeft <- float32 (float team.Emergent.ChannelLeft / cSum)
            team.Emergent.ChannelRight <- float32 (float team.Emergent.ChannelRight / cSum)

        let mutable condSum = 0.0
        let mutable condN = 0

        for slot in MatchWorld.activeSlots frame do
            condSum <- condSum + float frame.Condition.[slot]
            condN <- condN + 1

        let fatigue =
            if condN = 0 then
                1.0
            else
                MatchMath.clamp01 (condSum / float condN)

        team.Emergent.Compactness <-
            float32 (
                float team.Emergent.Compactness
                + cfg.EmergentCompactnessStep * (compactness - float team.Emergent.Compactness)
            )

        team.Emergent.PressingIntensity <-
            float32 (
                float team.Emergent.PressingIntensity
                + cfg.EmergentPressingStep * (pressing - float team.Emergent.PressingIntensity)
            )

        team.Emergent.WingplayBias <-
            float32 (
                float team.Emergent.WingplayBias
                + cfg.EmergentWingplayStep * (wingplay - float team.Emergent.WingplayBias)
            )

        team.Emergent.FatigueFactor <- float32 fatigue

        // Read only while the other side has the ball in midfield, where the line is a choice and not an emergency.
        let theyBuild =
            match world.State.Ball.Control with
            | BallControl.Controlled(owner, _) -> owner <> side
            | _ -> false

        if theyBuild && abs world.State.Ball.Position.X <= cfg.EmergentLineBallRange then
            let height =
                float32 (abs (float (DefenseLine.secondDeepest world side - MatchMath.ownGoalX side)))

            team.Emergent.LineSeen <-
                if team.Emergent.LineSeen < 0.0f then
                    height
                else
                    team.Emergent.LineSeen
                    + float32 cfg.EmergentLineSmoothing * (height - team.Emergent.LineSeen)

        remember ctx.Config.Intelligence team tick

        // Causal tactical diagnosis from what each side has done lately and where it has done it.
        let iCfg = ctx.Config.Intelligence
        let opp = MatchWorld.team world (MatchWorld.oppOf side)
        let minute = int (PlayClock.toMatchMinute (MatchClock.playClock world.State.Clock))
        let theirs = opp.Emergent
        let overrun = float theirs.RecentCrosses >= iCfg.OverrunCrosses

        let diagnosis =
            if minute < iCfg.DiagnosisMinute then
                NoDiagnosis
            elif
                float theirs.RecentShots >= iCfg.ExposedShots
                && float team.Tactics.DefensiveLine >= float iCfg.ExposedLineHeight
            then
                ExposedBehindLine
            elif
                float theirs.RecentInterceptions >= iCfg.ChokedInterceptions
                && float theirs.PressingIntensity >= iCfg.ChokedPressing
            then
                ChokedInBuildup
            elif overrun && float theirs.ChannelLeft >= iCfg.OverrunChannelShare then
                OverrunOnLeftFlank
            elif overrun && float theirs.ChannelRight >= iCfg.OverrunChannelShare then
                OverrunOnRightFlank
            elif
                float team.Emergent.RecentShots < iCfg.StarvedShots
                && team.Stats.PassesCompleted >= iCfg.StarvedPasses
            then
                StarvedInBox
            else
                NoDiagnosis

        team.Emergent.Diagnosis <- diagnosis

    let step: SystemStep =
        fun ctx rng world _ ->
            let tick = world.State.Tick
            emergentTeam ctx.Ctx world ClubSide.Home tick
            emergentTeam ctx.Ctx world ClubSide.Away tick
            rng
