namespace FootballEngine

open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Core.Match
open FootballEngine.LiveMatch

module MatchSlice =
    let clearState =
        { RuntimeId = None
          Camera = FootballEngine.Client.Match3D.ViewerCamera.Broadcast
          ReadPlay = false
          ShowFps = false
          ShowPitchControl = false
          CleanView = false
          RequestedMatchId = None
          PendingResult = None
          Error = None
          Live = None }

    let private applyCore (message: FootballEngine.LiveMatch.LiveMatchMsg) (state: AppTypes.MatchState) =
        let live, _ = LiveMatchUpdate.update message state.Live

        match live, state.Live with
        | Some updated, Some previous when obj.ReferenceEquals(updated, previous) -> state
        | None, None -> state
        | _ -> { state with Live = live }

    let private applyLiveSemantic (reset: bool) (semantic: LiveRuntimeSemantic) (state: AppTypes.MatchState) =
        let update: LiveSemanticUpdate =
            { Revision = semantic.Revision
              Clock = semantic.Clock
              Score = semantic.Score
              Metrics = semantic.Metrics
              Squads = semantic.Squads
              Events = Array.toList semantic.Events }

        let message =
            if reset then
                FootballEngine.LiveMatch.SemanticReset update
            else
                FootballEngine.LiveMatch.SemanticReceived update

        let updated = applyCore message state

        match updated.Live with
        | Some live when semantic.Revision >= live.Revision ->
            let evidence =
                match semantic.Evidence with
                | Some publication -> Some(Observation.merge live.Evidence publication)
                | None -> live.Evidence

            { updated with
                Live = Some { live with Evidence = evidence } }
        | _ -> updated

    let applySemantic semantic state = applyLiveSemantic false semantic state

    let applySemanticReset semantic state = applyLiveSemantic true semantic state

    let applyFinished (_runtimeId: MatchRuntimeId) (_result: MatchJobResult) (state: AppTypes.MatchState) =
        match state.Live with
        | None -> state
        | Some live ->
            { state with
                Live = Some { live with Status = Finished } }

    let applyFailed message (state: AppTypes.MatchState) =
        let state =
            { state with
                Error = Some message
                RuntimeId = None }

        match state.Live with
        | None -> state
        | Some live ->
            { state with
                Live =
                    Some
                        { live with
                            Status = Failed message
                            Error = Some message } }

    let update (message: LiveMsg) (state: AppTypes.MatchState) =
        match message with
        | LiveMsg.SessionConnected(sessionId, fixture, revision, source) ->
            applyCore (FootballEngine.LiveMatch.SessionConnected(sessionId, fixture, revision, source)) state
        | LiveMsg.SemanticReceived update -> applyCore (FootballEngine.LiveMatch.SemanticReceived update) state
        | LiveMsg.CommandSubmitted command -> applyCore (FootballEngine.LiveMatch.CommandSubmitted command) state
        | LiveMsg.CommandAccepted(commandId, point) ->
            applyCore (FootballEngine.LiveMatch.CommandAccepted(commandId, point)) state
        | LiveMsg.CommandApplied(commandId, revision, appliedAt) ->
            applyCore (FootballEngine.LiveMatch.CommandApplied(commandId, revision, appliedAt)) state
        | LiveMsg.CommandRejected(commandId, rejection) ->
            applyCore (FootballEngine.LiveMatch.CommandRejected(commandId, rejection)) state
        | LiveMsg.RuntimeStatusChanged status -> applyCore (FootballEngine.LiveMatch.RuntimeStatusChanged status) state
        | LiveMsg.SelectManagerWorkspace workspace ->
            applyCore (FootballEngine.LiveMatch.SelectManagerWorkspace workspace) state
        | LiveMsg.SelectViewerCamera camera -> { state with Camera = camera }
        | LiveMsg.SetReadPlay enabled -> { state with ReadPlay = enabled }
        | LiveMsg.SetShowFps enabled -> { state with ShowFps = enabled }
        | LiveMsg.SetShowPitchControl enabled ->
            { state with
                ShowPitchControl = enabled }
        | LiveMsg.SetCleanView enabled -> { state with CleanView = enabled }
        | LiveMsg.SelectIntelligenceWorkspace workspace ->
            applyCore (FootballEngine.LiveMatch.SelectIntelligenceWorkspace workspace) state
        | LiveMsg.SelectPlayer playerId -> applyCore (FootballEngine.LiveMatch.SelectPlayer playerId) state
        | LiveMsg.SetEvidenceQuery query -> applyCore (FootballEngine.LiveMatch.SetEvidenceQuery query) state
        | LiveMsg.SelectSubstitutionOutgoing playerId ->
            applyCore (FootballEngine.LiveMatch.SelectSubstitutionOutgoing playerId) state
        | LiveMsg.DismissError -> applyCore FootballEngine.LiveMatch.DismissError state
        | LiveMsg.OpenReplay _ -> state
        | LiveMsg.SeekReplay _ -> state
        | LiveMsg.TogglePause -> state
        | LiveMsg.ConfirmFinish -> state
        | LiveMsg.Close -> clearState
        | LiveMsg.RuntimePublicationAvailable _ -> state
