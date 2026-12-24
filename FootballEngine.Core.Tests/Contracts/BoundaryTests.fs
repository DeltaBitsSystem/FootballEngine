namespace FootballEngine.Core.Tests.Contracts

open FootballEngine
open System
open Expecto
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Core.Tests.Infrastructure

module BoundaryTests =

    let tests =
        testList
            "FootballEngine.Core.Contracts.Boundaries"
            [ test "effective config applies mods by stable id" {
                  let mods =
                      [ "z-last", """{ "World": { "Engine": { "InboxKept": 60 } } }"""
                        "a-first", """{ "World": { "Engine": { "InboxKept": 70 } } }""" ]

                  match EffectiveConfig.resolve mods None with
                  | Error error -> failtestf "resolution failed: %A" error
                  | Ok resolved ->
                      Expect.equal resolved.Balance.World.Engine.InboxKept 60 "later stable mod wins"
                      Expect.isNonEmpty resolved.Content "resolved content is stored"
                      Expect.notEqual resolved.Hash 0UL "resolved content has a fingerprint"
              }

              test "invalid career config is rejected and previous effective config survives" {
                  let previous = EffectiveConfig.defaultConfig

                  let resolved =
                      EffectiveConfig.resolveOrPrevious
                          (Some previous)
                          []
                          (Some """{ "World": { "Engine": { "MaxSquad": 0 } } }""")

                  Expect.equal resolved.Hash previous.Hash "invalid import keeps the previous content"
                  Expect.equal resolved.Revision previous.Revision "invalid import keeps the previous revision"
              }

              test "world command ordering is stable by date and id" {
                  let later =
                      { Id = CommandId 2UL
                        Issuer = System
                        EffectiveDate = DateTime(2026, 9, 2)
                        ExpectedRevision = 0UL
                        Action = AdvanceDays 1 }

                  let earlier =
                      { later with
                          Id = CommandId 1UL
                          EffectiveDate = DateTime(2026, 9, 1) }

                  Expect.isLessThan (WorldCommand.compare earlier later) 0 "earlier command sorts first"
                  Expect.isOk (WorldCommand.validate earlier) "valid command is accepted"
              }

              test "world config rejects invalid operational values" {
                  let invalid: WorldConfig =
                      { WorldConfig.defaults with
                          Engine =
                              { WorldConfig.defaults.Engine with
                                  MaxSquad = 0 } }

                  Expect.isNonEmpty (WorldConfig.validate invalid) "invalid world config is explicit"
              }

              test "save envelope rejects missing version and config identity" {
                  let state: WorldState =
                      { CurrentDate = DateTime(2026, 9, 1)
                        Rivalries = Map.empty
                        InternationalRecords = Map.empty
                        Situations = []
                        Manager = ManagerCharacter.newcomer
                        Chronicle = Chronicle.empty
                        ManagerMemories = Map.empty
                        Season = 2026
                        TrainingWeeksApplied = 0
                        Clubs = Map.empty
                        Players = Map.empty
                        Staff = Map.empty
                        Competitions = Map.empty
                        Countries = Map.empty
                        DataLock = TestDataLock.valid
                        UserClubId = (ClubId 0)
                        UserStaffId = (StaffId 0)
                        PrimaryCountry = ""
                        Inbox = []
                        Ids = IdCounters.initial
                        PendingNegotiations = Map.empty
                        Market = MarketState.empty
                        PlayerExperiences = Map.empty
                        TeamEmphasis = EmPossession
                        SeasonHistory = []
                        CareerHistory = []
                        ExecutionSeed = 1UL
                        MatchSeeds = Map.empty
                        News = []
                        PulseProcessed = Set.empty
                        PulseQueues = PulseQueues.empty
                        JobOffers = []
                        UserStudy = []
                        CallUpWord = Map.empty
                        FormerPlayers = Map.empty }

                  let invalid: SaveEnvelope =
                      { ConfirmedState = state
                        SchemaVersion = 0
                        EngineVersion = ""
                        CareerId = ""
                        ConfirmedRevision = 0UL
                        ConfirmedDate = DateTime.MinValue
                        ConfigContent = ""
                        ConfigHash = 0UL
                        DataManifest = []
                        DataLock =
                          { FormatVersion = 0
                            EngineVersion = ""
                            ContentApi = 0
                            Packages = []
                            DependencyLockHash = ""
                            ResolvedSportsHash = ""
                            ResolvedPresentationHash = ""
                            RuntimeIdTable = []
                            Snapshot =
                              { SportsContent = ""
                                Translations = ""
                                Assets = "" }
                            RequiredAssets = [] }
                        ResolvedDataHash = ""
                        ResolvedDataContent = "" }

                  Expect.isError (SaveEnvelope.validate invalid) "invalid envelope is rejected"
              } ]
