namespace FootballEngine.Domain

open FootballEngine

/// Tuning for the World Pulse story engine: the stories, the board and fans pressure and the job market.
[<Struct>]
type WorldPulseConfig =
    {
        NewsRetention: int
        DailyBudgetUserClub: int
        DailyBudgetUserLeague: int
        DailyBudgetWorld: int
        DuplicateWindowDays: int
        InitialBoardConfidence: int
        InitialFansMood: int
        RecentResultsKept: int
        BigWinMargin: int
        UpsetReputationGap: int
        StreakThresholds: int list
        StreakMajorLength: int
        NewLeaderMinRound: int
        HatTrickGoals: int
        ScoringRunMatches: int
        ClasicoLookaheadDays: int
        ClasicoTopReputationCount: int
        ClasicoMinMeetings: int
        ClasicoMaxGoalDifference: int
        ExpectedPointsBase: float
        ExpectedPointsSpread: float
        ExpectedPointsMin: float
        ExpectedPointsMax: float
        ReputationScale: float
        HomeAdvantagePoints: float
        ConfidenceGain: float
        FansMoodGain: float
        MeanReversionRate: float
        BoardWarningThreshold: int
        UltimatumThreshold: int
        SackThreshold: int
        MinMatchesBeforeSack: int
        HoneymoonConfidence: int
        /// Board confidence and fans' mood a champion gains the day it wins a title.
        TitleConfidence: int
        TitleFansMood: int
        ReplacementContractYears: int
        FansFuriousBelow: int
        FansRestlessBelow: int
        FansEuphoricFrom: int
        RegularStarterRank: int
        RegularStarRank: int
        UnrestBenchWeeks: int
        ContractWarningMonths: int
        UnrestMoralePerWeek: int
        TransferRequestWeeks: int
        BreakoutMaxAge: int
        BreakoutGain: int
        DebutMaxAge: int
        AppearanceMilestones: int list
        GoalMilestones: int list
        RetireMinAge: int
        RetireHardAge: int
        TransferNewsMinFee: Money
        StarSaleTopRank: int
        FansStarSalePenalty: int
        FansMarqueeBoost: int
        RumourChance: float
        AwardMinAppearances: int
        YoungPlayerMaxAge: int
        AwardGoalWeight: float
        AwardAssistWeight: float
        AwardSkillWeight: float
        AwardPositionWeight: float
        SeasonDeskBudget: int
        SackReputationFactor: float
        JobReputationReach: int
        JobOffersPerWeek: int
        MaxJobOffers: int
        JobOfferDays: int
        JobContractYears: int
        InjuryReturnTopRank: int
        InjuryReturnRivalTopRank: int
        LegendSeasons: int
        LegendAppearances: int
        LegendPromotions: int
        GiantReputationGap: int
        ApproachRankBeat: int
        ApproachReputationGap: int
        ApproachDays: int
    }

module WorldPulseConfig =

    let defaults =
        { NewsRetention = 500
          DailyBudgetUserClub = 4
          DailyBudgetUserLeague = 4
          DailyBudgetWorld = 3
          DuplicateWindowDays = 14
          InitialBoardConfidence = 60
          InitialFansMood = 60
          RecentResultsKept = 10
          BigWinMargin = 3
          // Club reputation spans 500..9999 (ClubGen); 1500 is roughly the gap between a mid-table side and a
          // top club, so a win across it is surprising without making upsets daily events.
          UpsetReputationGap = 1500
          // Capped by RecentResultsKept: a streak longer than the retained history can never be observed.
          StreakThresholds = [ 3; 5; 8; 10 ]
          StreakMajorLength = 8
          // Two or three rounds of a table say nothing about who really leads.
          NewLeaderMinRound = 3
          HatTrickGoals = 3
          ScoringRunMatches = 3
          ClasicoLookaheadDays = 2
          ClasicoTopReputationCount = 2
          ClasicoMinMeetings = 4
          ClasicoMaxGoalDifference = 2
          // A league averages 1.35 points per club per match (3 split between winner/loser, 2 on a draw).
          ExpectedPointsBase = 1.35
          // tanh saturates, so even a 9999 vs 500 gap adds at most this much: a giant is expected to win, not to
          // collect 3 points every week. At 0.8 a giant owed ~2.3 points a match, more than title winners collect,
          // so a top-four side on course was sacked by October; 0.5 asks ~2.0 at home.
          ExpectedPointsSpread = 0.5
          ExpectedPointsMin = 0.2
          ExpectedPointsMax = 2.6
          // ClubGen reputation spans 500..9999; a 2500 gap (a quarter of the range) already gives ~76% of the
          // spread, which matches mid-table versus top-club perception.
          ReputationScale = 2500.0
          HomeAdvantagePoints = 0.2
          // A defeat as an even side (expected ~1.35) costs ~7 confidence, so a run of ~6 defeats reaches the
          // sack line from the initial value, while a draw barely moves it.
          ConfidenceGain = 5.0
          FansMoodGain = 6.0
          // Slow pull to the initial value so a past run does not define a club forever.
          MeanReversionRate = 0.06
          BoardWarningThreshold = 40
          UltimatumThreshold = 25
          SackThreshold = 20
          // A league has 30+ rounds; a coach is not judged on a bad start, nor before he had time to answer rivals
          // who have learned his recipe (they need two to five of his matches to read it).
          MinMatchesBeforeSack = 12
          // Above the warning line so a fresh coach is not immediately in unrest, below the initial value
          // because the club just failed.
          HoneymoonConfidence = 55
          // From an ultimatum back above the warning line: nobody sacks the man who has just lifted the cup.
          TitleConfidence = 20
          TitleFansMood = 20
          ReplacementContractYears = 2
          FansFuriousBelow = 20
          FansRestlessBelow = 45
          FansEuphoricFrom = 75
          // Only a player good enough to start feels wronged on the bench; ranks 12+ are squad players by design,
          // and counting them would produce a transfer request every month from every club's 12th and 13th man.
          RegularStarterRank = 11
          // A club's five best players expect to play even where the formation has no place of their own.
          RegularStarRank = 5
          // A month of league football: one missed match is rotation, four weeks in a row is being frozen out.
          UnrestBenchWeeks = 4
          // The final half-season of a contract is when a renewal is normally expected.
          ContractWarningMonths = 6
          // Morale is 0..100 and recovers through results; 3 a week erodes ~12 points over the stand-off before a
          // request instead of making the player useless within days.
          UnrestMoralePerWeek = 3
          TransferRequestWeeks = 3
          BreakoutMaxAge = 21
          // CurrentSkill spans 0..MaximumPotential (200); a youngster normally gains single digits in a season,
          // so +15 (7.5% of the scale) is an outlier worth a headline.
          BreakoutGain = 15
          DebutMaxAge = 19
          AppearanceMilestones = [ 100; 200; 300 ]
          GoalMilestones = [ 50; 100; 150; 200 ]
          RetireMinAge = 34
          RetireHardAge = 38
          // playerValue = 800 * (skill - 30)^2, so 5M is about skill 109: signings of players who matter, not
          // every squad filler moving between small clubs.
          TransferNewsMinFee = 5_000_000m<eur>
          StarSaleTopRank = 3
          FansStarSalePenalty = 8
          FansMarqueeBoost = 6
          // Roughly one approach in three leaks; the rest happen quietly, which keeps rumours noisy but not constant.
          RumourChance = 0.35
          // Roughly 40% of a 38-round league: enough to rule out a late loan signing with a hot streak while
          // leaving a regular who missed a few months eligible.
          AwardMinAppearances = 15
          YoungPlayerMaxAge = 21
          // A goal is the scarcest contribution, so it outweighs an assist; 20 goals + 10 assists (80) dominate
          // the skill term, yet skill (about 75 for a 150-rated player) still separates quiet years from great ones.
          AwardGoalWeight = 3.0
          AwardAssistWeight = 2.0
          AwardSkillWeight = 0.5
          // Up to 20 points for a champion's player: winning matters, but a star on a poor side can still win.
          AwardPositionWeight = 20.0
          // The ceremony publishes every champion, award, promotion, relegation and retirement of the world in one
          // burst, per scope; far above a plausible season so only importance ordering ever decides, never the
          // daily cap that would silently drop them.
          SeasonDeskBudget = 250
          // A sacking is public failure: the next jobs come from a rung below the club that fired you.
          SackReputationFactor = 0.85
          // Boards look at clubs up to this much above the manager's own standing (0-9999 scale), so a sacked
          // first-division coach is wanted in the second division and by weak top-flight sides, not by giants.
          JobReputationReach = 1500
          JobOffersPerWeek = 2
          MaxJobOffers = 3
          // Two weeks: long enough to compare offers, short enough that a board in crisis does not wait forever.
          JobOfferDays = 14
          JobContractYears = 2
          // Only a player among the five best of his club is a name the user's league would miss back on the pitch.
          InjuryReturnTopRank = 5
          // Another club's return is news only for its best player: with the top five of every club in the league,
          // returns from injury were more than a quarter of the season's stories.
          InjuryReturnRivalTopRank = 1
          // A legend gave the club years of the user's time: six seasons and a hundred and eighty matches, about thirty a
          // season as a regular, or six seasons and two promotions won together. A squad turns over in about four
          // seasons, so few stay that long and a long career names a handful per club.
          LegendSeasons = 6
          LegendAppearances = 180
          LegendPromotions = 2
          // A giant slain is a win over one of the top three a top division expects, from a club at least this far
          // below it: the same gap that makes a result an upset.
          GiantReputationGap = 1500
          // A bigger club sounds the user out after a season he finished this many places above the club's expected
          // rank, or one with a promotion or a trophy.
          ApproachRankBeat = 2
          // The suitor stands at least this far above the user's club, so overperforming managers get real approaches.
          ApproachReputationGap = 500
          ApproachDays = 21 }

    let validate (config: WorldPulseConfig) : string list =
        [ if config.NewsRetention < 1 then
              yield "WorldPulse.NewsRetention must be >= 1"
          if config.DailyBudgetUserClub < 0 then
              yield "WorldPulse.DailyBudgetUserClub must be >= 0"
          if config.DailyBudgetUserLeague < 0 then
              yield "WorldPulse.DailyBudgetUserLeague must be >= 0"
          if config.DailyBudgetWorld < 0 then
              yield "WorldPulse.DailyBudgetWorld must be >= 0"
          if config.DuplicateWindowDays < 0 then
              yield "WorldPulse.DuplicateWindowDays must be >= 0"
          if config.InitialBoardConfidence < 0 || config.InitialBoardConfidence > 100 then
              yield "WorldPulse.InitialBoardConfidence must be in [0, 100]"
          if config.InitialFansMood < 0 || config.InitialFansMood > 100 then
              yield "WorldPulse.InitialFansMood must be in [0, 100]"
          if config.RecentResultsKept < 1 then
              yield "WorldPulse.RecentResultsKept must be >= 1"
          if config.BigWinMargin < 2 then
              yield "WorldPulse.BigWinMargin must be >= 2"
          if config.UpsetReputationGap < 1 then
              yield "WorldPulse.UpsetReputationGap must be >= 1"
          if
              config.StreakThresholds.IsEmpty
              || config.StreakThresholds
                 |> List.exists (fun n -> n < 2 || n > config.RecentResultsKept)
              || config.StreakThresholds
                 <> (config.StreakThresholds |> List.distinct |> List.sort)
          then
              yield "WorldPulse.StreakThresholds must be a non-empty ascending list within [2, RecentResultsKept]"
          if config.StreakMajorLength < 2 then
              yield "WorldPulse.StreakMajorLength must be >= 2"
          if config.NewLeaderMinRound < 1 then
              yield "WorldPulse.NewLeaderMinRound must be >= 1"
          if config.HatTrickGoals < 2 then
              yield "WorldPulse.HatTrickGoals must be >= 2"
          if config.ScoringRunMatches < 2 then
              yield "WorldPulse.ScoringRunMatches must be >= 2"
          if config.ClasicoLookaheadDays < 1 then
              yield "WorldPulse.ClasicoLookaheadDays must be >= 1"
          if config.ClasicoTopReputationCount < 2 then
              yield "WorldPulse.ClasicoTopReputationCount must be >= 2"
          if config.ClasicoMinMeetings < 1 then
              yield "WorldPulse.ClasicoMinMeetings must be >= 1"
          if config.ClasicoMaxGoalDifference < 0 then
              yield "WorldPulse.ClasicoMaxGoalDifference must be >= 0"
          if
              config.ExpectedPointsMin < 0.0
              || config.ExpectedPointsMax > 3.0
              || config.ExpectedPointsMin >= config.ExpectedPointsMax
          then
              yield "WorldPulse.ExpectedPoints bounds must satisfy 0 <= Min < Max <= 3"
          if
              config.ExpectedPointsBase < config.ExpectedPointsMin
              || config.ExpectedPointsBase > config.ExpectedPointsMax
          then
              yield "WorldPulse.ExpectedPointsBase must lie within [Min, Max]"
          if config.ExpectedPointsSpread < 0.0 then
              yield "WorldPulse.ExpectedPointsSpread must be >= 0"
          if config.ReputationScale <= 0.0 then
              yield "WorldPulse.ReputationScale must be > 0"
          if config.HomeAdvantagePoints < 0.0 then
              yield "WorldPulse.HomeAdvantagePoints must be >= 0"
          if config.TitleConfidence < 0 || config.TitleFansMood < 0 then
              yield "WorldPulse title gains must be >= 0"
          if config.ConfidenceGain < 0.0 then
              yield "WorldPulse.ConfidenceGain must be >= 0"
          if config.FansMoodGain < 0.0 then
              yield "WorldPulse.FansMoodGain must be >= 0"
          if config.MeanReversionRate < 0.0 || config.MeanReversionRate > 1.0 then
              yield "WorldPulse.MeanReversionRate must be in [0, 1]"
          if
              not (
                  0 <= config.SackThreshold
                  && config.SackThreshold < config.UltimatumThreshold
                  && config.UltimatumThreshold < config.BoardWarningThreshold
                  && config.BoardWarningThreshold <= 100
              )
          then
              yield "WorldPulse thresholds must satisfy 0 <= Sack < Ultimatum < BoardWarning <= 100"
          if config.MinMatchesBeforeSack < 1 then
              yield "WorldPulse.MinMatchesBeforeSack must be >= 1"
          if
              config.HoneymoonConfidence < config.BoardWarningThreshold
              || config.HoneymoonConfidence > 100
          then
              yield "WorldPulse.HoneymoonConfidence must be in [BoardWarningThreshold, 100]"
          if config.ReplacementContractYears < 1 then
              yield "WorldPulse.ReplacementContractYears must be >= 1"
          if
              not (
                  0 < config.FansFuriousBelow
                  && config.FansFuriousBelow < config.FansRestlessBelow
                  && config.FansRestlessBelow < config.FansEuphoricFrom
                  && config.FansEuphoricFrom <= 100
              )
          then
              yield "WorldPulse fans bands must satisfy 0 < Furious < Restless < Euphoric <= 100"
          if config.RegularStarterRank < 1 then
              yield "WorldPulse.RegularStarterRank must be >= 1"
          if config.UnrestBenchWeeks < 1 then
              yield "WorldPulse.UnrestBenchWeeks must be >= 1"
          if config.ContractWarningMonths < 1 then
              yield "WorldPulse.ContractWarningMonths must be >= 1"
          if config.UnrestMoralePerWeek < 0 || config.UnrestMoralePerWeek > 100 then
              yield "WorldPulse.UnrestMoralePerWeek must be in [0, 100]"
          if config.TransferRequestWeeks < 1 then
              yield "WorldPulse.TransferRequestWeeks must be >= 1"
          if config.BreakoutMaxAge < 16 then
              yield "WorldPulse.BreakoutMaxAge must be >= 16"
          if config.BreakoutGain < 1 then
              yield "WorldPulse.BreakoutGain must be >= 1"
          if config.DebutMaxAge < 15 then
              yield "WorldPulse.DebutMaxAge must be >= 15"
          if
              config.AppearanceMilestones |> List.exists (fun n -> n < 1)
              || config.AppearanceMilestones
                 <> (config.AppearanceMilestones |> List.distinct |> List.sort)
          then
              yield "WorldPulse.AppearanceMilestones must be positive, ascending and distinct"
          if
              config.GoalMilestones |> List.exists (fun n -> n < 1)
              || config.GoalMilestones <> (config.GoalMilestones |> List.distinct |> List.sort)
          then
              yield "WorldPulse.GoalMilestones must be positive, ascending and distinct"
          if config.RetireMinAge < 30 || config.RetireHardAge <= config.RetireMinAge then
              yield "WorldPulse retirement ages must satisfy 30 <= RetireMinAge < RetireHardAge"
          if config.TransferNewsMinFee < Money.zero then
              yield "WorldPulse.TransferNewsMinFee must be >= 0"
          if config.StarSaleTopRank < 1 then
              yield "WorldPulse.StarSaleTopRank must be >= 1"
          if config.FansStarSalePenalty < 0 || config.FansStarSalePenalty > 100 then
              yield "WorldPulse.FansStarSalePenalty must be in [0, 100]"
          if config.FansMarqueeBoost < 0 || config.FansMarqueeBoost > 100 then
              yield "WorldPulse.FansMarqueeBoost must be in [0, 100]"
          if config.RumourChance < 0.0 || config.RumourChance > 1.0 then
              yield "WorldPulse.RumourChance must be in [0, 1]"
          if config.AwardMinAppearances < 0 then
              yield "WorldPulse.AwardMinAppearances must be >= 0"
          if config.YoungPlayerMaxAge < 16 then
              yield "WorldPulse.YoungPlayerMaxAge must be >= 16"
          if
              config.AwardGoalWeight < 0.0
              || config.AwardAssistWeight < 0.0
              || config.AwardSkillWeight < 0.0
              || config.AwardPositionWeight < 0.0
          then
              yield "WorldPulse award weights must be >= 0"
          if config.SeasonDeskBudget < 0 then
              yield "WorldPulse.SeasonDeskBudget must be >= 0"
          if config.SackReputationFactor <= 0.0 || config.SackReputationFactor > 1.0 then
              yield "WorldPulse.SackReputationFactor must be in (0, 1]"
          if config.JobReputationReach < 0 then
              yield "WorldPulse.JobReputationReach must be >= 0"
          if
              config.LegendSeasons < 1
              || config.LegendAppearances < 1
              || config.LegendPromotions < 1
          then
              yield "WorldPulse legend thresholds must be >= 1"
          if config.GiantReputationGap < 0 || config.ApproachReputationGap < 0 then
              yield "WorldPulse reputation gaps must be >= 0"
          if config.ApproachRankBeat < 1 || config.ApproachDays < 1 then
              yield "WorldPulse.ApproachRankBeat and ApproachDays must be >= 1"
          if config.JobOffersPerWeek < 1 || config.MaxJobOffers < config.JobOffersPerWeek then
              yield "WorldPulse job offers must satisfy 1 <= JobOffersPerWeek <= MaxJobOffers"
          if config.JobOfferDays < 1 then
              yield "WorldPulse.JobOfferDays must be >= 1"
          if config.JobContractYears < 1 then
              yield "WorldPulse.JobContractYears must be >= 1"
          if config.InjuryReturnTopRank < 1 || config.InjuryReturnRivalTopRank < 1 then
              yield "WorldPulse.InjuryReturnTopRank and InjuryReturnRivalTopRank must be >= 1" ]


/// Money a club earns and spends on the calendar. Per-level lists are indexed by league level, and the last entry
/// serves every deeper level and every club outside a league.
[<Struct>]
type EconomyConfig =
    { BroadcastPerWeek: Money list
      SponsorPerReputationPerWeek: Money
      SupportBase: int
      SupportPerReputation: float
      RivalReputationGap: float
      FillMin: float
      FillBase: float
      FillFansWeight: float
      FillRivalWeight: float
      FillCupBonus: float
      TicketBase: Money
      TicketPerReputation: Money
      CupHomeMatchesEstimate: int
      MeritBase: Money list
      MeritPerPositionAbove: Money list
      StaffSalaryScaleByLevel: float list
      WageRevenueRatio: float
      SurplusWageShare: float
      CrisisWageCut: float
      TransferCashShare: float
      DebtLimitRevenueShare: float
      AmbitionWageSpan: float
      WageScaleAim: float
      WageScaleMin: float
      WageScaleMax: float
      FacilitiesRevenueShare: float
      DividendReserveRevenueShare: float
      DividendShare: float
      RelegationWageCut: float
      CrisisConfidencePenalty: int }

module EconomyConfig =

    let defaults =
        { // Weekly TV money by league level, tuned with the world soak (`world 3`): the top flight was 1.3M, which left
          // the second tier's median club with too little cash; 1.17M and 0.84M keep both medians inside their bands.
          BroadcastPerWeek = [ 1_170_000m<eur>; 840_000m<eur>; 150_000m<eur> ]
          // Sponsorship follows standing. Tuned with the soak from 135: at 135 the top flight's median reached 2.04x its
          // start by season 3; at 67.5 the second tier's median fell to 0.9M and two clubs went insolvent.
          SponsorPerReputationPerWeek = 115m<eur>
          // Every club has at least this many followers, so a small club's gate is not a rounding error on its budget.
          SupportBase = 8000
          // Support grows with reputation: a 9999 club could fill about 68k seats, a 500 club about 11k.
          SupportPerReputation = 6.0
          // Reputation spans 500..9999, so this gap is the full scale: the rivalry weight is the crowd effect of that gap.
          RivalReputationGap = 10000.0
          // Even a club nobody follows sells a quarter of its seats; below that a fixture would be played to an empty ground.
          FillMin = 0.25
          // The fill a club's budget is planned around: most seats go to regular supporters on an ordinary day.
          FillBase = 0.70
          // A full swing of mood (0 to 100) moves the crowd by a quarter of the stadium.
          FillFansWeight = 0.25
          // A visitor drawn from the whole scale adds a tenth of the stadium.
          FillRivalWeight = 0.10
          // Knockout ties and finals sell out faster than league rounds.
          FillCupBonus = 0.05
          // A ticket costs a token amount for small clubs and about 80 at the top of the scale.
          TicketBase = 20m<eur>
          TicketPerReputation = 0.006m<eur>
          // A league of n clubs gives n - 1 home matches and the budget counts them; cups add about one home tie more.
          // A flat 20 promised a 10-club league twice its real gates and left 31% of such clubs in debt within a season
          // (world soak OFC), while a 20-club league plans on the same 20 it always did.
          CupHomeMatchesEstimate = 1
          // Paid to every finisher of a league, so a club that finishes last still earns the base prize of its level.
          MeritBase = [ 10_000_000m<eur>; 3_000_000m<eur>; 500_000m<eur> ]
          // Each club finished below adds this to the prize, so the table pays a steady ladder rather than a cliff.
          MeritPerPositionAbove = [ 500_000m<eur>; 150_000m<eur>; 30_000m<eur> ]
          // Staff pay is drawn from one distribution and scaled by league level. A third level earns about a quarter of
          // the second's income, and at flat pay its staff took 40% of it and left 44% of its clubs in debt within a
          // season (world soak ENG,ITA,JPN,NZL), so it pays a quarter. The second level earns about half of the top
          // flight's income; at the top flight's pay its staff took 16% of it against 8% at the top, and over ten
          // seasons (world soak, seed 7) its median club went from 60M to 13M and a fifth of its clubs into debt.
          StaffSalaryScaleByLevel = [ 1.0; 0.6; 0.25 ]
          // Every recurring cost is paid from this share of expected income: the staff and facilities bills first, the
          // players from what is left. Read as players alone at 0.85, it ignored staff and facilities that cost 15% of
          // a top-flight club's income and up to a quarter of a third-division club's, and over fifteen seasons (world
          // soak, seed 7) 39% of the third division ended in debt. 0.97 leaves the top flight about the 0.85 it was
          // tuned on for players, and the merit prize and transfers above the margin.
          WageRevenueRatio = 0.97
          // A club commits half of its reserves above the board minimum to wages each season. Cash that has piled up
          // over profitable years is otherwise idle; at 0.15 median cash kept climbing for twenty seasons,
          // so half of it goes back into the squad, the most the validation allows.
          SurplusWageShare = 0.5
          // A club in crisis plans its wage bill 15% lower: its cash is gone, and each renewal or signing it cannot fund
          // deepens the hole, so the budget stops ahead of the money rather than after it.
          CrisisWageCut = 0.85
          // Of the cash above the reserve, the club may spend 60% on transfers, leaving the rest as a buffer.
          TransferCashShare = 0.6
          // Crisis is the warning stage before insolvency: a quarter of a year's income in debt. Insolvency, and with it
          // administration, comes at half a year of wages (InsolvencyWageYears), about 0.42 of income at the usual wage
          // ratio; at half a year of income the crisis line sat past it and no club was ever in crisis.
          DebtLimitRevenueShare = 0.25
          // A board at ambition 100 budgets wages this share above its plan and one at 0 this share below. Without a
          // board that bets beyond its income no club ever reached its debt limit, so the economy had no crises.
          AmbitionWageSpan = 0.3
          // The wage level a club pays is set so that its squad would cost this share of its wage budget. The rest is
          // the room a season's signings need.
          WageScaleAim = 0.8
          // However poor the club, a professional does not play for less than this share of the going wage. At 0.6 half the
          // third division sat on the bound after eight seasons and could not bring its bill down to its income.
          WageScaleMin = 0.45
          // However rich the club, players do not ask for more than this multiple of it.
          WageScaleMax = 2.0
          // Ground, training centre and academy cost a twentieth of a club's expected income a year, on top of the
          // upkeep of each facility level, and the wage budget pays them before the players. With no such bill unspent
          // income piled up season after season, and at a tenth 13 to 28% of the clubs were in crisis each season,
          // above the plan's 5 to 15%.
          FacilitiesRevenueShare = 0.05
          // Cash a club keeps at the season roll before its owners take a dividend: four months of expected income. At a
          // year of it the median top club sat on almost two years of wages after ten seasons (`market 10`).
          DividendReserveRevenueShare = 0.35
          // The owners take half of the cash above that reserve each roll, so a hoard drains over a few seasons
          // instead of vanishing at once, and a club that spends it on its squad keeps it.
          DividendShare = 0.5
          // Contracts carry a relegation clause: a relegated club's player wages fall by this share. Dropping a level
          // costs a club about half of its income (second to third division: 840k to 150k a week of TV money), and
          // without the clause relegated clubs carried a bill of 50 to 68M into a level that earns 30 to 47M and made up
          // most of the third division's debtors over fifteen seasons (world soak, seed 7).
          RelegationWageCut = 0.4
          // About two bad defeats' worth of confidence (a defeat as an even side costs about 7 in WorldPulseConfig).
          CrisisConfidencePenalty = 15 }

    let validate (config: EconomyConfig) : string list =
        [ if
              config.BroadcastPerWeek.IsEmpty
              || config.BroadcastPerWeek |> List.exists (fun v -> v < Money.zero)
          then
              yield "WorldEngine.Economy.BroadcastPerWeek must be a non-empty list of amounts >= 0"
          if config.SponsorPerReputationPerWeek < Money.zero then
              yield "WorldEngine.Economy.SponsorPerReputationPerWeek must be >= 0"
          if config.DividendReserveRevenueShare < 0.0 then
              yield "WorldEngine.Economy.DividendReserveRevenueShare must be >= 0"
          if config.DividendShare < 0.0 || config.DividendShare > 1.0 then
              yield "WorldEngine.Economy.DividendShare must be between 0 and 1"
          if config.RelegationWageCut < 0.0 || config.RelegationWageCut >= 1.0 then
              yield "WorldEngine.Economy.RelegationWageCut must be in [0, 1)"
          if config.SupportBase < 1 then
              yield "WorldEngine.Economy.SupportBase must be >= 1"
          if config.SupportPerReputation < 0.0 then
              yield "WorldEngine.Economy.SupportPerReputation must be >= 0"
          if config.RivalReputationGap <= 0.0 then
              yield "WorldEngine.Economy.RivalReputationGap must be > 0"
          if config.FillMin <= 0.0 || config.FillMin > 1.0 then
              yield "WorldEngine.Economy.FillMin must be in (0, 1]"
          if config.FillBase < config.FillMin || config.FillBase > 1.0 then
              yield "WorldEngine.Economy.FillBase must be in [FillMin, 1]"
          if
              config.FillFansWeight < 0.0
              || config.FillRivalWeight < 0.0
              || config.FillCupBonus < 0.0
          then
              yield "WorldEngine.Economy fill weights must be >= 0"
          if config.TicketBase < Money.zero || config.TicketPerReputation < Money.zero then
              yield "WorldEngine.Economy ticket prices must be >= 0"
          if config.CupHomeMatchesEstimate < 0 then
              yield "WorldEngine.Economy.CupHomeMatchesEstimate must be >= 0"
          if
              config.MeritBase.IsEmpty
              || config.MeritBase |> List.exists (fun v -> v < Money.zero)
          then
              yield "WorldEngine.Economy.MeritBase must be a non-empty list of amounts >= 0"
          if
              config.MeritPerPositionAbove.IsEmpty
              || config.MeritPerPositionAbove |> List.exists (fun v -> v < Money.zero)
          then
              yield "WorldEngine.Economy.MeritPerPositionAbove must be a non-empty list of amounts >= 0"
          if
              config.StaffSalaryScaleByLevel.IsEmpty
              || config.StaffSalaryScaleByLevel |> List.exists (fun v -> v <= 0.0 || v > 1.0)
          then
              yield "WorldEngine.Economy.StaffSalaryScaleByLevel must be a non-empty list of scales in (0, 1]"
          if config.WageRevenueRatio <= 0.0 || config.WageRevenueRatio > 1.0 then
              yield "WorldEngine.Economy.WageRevenueRatio must be in (0, 1]"
          if config.CrisisWageCut <= 0.0 || config.CrisisWageCut > 1.0 then
              yield "WorldEngine.Economy.CrisisWageCut must be in (0, 1]"
          if config.SurplusWageShare < 0.0 || config.SurplusWageShare > 0.5 then
              yield "WorldEngine.Economy.SurplusWageShare must be in [0, 0.5]"
          if config.TransferCashShare < 0.0 || config.TransferCashShare > 1.0 then
              yield "WorldEngine.Economy.TransferCashShare must be in [0, 1]"
          if config.DebtLimitRevenueShare < 0.0 then
              yield "WorldEngine.Economy.DebtLimitRevenueShare must be >= 0"
          if config.FacilitiesRevenueShare < 0.0 || config.FacilitiesRevenueShare > 0.5 then
              yield "WorldEngine.Economy.FacilitiesRevenueShare must be in [0, 0.5]"
          if config.AmbitionWageSpan < 0.0 || config.AmbitionWageSpan >= 1.0 then
              yield "WorldEngine.Economy.AmbitionWageSpan must be in [0, 1)"
          if config.WageScaleAim <= 0.0 || config.WageScaleAim > 1.0 then
              yield "WorldEngine.Economy.WageScaleAim must be in (0, 1]"
          if
              config.WageScaleMin <= 0.0
              || config.WageScaleMin > 1.0
              || config.WageScaleMax < 1.0
          then
              yield "WorldEngine.Economy wage scales must satisfy 0 < WageScaleMin <= 1 <= WageScaleMax"
          if config.CrisisConfidencePenalty < 0 || config.CrisisConfidencePenalty > 100 then
              yield "WorldEngine.Economy.CrisisConfidencePenalty must be in [0, 100]" ]

/// How the transfer market between managers behaves: windows, negotiation pacing, squad floors and ceilings, and the
/// prices clubs ask. Read by the AI pass, the daily negotiation advance and the squad upkeep phase.
type MarketConfig =
    {
        SummerOpenMonth: int
        SummerOpenDay: int
        SummerCloseMonth: int
        SummerCloseDay: int
        WinterOpenMonth: int
        WinterOpenDay: int
        WinterCloseMonth: int
        WinterCloseDay: int
        MaxOpenNegotiationsPerClub: int
        NegotiationDays: int
        StaleNegotiationDays: int
        TargetSquadMin: int
        TargetSquadMax: int
        MinGoalkeepers: int
        ImportantSellRank: int
        ImportantSellMultiplier: float
        RegularSellRank: int
        RegularSellMultiplier: float
        SurplusSellMultiplier: float
        ListedSellMultiplier: float
        CounterFloor: float
        /// Reputation points a player weighs as much as going from the bench to the starting eleven.
        AgencyReputationScale: int
        /// Weight of the log of the wage he is offered over the wage he asks.
        AgencySalaryWeight: float
        /// Weight of the share of minutes he expects at the buyer over the share he has now.
        AgencyMinutesWeight: float
        /// Share of minutes a player expects as the best of his position in a squad.
        StarterMinutesShare: float
        /// Share as the second best of his position.
        RotationMinutesShare: float
        /// Share behind two or more better players of his position.
        BenchMinutesShare: float
        /// Largest cut of his present wage a player takes for a move he wants.
        AgencyWageCutMax: float
        /// Share over its own wage level a club goes to meet a player's demand.
        WageStretch: float
        /// Transfer money over wage money, all clubs together, at which players sell at their reference value.
        HeatNormalShare: float
        /// How strongly prices follow the money about: 0 not at all, 1 in proportion.
        HeatElasticity: float
        HeatMin: float
        HeatMax: float
        /// Most a seller adds for a buyer to whom the fee is small change.
        RichBuyerPremium: float
        /// Share of the buyer's transfer budget from which a fee is no longer small change.
        RichBuyerFeeShare: float
        /// Half width of the bargaining luck in a price, drawn once per player and season.
        HaggleSpread: float
        /// Price factor of a seller whose wage bill is over its budget.
        StrainedPriceDiscount: float
        /// Days a seller holds the bids for one player before it answers, so rivals can match or raise.
        BidWindowDays: int
        /// Least raise over the leading bid, as a share of it, an AI buyer makes to take the lead.
        BidRaiseStep: float
        /// Times a club or a player says no in one negotiation before the buyer is no longer heard.
        TalksPatience: int
        /// Days the user has to answer a club that pays the release clause of one of his players.
        ClauseAnswerDays: int
        /// The most the user's club raises a player's wage to keep him from a club that pays his clause.
        KeepRaiseMax: float
        /// Rounds of talks on a window's last day, after the day's own.
        DeadlineRounds: int
        /// Least reputation of a club that lends young players out for minutes.
        LoanLenderMinReputation: int
        /// Least reputation gap between a lender and the club it lends to.
        LoanReputationGap: int
        /// Youngest and oldest age of a development loan.
        LoanMinAge: int
        LoanMaxAge: int
        /// Least gap between potential and skill that makes a young player worth developing on loan.
        LoanPotentialGap: int
        /// Share of the loaned player's wage the borrowing club pays.
        LoanDestinationWageShare: float
        /// Most development loans one lender arranges in a window.
        LoansPerLenderPerWindow: int
        /// Morale a young player gains from a loan that brings him minutes.
        LoanMoveMorale: int
        /// Month (1..12) from which a player whose contract ends at the next roll may agree a free move elsewhere.
        PreContractFromMonth: int
        /// Most pre-contracts one club signs in a week.
        PreContractsPerClubPerWeek: int
        /// Multiple of his value at signing at signing that a new contract writes as the player's release clause.
        ReleaseClauseValueMultiple: float
        RaiseDemandRatio: float
        TransferContractYears: int
        FreeAgentSigningsPerWeek: int
        /// What a player without a club asks to sign, as a share of his value.
        FreeAgentFeeShare: float
        /// Share of the wage budget a club may fill with free agents; the rest waits for raises, renewals and transfers.
        FreeAgentWageShare: float
        /// Days without a club after which a free agent no longer holds out for one as big as his last.
        FreeAgentPatienceDays: int
        YoungMaxAge: int
        PrimeMaxAge: int
        YoungContractYears: int
        PrimeContractYears: int
        VeteranContractYears: int
        CrisisListWageShare: float
        CrisisPriceDiscount: float
        DevelopmentSignsPerWindow: int
        DevelopmentMaxAge: int
        OutbidNewsRank: int
        QualityGapBelowXi: int
        QualityUpgradeGap: int
        MaxQualityNeedsPerWindow: int
        /// Players bought in a window after which a club stops looking for upgrades and only fills gaps.
        UpgradesPerWindow: int
        OneInOneOutRank: int
        FreeAgentFillSize: int
        FreeAgentFillMaxAge: int
        FillMinShareOfMedian: float
    }

module MarketConfig =

    let defaults =
        { // Clubs spend the summer window on their squads; the football calendar's first month is the usual peak.
          SummerOpenMonth = 7
          SummerOpenDay = 1
          // Two months after opening covers the pre-season, then the window closes before the league starts.
          SummerCloseMonth = 8
          SummerCloseDay = 31
          // A month in midwinter, when injuries and form have shown which positions need cover.
          WinterOpenMonth = 1
          WinterOpenDay = 1
          WinterCloseMonth = 1
          WinterCloseDay = 31
          // Two talks at once is what a scouting department can run; a third would just be a backlog of approaches.
          MaxOpenNegotiationsPerClub = 2
          // Three weeks is long enough for a counter and a player's answer, short enough that a stalled talk ends
          // before the next window.
          NegotiationDays = 21
          // A closed negotiation stays visible in the transfer pages for a month, then is dropped from the world.
          StaleNegotiationDays = 30
          // Below 24 a squad cannot cover a season's injuries and suspensions, so no club sells into that.
          TargetSquadMin = 24
          // Above 32 a club is hoarding; the window trims it, and the buyer side stops signing at this size.
          TargetSquadMax = 32
          // A squad with one keeper cannot start a match if he is injured; two keeps a cover keeper available.
          MinGoalkeepers = 2
          // The three best players by skill are the ones a club will not sell cheaply.
          ImportantSellRank = 3
          // A star is priced at 1.5 of market value so an approach must be serious to get a yes.
          ImportantSellMultiplier = 1.5
          // The first eighteen are the regular starters and the rotation; they ask a modest premium.
          RegularSellRank = 18
          RegularSellMultiplier = 1.1
          // A squad player beyond the regulars is worth market value less a discount, so he is cheap to move.
          SurplusSellMultiplier = 0.8
          // A player who asked to leave, or a club in financial crisis, sells at a discount to reach a deal.
          ListedSellMultiplier = 0.7
          // An offer below 80% of the ask is not worth a counter; the seller just refuses it.
          CounterFloor = 0.8
          // A settled player gives up 1500 reputation points only for the minutes a starting place brings him.
          AgencyReputationScale = 1500
          // A 50% raise weighs about as much as a starting place (2 x ln 1.5 = 0.81 against 0.9).
          AgencySalaryWeight = 2.0
          // Minutes are the unit the other weights are measured against.
          AgencyMinutesWeight = 1.0
          // The best of his position plays nearly every match.
          StarterMinutesShare = 1.0
          // The second best shares the place through rotation, injuries and suspensions.
          RotationMinutesShare = 0.5
          // Third in line plays a cup tie and the odd substitute appearance.
          BenchMinutesShare = 0.1
          // A fifth off is what a man on the bench gives up to play. At a third the big clubs' reserves spread over the
          // small ones and the order of standing dissolved in ten seasons.
          AgencyWageCutMax = 0.2
          // A quarter over its own level is what a club can hide in one contract before the rest of the squad asks for it.
          WageStretch = 0.25
          // What the boards release for fees over what they approve for wages once a career has settled: between 0.16 and
          // 0.23 from the second season on (`market 10`), so a settled season sells at about the plain price.
          HeatNormalShare = 0.18
          // Twice the money makes players three fifths dearer, so part of a wave of money goes into prices and the rest
          // buys more players.
          HeatElasticity = 0.7
          // A poor market still pays for players, and a flood of money does not double them.
          HeatMin = 0.8
          HeatMax = 1.6
          // A seller who knows the buyer has plenty asks a quarter more, the edge a rich club complains about.
          RichBuyerPremium = 0.25
          // A fee of half the budget is a real decision, so nobody takes the buyer for a rich one.
          RichBuyerFeeShare = 0.5
          // A tenth either way: enough that two equal players do not cost the same, too little to turn a deal round.
          HaggleSpread = 0.1
          // A club over its wage budget needs the wage off its books and gives up a tenth of the price for it.
          StrainedPriceDiscount = 0.9
          // Two days (48 hours) is the time rival clubs get to match a bid before the seller answers.
          BidWindowDays = 2
          // A raise of 5% is the least a club makes to take the lead; less is not a serious counter.
          BidRaiseStep = 0.05
          // Two chances to correct an offer: one is a guess, and more would let the user find every price by trying.
          TalksPatience = 3
          // Three days are enough to weigh new terms and short enough to feel like a clock.
          ClauseAnswerDays = 3
          // Past 60% the wage would unsettle the rest of the squad's pay more than losing him costs.
          KeepRaiseMax = 1.6
          // A bid needs three steps (the club, the counter, the player), so a talk opened that morning can still close.
          DeadlineRounds = 3
          // Clubs in the upper half of the reputation scale have more young players than places to play them.
          LoanLenderMinReputation = 5000
          // A loan is a step down to a club where the young player will play.
          LoanReputationGap = 1000
          // Development loans are for players past the academy and before their prime.
          LoanMinAge = 18
          LoanMaxAge = 22
          // Any growth left is worth a season of matches. At ten points nobody qualified after two seasons: a youngster who
          // trains at a club is within a few points of his ceiling by 20, so the loan market died (`market 10`).
          LoanPotentialGap = 1
          // The borrower pays half the wage; the lender pays the rest for the development.
          LoanDestinationWageShare = 0.5
          // Two loans per window per lender keeps a big club from emptying its reserve squad at once.
          LoansPerLenderPerWindow = 2
          // A loan to play is good news for a young player, worth about a good week of matches.
          LoanMoveMorale = 5
          // The last six months of a contract that ends on 1 July start in January.
          PreContractFromMonth = 1
          // One free signing a week per club: the market spreads them over the spring.
          PreContractsPerClubPerWeek = 1
          // Three times his value is a price no ordinary bid reaches: only a club set on the player pays it.
          ReleaseClauseValueMultiple = 3.0
          // A player on a contract wants a 10% raise to change clubs, so a bench player does not move for the same money.
          RaiseDemandRatio = 1.1
          // Three years is the contract a club offers a transfer target; signings keep the same term.
          TransferContractYears = 3
          // Clubs below the squad floor sign at most one free agent a week, so the floor is restored over weeks, not days.
          FreeAgentSigningsPerWeek = 1
          // With no club to pay, he and his agent keep part of the fee the buyer saves. Half leaves him cheaper than a
          // transfer, and dear enough that signing him to sell him on is no business.
          FreeAgentFeeShare = 0.5
          // A small club's budget moves by up to a tenth from one season to the next, and raises come on top. Free men who
          // filled it to the last euro left the club over it, with nobody to sell to.
          FreeAgentWageShare = 0.85
          // About half a season: a man from a giant does not drop three divisions in his first summer, but by the turn of
          // the year he takes what there is.
          FreeAgentPatienceDays = 150
          // Under 24 a free agent is on a long deal: the club is buying development time.
          YoungMaxAge = 24
          // Players up to 30 get a two-year deal; older players do not get a longer contract than a year.
          PrimeMaxAge = 30
          YoungContractYears = 3
          PrimeContractYears = 2
          VeteranContractYears = 1
          // A club in crisis lists its highest earners above the club's median salary until their wages reach 15% of
          // its wage bill: a sale is the only lever a club in trouble has on that bill.
          CrisisListWageShare = 0.15
          // A club in crisis asks 20% less for a player it sells, since the buyer knows it has to sell.
          CrisisPriceDiscount = 0.8
          // A club below its ceiling may take one youngster a window: the academy's own sort of player, signed cheaply.
          DevelopmentSignsPerWindow = 1
          // A development signing is a youngster no older than 21, whose potential is at least the club's median skill.
          DevelopmentMaxAge = 21
          // Only the three best of a club in the user's league, or of a rival top club, make a story when they are outbid.
          OutbidNewsRank = 3
          // A position whose best available player trails the mean of the club's best eleven by more than this is a
          // weak link in the XI. With veteran decline starting at 31, 11 keeps top-club paid signings steady inside
          // 1..4 a season over ten years while still targeting real holes in the XI (`market 10`).
          QualityGapBelowXi = 11
          // A quality signing must beat the club's current best at the position by this much, or it changes nothing.
          QualityUpgradeGap = 10
          // Two quality needs a window is what a club's scouting can chase; more would dilute every approach.
          MaxQualityNeedsPerWindow = 2
          // One new star a window is what a dressing room takes in. Without a limit the clubs with money bought one every
          // Monday the first summers, and the market went quiet once they had them all.
          UpgradesPerWindow = 1
          // The eighteen best of a squad are its starters and rotation; a club at its ceiling may only add a quality
          // player if the player it gives up comes from outside them.
          OneInOneOutRank = 18
          // A club below this many contracted players fills a gap without paying a fee: a squad of 30 covers its XI,
          // rotation and injuries, so a fee-free gain is worth taking below it.
          FreeAgentFillSize = 30
          // Thirty-one is the last age at which a free agent still has a playing career worth a club's wage room.
          FreeAgentFillMaxAge = 31
          // A short club signs a free agent within a tenth of its own median: a depth player near its level is
          // what a thin squad needs, while the median-or-better rule left clubs filling from too few players.
          FillMinShareOfMedian = 0.9 }

    /// Window dates are month-day pairs; the comparison uses month*100+day so a window never depends on the year.
    let private key (month: int) (day: int) = month * 100 + day

    let private inWindow (openMonth: int, openDay: int) (closeMonth: int, closeDay: int) (date: System.DateTime) =
        let today = key date.Month date.Day
        today >= key openMonth openDay && today <= key closeMonth closeDay

    /// Whether either transfer window is open on `date`.
    let windowOpen (config: MarketConfig) (date: System.DateTime) : bool =
        inWindow (config.SummerOpenMonth, config.SummerOpenDay) (config.SummerCloseMonth, config.SummerCloseDay) date
        || inWindow (config.WinterOpenMonth, config.WinterOpenDay) (config.WinterCloseMonth, config.WinterCloseDay) date

    /// The first day of the window open on `date`, None outside the windows. Both windows open and close within one
    /// calendar year, as `inWindow` assumes.
    let windowStart (config: MarketConfig) (date: System.DateTime) : System.DateTime option =
        if
            inWindow
                (config.SummerOpenMonth, config.SummerOpenDay)
                (config.SummerCloseMonth, config.SummerCloseDay)
                date
        then
            Some(System.DateTime(date.Year, config.SummerOpenMonth, config.SummerOpenDay))
        elif
            inWindow
                (config.WinterOpenMonth, config.WinterOpenDay)
                (config.WinterCloseMonth, config.WinterCloseDay)
                date
        then
            Some(System.DateTime(date.Year, config.WinterOpenMonth, config.WinterOpenDay))
        else
            None

    /// The day a window starts; squads are trimmed and crisis clubs list players on it.
    let windowOpensOn (config: MarketConfig) (date: System.DateTime) : bool =
        (date.Month = config.SummerOpenMonth && date.Day = config.SummerOpenDay)
        || (date.Month = config.WinterOpenMonth && date.Day = config.WinterOpenDay)

    /// The last day of a window; surplus players still on a club's books are released on it.
    let windowClosesOn (config: MarketConfig) (date: System.DateTime) : bool =
        (date.Month = config.SummerCloseMonth && date.Day = config.SummerCloseDay)
        || (date.Month = config.WinterCloseMonth && date.Day = config.WinterCloseDay)

    /// The window that contains `date`, or the summer window of its year when none is open, as calendar dates.
    let windowAround (config: MarketConfig) (date: System.DateTime) : System.DateTime * System.DateTime =
        if
            inWindow
                (config.WinterOpenMonth, config.WinterOpenDay)
                (config.WinterCloseMonth, config.WinterCloseDay)
                date
        then
            System.DateTime(date.Year, config.WinterOpenMonth, config.WinterOpenDay),
            System.DateTime(date.Year, config.WinterCloseMonth, config.WinterCloseDay)
        else
            System.DateTime(date.Year, config.SummerOpenMonth, config.SummerOpenDay),
            System.DateTime(date.Year, config.SummerCloseMonth, config.SummerCloseDay)

    let private daysIn (month: int) =
        match month with
        | 2 -> 28
        | 4
        | 6
        | 9
        | 11 -> 30
        | _ -> 31

    let private isMonthDay (month: int) (day: int) =
        month >= 1 && month <= 12 && day >= 1 && day <= daysIn month

    let validate (config: MarketConfig) : string list =
        let summerValid =
            isMonthDay config.SummerOpenMonth config.SummerOpenDay
            && isMonthDay config.SummerCloseMonth config.SummerCloseDay

        let winterValid =
            isMonthDay config.WinterOpenMonth config.WinterOpenDay
            && isMonthDay config.WinterCloseMonth config.WinterCloseDay

        [ if not summerValid then
              yield "WorldEngine.Market summer window dates must be real month and day pairs"
          elif key config.SummerOpenMonth config.SummerOpenDay > key config.SummerCloseMonth config.SummerCloseDay then
              yield "WorldEngine.Market summer window must not close before it opens"
          if not winterValid then
              yield "WorldEngine.Market winter window dates must be real month and day pairs"
          elif key config.WinterOpenMonth config.WinterOpenDay > key config.WinterCloseMonth config.WinterCloseDay then
              yield "WorldEngine.Market winter window must not close before it opens"
          if config.MaxOpenNegotiationsPerClub < 1 then
              yield "WorldEngine.Market.MaxOpenNegotiationsPerClub must be >= 1"
          if config.NegotiationDays < 1 then
              yield "WorldEngine.Market.NegotiationDays must be >= 1"
          if config.StaleNegotiationDays < 0 then
              yield "WorldEngine.Market.StaleNegotiationDays must be >= 0"
          if config.MinGoalkeepers < 1 then
              yield "WorldEngine.Market.MinGoalkeepers must be >= 1"
          if config.TargetSquadMin < 1 then
              yield "WorldEngine.Market.TargetSquadMin must be >= 1"
          if config.TargetSquadMax < config.TargetSquadMin then
              yield "WorldEngine.Market.TargetSquadMax must be >= TargetSquadMin"
          if config.OneInOneOutRank < 1 then
              yield "WorldEngine.Market.OneInOneOutRank must be >= 1"
          if
              config.FreeAgentFillSize < config.TargetSquadMin
              || config.FreeAgentFillSize > config.TargetSquadMax
          then
              yield "WorldEngine.Market.FreeAgentFillSize must be within TargetSquadMin..TargetSquadMax"
          if config.FreeAgentFillMaxAge < 16 then
              yield "WorldEngine.Market.FreeAgentFillMaxAge must be >= 16"
          if config.FillMinShareOfMedian <= 0.0 || config.FillMinShareOfMedian > 1.0 then
              yield "WorldEngine.Market.FillMinShareOfMedian must be in (0, 1]"
          if
              config.ImportantSellRank < 1
              || config.RegularSellRank < config.ImportantSellRank
          then
              yield "WorldEngine.Market sell ranks must satisfy 1 <= ImportantSellRank <= RegularSellRank"
          if
              config.ImportantSellMultiplier < config.RegularSellMultiplier
              || config.RegularSellMultiplier < config.SurplusSellMultiplier
              || config.SurplusSellMultiplier <= 0.0
              || config.ListedSellMultiplier <= 0.0
          then
              yield "WorldEngine.Market sell multipliers must be positive and descend from important to surplus"
          if config.CounterFloor <= 0.0 || config.CounterFloor > 1.0 then
              yield "WorldEngine.Market.CounterFloor must be in (0, 1]"
          if config.AgencyReputationScale <= 0 then
              yield "WorldEngine.Market.AgencyReputationScale must be > 0"
          if config.AgencySalaryWeight < 0.0 || config.AgencyMinutesWeight < 0.0 then
              yield "WorldEngine.Market agency weights must be >= 0"
          if
              not (
                  config.BenchMinutesShare >= 0.0
                  && config.BenchMinutesShare <= config.RotationMinutesShare
                  && config.RotationMinutesShare <= config.StarterMinutesShare
                  && config.StarterMinutesShare <= 1.0
              )
          then
              yield "WorldEngine.Market minutes shares must satisfy 0 <= bench <= rotation <= starter <= 1"
          if config.AgencyWageCutMax < 0.0 || config.AgencyWageCutMax >= 1.0 then
              yield "WorldEngine.Market.AgencyWageCutMax must be in [0, 1)"
          if config.WageStretch < 0.0 then
              yield "WorldEngine.Market.WageStretch must be >= 0"
          if config.HeatNormalShare <= 0.0 || config.HeatElasticity < 0.0 then
              yield "WorldEngine.Market heat needs HeatNormalShare > 0 and HeatElasticity >= 0"
          if config.HeatMin <= 0.0 || config.HeatMin > 1.0 || config.HeatMax < 1.0 then
              yield "WorldEngine.Market heat bounds must satisfy 0 < HeatMin <= 1 <= HeatMax"
          if config.RichBuyerPremium < 0.0 || config.RichBuyerFeeShare <= 0.0 then
              yield "WorldEngine.Market.RichBuyerPremium must be >= 0 and RichBuyerFeeShare > 0"
          if config.HaggleSpread < 0.0 || config.HaggleSpread >= 1.0 then
              yield "WorldEngine.Market.HaggleSpread must be in [0, 1)"
          if config.StrainedPriceDiscount <= 0.0 || config.StrainedPriceDiscount > 1.0 then
              yield "WorldEngine.Market.StrainedPriceDiscount must be in (0, 1]"
          if config.BidWindowDays < 0 then
              yield "WorldEngine.Market.BidWindowDays must be >= 0"
          if config.BidRaiseStep <= 0.0 then
              yield "WorldEngine.Market.BidRaiseStep must be > 0"
          if config.TalksPatience < 1 then
              yield "WorldEngine.Market.TalksPatience must be >= 1"
          if config.ClauseAnswerDays < 1 then
              yield "WorldEngine.Market.ClauseAnswerDays must be >= 1"
          if config.KeepRaiseMax < 1.0 then
              yield "WorldEngine.Market.KeepRaiseMax must be >= 1"
          if config.DeadlineRounds < 0 then
              yield "WorldEngine.Market.DeadlineRounds must be >= 0"
          if config.LoanMinAge < 15 || config.LoanMaxAge < config.LoanMinAge then
              yield "WorldEngine.Market loan ages must satisfy 15 <= LoanMinAge <= LoanMaxAge"
          if
              config.LoanReputationGap < 0
              || config.LoanPotentialGap < 0
              || config.LoansPerLenderPerWindow < 0
          then
              yield "WorldEngine.Market loan gaps and counts must be >= 0"
          if config.LoanDestinationWageShare < 0.0 || config.LoanDestinationWageShare > 1.0 then
              yield "WorldEngine.Market.LoanDestinationWageShare must be in [0, 1]"
          if config.PreContractFromMonth < 1 || config.PreContractFromMonth > 12 then
              yield "WorldEngine.Market.PreContractFromMonth must be in [1, 12]"
          if config.PreContractsPerClubPerWeek < 0 then
              yield "WorldEngine.Market.PreContractsPerClubPerWeek must be >= 0"
          if config.ReleaseClauseValueMultiple < 1.0 then
              yield "WorldEngine.Market.ReleaseClauseValueMultiple must be >= 1"
          if config.RaiseDemandRatio < 1.0 then
              yield "WorldEngine.Market.RaiseDemandRatio must be >= 1"
          if config.TransferContractYears < 1 then
              yield "WorldEngine.Market.TransferContractYears must be >= 1"
          if config.FreeAgentSigningsPerWeek < 0 then
              yield "WorldEngine.Market.FreeAgentSigningsPerWeek must be >= 0"
          if config.FreeAgentFeeShare < 0.0 || config.FreeAgentFeeShare >= 1.0 then
              yield "WorldEngine.Market.FreeAgentFeeShare must be in [0, 1)"
          if config.FreeAgentWageShare <= 0.0 || config.FreeAgentWageShare > 1.0 then
              yield "WorldEngine.Market.FreeAgentWageShare must be in (0, 1]"
          if config.FreeAgentPatienceDays < 1 then
              yield "WorldEngine.Market.FreeAgentPatienceDays must be >= 1"
          if config.YoungMaxAge >= config.PrimeMaxAge then
              yield "WorldEngine.Market age bands must satisfy YoungMaxAge < PrimeMaxAge"
          if
              config.YoungContractYears < 1
              || config.PrimeContractYears < 1
              || config.VeteranContractYears < 1
          then
              yield "WorldEngine.Market contract years must be >= 1"
          if config.CrisisListWageShare < 0.0 || config.CrisisListWageShare > 1.0 then
              yield "WorldEngine.Market.CrisisListWageShare must be in [0, 1]"
          if config.CrisisPriceDiscount <= 0.0 || config.CrisisPriceDiscount > 1.0 then
              yield "WorldEngine.Market.CrisisPriceDiscount must be in (0, 1]"
          if config.DevelopmentSignsPerWindow < 0 then
              yield "WorldEngine.Market.DevelopmentSignsPerWindow must be >= 0"
          if config.DevelopmentMaxAge < 16 then
              yield "WorldEngine.Market.DevelopmentMaxAge must be >= 16"
          if config.OutbidNewsRank < 1 then
              yield "WorldEngine.Market.OutbidNewsRank must be >= 1"
          if config.QualityGapBelowXi < 0 then
              yield "WorldEngine.Market.QualityGapBelowXi must be >= 0"
          if config.QualityUpgradeGap < 1 then
              yield "WorldEngine.Market.QualityUpgradeGap must be >= 1"
          if config.MaxQualityNeedsPerWindow < 0 then
              yield "WorldEngine.Market.MaxQualityNeedsPerWindow must be >= 0"
          if config.UpgradesPerWindow < 1 then
              yield "WorldEngine.Market.UpgradesPerWindow must be >= 1" ]

/// What the calendar announces: the strength ranking that names favourites, and the margin that keeps a title a race.
type AgendaConfig =
    { PreviewFavourites: int
      StrengthSquadSize: int
      TitleRaceGapPoints: int
      MonthAwardsMinRounds: int
      TableWatchDaysBefore: int
      OpponentFocusDaysBefore: int
      OpponentFormMatches: int }

module AgendaConfig =

    let defaults =
        { // Three favourites is what a preview can name without reading like a full table.
          PreviewFavourites = 3
          // Strength is the mean of a club's best eighteen, the same group the squad rules call the regulars.
          StrengthSquadSize = 18
          // Three points is one win's margin in the league's rules: a closer top two is still a race on the last day.
          TitleRaceGapPoints = 3
          // Three rounds is the least a month can say about form; a month with fewer is left without its awards.
          MonthAwardsMinRounds = 3
          // Midweek of a Saturday round: the table has settled from the last round and the next is still ahead.
          TableWatchDaysBefore = 3
          // Two days out, one before the eve's preview, so the club's own build-up does not collide with the round's.
          OpponentFocusDaysBefore = 2
          // Five league matches is the form window a preview quotes.
          OpponentFormMatches = 5 }

    let validate (config: AgendaConfig) : string list =
        [ if config.PreviewFavourites < 1 then
              yield "WorldEngine.Agenda.PreviewFavourites must be >= 1"
          if config.StrengthSquadSize < 1 then
              yield "WorldEngine.Agenda.StrengthSquadSize must be >= 1"
          if config.TitleRaceGapPoints < 0 then
              yield "WorldEngine.Agenda.TitleRaceGapPoints must be >= 0"
          if config.MonthAwardsMinRounds < 1 then
              yield "WorldEngine.Agenda.MonthAwardsMinRounds must be >= 1"
          // The eve is the day before a round, so a focus two days out is the earliest that is not already the eve.
          if config.OpponentFocusDaysBefore < 2 then
              yield "WorldEngine.Agenda.OpponentFocusDaysBefore must be >= 2"
          if config.TableWatchDaysBefore <= config.OpponentFocusDaysBefore then
              yield "WorldEngine.Agenda.TableWatchDaysBefore must be > OpponentFocusDaysBefore"
          if config.OpponentFormMatches < 1 then
              yield "WorldEngine.Agenda.OpponentFormMatches must be >= 1" ]

/// How club and player reputation move at each season roll. Club reputation is the standing a club's sponsors, gates,
/// rivals and boards read, so it has to move with results or the world never changes.
[<Struct>]
type ReputationConfig =
    { SkillRep: int
      RepPerRankBeaten: int
      TitleBonusLeague: int
      TitleBonusDomesticCup: int
      TitleBonusContinental: int
      PromotionBonus: int
      RelegationPenalty: int
      MeanReversion: float
      LevelAnchor: int list
      MinClubReputation: int
      MaxClubReputation: int
      PlayerRepBlend: float
      AppearanceRep: int
      GoalRep: int
      AwardRep: int
      MinPlayerReputation: int
      MaxPlayerReputation: int
      RisingNewsDelta: int
      FallingNewsDelta: int }

module ReputationConfig =

    let defaults =
        { // Matches the generated starting reputation (CurrentSkill * 5), so a player's target is his skill's own yardstick.
          SkillRep = 5
          // A club that finishes ten places above its reputation rank gains 600, about a fifth of the 500..9999 scale.
          RepPerRankBeaten = 42
          // A league title is worth a few seasons of over-performance, so one good year can lift a club a tier's worth.
          TitleBonusLeague = 400
          // A domestic cup is a smaller prize than the league and is not contested by every club of the league.
          TitleBonusDomesticCup = 250
          // A continental title is the rarest prize in the world, so it outweighs a league championship.
          TitleBonusContinental = 600
          // Promotion is the step that changes a club's market, so it is worth most of a title.
          PromotionBonus = 300
          // Relegation costs about as much as a title earned, so a relegated giant is not left at the top of its level.
          RelegationPenalty = 400
          // Pulls a club toward its level's typical reputation each season; at 0.05 about a tenth of an outlier's gap
          // remains after 40 seasons without results, which is slow enough that a single bad decade is not erased.
          MeanReversion = 0.05
          // Typical reputation of a first, second and third level club, used by mean reversion; deeper levels use the last.
          LevelAnchor = [ 6000; 2800; 1200 ]
          // Club reputation spans 500..9999 at generation (ClubGen), so movement stays inside the same scale.
          MinClubReputation = 500
          MaxClubReputation = 9999
          // A player's reputation follows a third of the way to his target each season: visible progress without a
          // single season's form erasing years of standing.
          PlayerRepBlend = 0.35
          // Two points per appearance: a regular season (about 30 matches) adds about 60, the same order as a good season's skill.
          AppearanceRep = 2
          // A goal is worth three appearances: it is the scarcest contribution a player makes.
          GoalRep = 6
          // An award is the strongest public signal of a season; it outweighs a season's contribution.
          AwardRep = 300
          // Player reputation is stored 0..10000, so the target is clamped to the same range.
          MinPlayerReputation = 0
          MaxPlayerReputation = 10000
          // A club's reputation moving by a title-sized amount in one roll is news; smaller drifts are not.
          RisingNewsDelta = 400
          FallingNewsDelta = -400 }

    let validate (config: ReputationConfig) : string list =
        [ if config.SkillRep < 0 then
              yield "WorldEngine.Reputation.SkillRep must be >= 0"
          if config.RepPerRankBeaten < 0 then
              yield "WorldEngine.Reputation.RepPerRankBeaten must be >= 0"
          if
              config.TitleBonusLeague < 0
              || config.TitleBonusDomesticCup < 0
              || config.TitleBonusContinental < 0
              || config.PromotionBonus < 0
              || config.RelegationPenalty < 0
          then
              yield "WorldEngine.Reputation bonuses and penalties must be >= 0"
          if config.MeanReversion < 0.0 || config.MeanReversion > 1.0 then
              yield "WorldEngine.Reputation.MeanReversion must be in [0, 1]"
          if config.LevelAnchor.IsEmpty then
              yield "WorldEngine.Reputation.LevelAnchor must not be empty"
          if
              config.MinClubReputation < 0
              || config.MinClubReputation >= config.MaxClubReputation
          then
              yield "WorldEngine.Reputation club bounds must satisfy 0 <= Min < Max"
          if
              config.LevelAnchor
              |> List.exists (fun a -> a < config.MinClubReputation || a > config.MaxClubReputation)
          then
              yield "WorldEngine.Reputation.LevelAnchor values must lie within the club bounds"
          if config.PlayerRepBlend <= 0.0 || config.PlayerRepBlend > 1.0 then
              yield "WorldEngine.Reputation.PlayerRepBlend must be in (0, 1]"
          if config.AppearanceRep < 0 || config.GoalRep < 0 || config.AwardRep < 0 then
              yield "WorldEngine.Reputation player weights must be >= 0"
          if
              config.MinPlayerReputation < 0
              || config.MinPlayerReputation >= config.MaxPlayerReputation
          then
              yield "WorldEngine.Reputation player bounds must satisfy 0 <= Min < Max"
          if config.MaxPlayerReputation > 10000 then
              yield "WorldEngine.Reputation.MaxPlayerReputation must be <= 10000"
          if config.RisingNewsDelta < 0 then
              yield "WorldEngine.Reputation.RisingNewsDelta must be >= 0"
          if config.FallingNewsDelta > 0 then
              yield "WorldEngine.Reputation.FallingNewsDelta must be <= 0" ]

/// What people remember: a player's spells at clubs (homecomings), and the coach moves a sacking sets off.
[<Struct>]
type PeopleConfig =
    { HomeSpellSeasons: int
      HomeSalaryDiscount: float
      CoachStepUpGap: int
      CoachStepUpFullGap: int
      CoachAmbitionScale: float
      CoachChainDepth: int }

module PeopleConfig =

    let defaults =
        { // Three seasons is long enough that the club is his club, not a stop on the way; a youth spell counts at any length.
          HomeSpellSeasons = 3
          // A returning player takes 15% less than he would ask elsewhere: the club is home, the money is not the point.
          HomeSalaryDiscount = 0.85
          // A coach is only tempted by a club at least this much bigger; below it a move is a sideways step, not a career step.
          CoachStepUpGap = 800
          // A gap this size is a full step up: the chance to move is then only limited by his ambition.
          CoachStepUpFullGap = 2000
          // Pride is the ambition trait on ManagerMind; a coach at this value takes any step up he is offered.
          CoachAmbitionScale = 20.0
          // Three poaches in one chain: a sacking can ripple through three clubs, not through the whole league.
          CoachChainDepth = 3 }

    let validate (config: PeopleConfig) : string list =
        [ if config.HomeSpellSeasons < 1 then
              yield "WorldEngine.People.HomeSpellSeasons must be >= 1"
          if config.HomeSalaryDiscount <= 0.0 || config.HomeSalaryDiscount > 1.0 then
              yield "WorldEngine.People.HomeSalaryDiscount must be in (0, 1]"
          if config.CoachStepUpGap < 0 then
              yield "WorldEngine.People.CoachStepUpGap must be >= 0"
          if config.CoachStepUpFullGap <= 0 then
              yield "WorldEngine.People.CoachStepUpFullGap must be > 0"
          if config.CoachAmbitionScale <= 0.0 then
              yield "WorldEngine.People.CoachAmbitionScale must be > 0"
          if config.CoachChainDepth < 0 then
              yield "WorldEngine.People.CoachChainDepth must be >= 0" ]

/// Rivalries grow from what clubs do to each other and fade when they stop meeting; heat at or above ClasicoHeat is a rivalry.
[<Struct>]
type RivalryConfig =
    { ClasicoHeat: float
      RivalryDecay: float
      HeatFloor: float
      LeagueMeetingHeat: float
      TopPlacesForMeeting: int
      NearPointsGap: int
      LateRoundShare: float
      RacePlaces: int
      RelegationRaceMargin: int
      CupEliminationHeat: float
      CupStoryMaxEntrants: int
      FinalHeat: float
      StarTransferHeat: float
      StarTransferRank: int
      SackedAfterLossHeat: float
      SackedAfterLossDays: int
      RedCardHeat: float
      FillRivalryWeight: float
      RivalryMoodMultiplier: float }

module RivalryConfig =

    let defaults =
        { // A single final (10 heat) already clears the line; a league pair needs repeated top-four meetings to get there.
          ClasicoHeat = 9.0
          // Each season without meetings keeps four fifths of the heat: a pair of occasional meetings fades within a few seasons.
          RivalryDecay = 0.8
          // Below one point of heat nobody remembers the pair; the entry is dropped so the save does not grow with every pair.
          HeatFloor = 1.0
          // Small on purpose: a rivalry comes from repeated top-four meetings across seasons, not from a single league fixture.
          LeagueMeetingHeat = 2.0
          TopPlacesForMeeting = 4
          // Clubs within three points only contest the same places once the table has settled; before this a gap says nothing.
          NearPointsGap = 3
          // The table has settled once a league is past about three eighths of its rounds: round 20 of the top flight's
          // 54. A share rather than a round number, so an 18-club league of 34 rounds is read at the same stage of its
          // season instead of only in its last third.
          LateRoundShare = 0.37
          // A close gap only matters between clubs racing for the same prizes; in mid-table two clubs a few points apart
          // are not rivals, and counting them gave most pairs of a balanced league a rivalry.
          RacePlaces = 6
          // The relegated places and the three just above them are the clubs still fighting the drop late in a season;
          // higher up a club a few points clear has stopped looking down.
          RelegationRaceMargin = 3
          // One defeat ends a cup run, so it weighs more than a league meeting even though it happens once.
          CupEliminationHeat = 5.0
          // Only the quarter-finals and later are a story: an early-round defeat between two strangers across forty clubs'
          // cups was the largest source of heat, and it made rivals of pairs that never met again.
          CupStoryMaxEntrants = 8
          // A final is decided on one day and remembered for years, so it outweighs any run of league meetings.
          FinalHeat = 10.0
          // A star player leaving for the other club is a grievance both sets of fans will name for seasons.
          StarTransferHeat = 4.0
          StarTransferRank = 3
          // A coach fired right after losing to a club is the board blaming that result; it writes the rival into the story.
          SackedAfterLossHeat = 6.0
          SackedAfterLossDays = 7
          // A red card adds a little heat without deciding a rivalry on its own.
          RedCardHeat = 1.0
          // Eight percent of seats: a derby sells out a little more of the ground without changing the normal fill.
          FillRivalryWeight = 0.08
          // Fans of a rivalry feel a defeat to the rival, and a win over him, half as much again.
          RivalryMoodMultiplier = 1.5 }

    let validate (config: RivalryConfig) : string list =
        [ if config.ClasicoHeat <= config.HeatFloor then
              yield "WorldEngine.Rivalry.ClasicoHeat must be above HeatFloor"
          if config.RivalryDecay <= 0.0 || config.RivalryDecay > 1.0 then
              yield "WorldEngine.Rivalry.RivalryDecay must be in (0, 1]"
          if config.HeatFloor < 0.0 then
              yield "WorldEngine.Rivalry.HeatFloor must be >= 0"
          if
              config.LeagueMeetingHeat < 0.0
              || config.CupEliminationHeat < 0.0
              || config.FinalHeat < 0.0
              || config.StarTransferHeat < 0.0
              || config.SackedAfterLossHeat < 0.0
              || config.RedCardHeat < 0.0
          then
              yield "WorldEngine.Rivalry heat values must be >= 0"
          if config.TopPlacesForMeeting < 1 then
              yield "WorldEngine.Rivalry.TopPlacesForMeeting must be >= 1"
          if config.CupStoryMaxEntrants < 2 then
              yield "WorldEngine.Rivalry.CupStoryMaxEntrants must be >= 2 (the final)"
          if config.NearPointsGap < 0 then
              yield "WorldEngine.Rivalry.NearPointsGap must be >= 0"
          if config.LateRoundShare < 0.0 || config.LateRoundShare > 1.0 then
              yield "WorldEngine.Rivalry.LateRoundShare must be in [0, 1]"
          if config.RelegationRaceMargin < 0 then
              yield "WorldEngine.Rivalry.RelegationRaceMargin must be >= 0"
          if config.RacePlaces < config.TopPlacesForMeeting then
              yield "WorldEngine.Rivalry.RacePlaces must be >= TopPlacesForMeeting"
          if config.StarTransferRank < 1 then
              yield "WorldEngine.Rivalry.StarTransferRank must be >= 1"
          if config.SackedAfterLossDays < 0 then
              yield "WorldEngine.Rivalry.SackedAfterLossDays must be >= 0"
          if config.FillRivalryWeight < 0.0 then
              yield "WorldEngine.Rivalry.FillRivalryWeight must be >= 0"
          if config.RivalryMoodMultiplier < 1.0 then
              yield "WorldEngine.Rivalry.RivalryMoodMultiplier must be >= 1" ]

/// How boards judge their clubs: patience moves the sacking line, ambition moves the season objective, and administration
/// is what happens to a club that stays insolvent at a month end.
[<Struct>]
type BoardConfig =
    {
        PatienceSackShift: int
        PatienceMatchesShift: int
        /// Confidence points the user's board gives beyond an AI club's: the difficulty of a career moves it.
        UserLeniency: int
        PatienceMean: float
        PatienceSd: float
        AmbitionFloor: float
        AmbitionSpan: float
        AmbitionSd: float
        AmbitionWinLeagueMin: int
        AmbitionLift: int
        AmbitionLower: int
        PromotionRankMargin: int
        AdministrationPointDeduction: int
        AdministrationCooldownSeasons: int
        AdministrationWageCeiling: float
    }

module BoardConfig =

    let defaults =
        { // A patient board moves the sacking line 10 points lower, a demanding one 10 higher, at the extremes of patience.
          PatienceSackShift = 10
          // The matches a board waits before it can sack moves by 4 either way, so patience changes the timing, not just the line.
          PatienceMatchesShift = 4
          // By default the user is judged by the same lines as every other coach.
          UserLeniency = 0
          // Centred on the middle of the scale: most boards are neither patient nor demanding by default.
          PatienceMean = 50.0
          PatienceSd = 15.0
          // A club of the smallest reputation expects roughly 30 ambition, the largest roughly 70, so the big clubs
          // are the demanding boards without making every giant a fanatic.
          AmbitionFloor = 30.0
          AmbitionSpan = 40.0
          AmbitionSd = 15.0
          // A title is only the objective of a board ambitious enough to want it; below this a rank-one club aims for the top four.
          AmbitionWinLeagueMin = 50
          // At 75 and above a board asks one step more than the table suggests, which is what makes a demanding board different.
          AmbitionLift = 75
          // At 25 and below a board accepts one step less, the counterpart of lift.
          AmbitionLower = 25
          // A promotion objective is set for a club expected to finish within this many places of the promotion line.
          PromotionRankMargin = 2
          // Nine points is the usual sporting penalty for administration: a serious sanction, short of relegation.
          AdministrationPointDeduction = 9
          // Administration is a one-off event, so a club cannot be put back in it at the next month end.
          AdministrationCooldownSeasons = 3
          // Administration caps a club's wage budget at its expected revenue; the 1.2 ceiling lets a player be paid 20%
          // above the market reference before his contract is cut.
          AdministrationWageCeiling = 1.2 }

    let validate (config: BoardConfig) : string list =
        [ if config.PatienceSackShift < 0 then
              yield "WorldEngine.Board.PatienceSackShift must be >= 0"
          if config.PatienceMatchesShift < 0 then
              yield "WorldEngine.Board.PatienceMatchesShift must be >= 0"
          // More than this would put the lines below zero or above the board's own warning, and either breaks the
          // promise that a dismissal is announced.
          if config.UserLeniency < -10 || config.UserLeniency > 10 then
              yield "WorldEngine.Board.UserLeniency must be in [-10, 10]"
          if config.PatienceMean < 0.0 || config.PatienceMean > 100.0 then
              yield "WorldEngine.Board.PatienceMean must be in [0, 100]"
          if config.PatienceSd < 0.0 || config.AmbitionSd < 0.0 then
              yield "WorldEngine.Board generation spreads must be >= 0"
          if config.AmbitionFloor < 0.0 || config.AmbitionFloor + config.AmbitionSpan > 100.0 then
              yield "WorldEngine.Board ambition range must stay within [0, 100]"
          if config.AmbitionWinLeagueMin < 0 || config.AmbitionWinLeagueMin > 100 then
              yield "WorldEngine.Board.AmbitionWinLeagueMin must be in [0, 100]"
          if
              config.AmbitionLower < 0
              || config.AmbitionLift > 100
              || config.AmbitionLower >= config.AmbitionLift
          then
              yield "WorldEngine.Board ambition bands must satisfy 0 <= Lower < Lift <= 100"
          if config.PromotionRankMargin < 0 then
              yield "WorldEngine.Board.PromotionRankMargin must be >= 0"
          if config.AdministrationPointDeduction < 0 then
              yield "WorldEngine.Board.AdministrationPointDeduction must be >= 0"
          if config.AdministrationCooldownSeasons < 0 then
              yield "WorldEngine.Board.AdministrationCooldownSeasons must be >= 0"
          if config.AdministrationWageCeiling < 1.0 then
              yield "WorldEngine.Board.AdministrationWageCeiling must be >= 1" ]

/// What the manager's own acts leave in the people who lived them, and what that is worth to them later. Weights are
/// points of trust on a -100..100 scale at the moment of the act; they fade with the half lives below.
type ManagerMemoryConfig =
    {
        PromiseKept: int
        PromiseBroken: int
        GaveDebut: int
        RenewedInDoubt: int
        SoldAgainstWill: int
        LetGoForFree: int
        ReleasedYoung: int
        RefusedLeave: int
        GrantedLeave: int
        TrophyTogether: int
        PromotionTogether: int
        LeftOut: int
        BlockedMove: int
        AllowedMove: int
        GoodFarewell: int
        DeniedFarewell: int
        StoodByHim: int
        TurnedOnHim: int
        HelpedSettle: int
        SecondChance: int
        FirstCallUp: int
        MissedTournament: int
        /// Years until a good memory is worth half.
        GoodHalfLifeYears: float
        /// Years until a bad memory is worth half; longer than the good one, since an offence outlives a favour.
        BadHalfLifeYears: float
        /// Memories kept per person; the faintest goes first.
        MaxPerPerson: int
        /// A memory worth less than this many points is forgotten at the season roll.
        FadedBelow: float
        /// Trust this far from zero, either way, is a strong feeling: it makes the news and is spoken of.
        StrongTrust: int
        /// What full trust adds to a player's wish to join, in the units of the move's appeal; full distrust takes as much.
        AppealAtFullTrust: float
        /// A new promise is worth nothing to a player whose trust is this far below zero, and gains in the same measure above.
        PromiseTrustSpan: int
        /// The most a promise can be worth to someone who trusts the manager, as a multiple of its plain value.
        PromiseWorthMax: float
        /// Share by which full trust enlarges the lifts the manager gives and shrinks the blows, and distrust the reverse.
        MoraleSwing: float
        /// Share of the wage full trust takes off a renewal, and full distrust adds to it.
        RenewWageSwing: float
        /// Under this trust he will not renew at any wage.
        RefuseRenewBelow: int
        /// Matches a player needs in his spell to remember a trophy or a promotion as his own.
        TogetherAppearances: int
        /// Matches a player needs in his spell for the way he left to matter to him.
        PartingAppearances: int
        /// Consecutive weeks out of the side, as a regular, that he will remember.
        LeftOutWeeks: int
        /// Days before a match on which the press asks the other side about the manager.
        FacesPreviewDays: int
    }

module ManagerMemoryConfig =

    let defaults =
        { // Keeping your word is expected, so it earns half of what breaking it costs.
          PromiseKept = 15
          PromiseBroken = -30
          // The first match is remembered for a whole career.
          GaveDebut = 20
          RenewedInDoubt = 15
          SoldAgainstWill = -30
          // Close to a sale against his will: nobody even wanted a fee for him.
          LetGoForFree = -28
          // The worst of all: he was a boy and this was home.
          ReleasedYoung = -35
          RefusedLeave = -18
          GrantedLeave = 12
          TrophyTogether = 18
          PromotionTogether = 14
          LeftOut = -15
          BlockedMove = -22
          AllowedMove = 15
          GoodFarewell = 28
          DeniedFarewell = -28
          StoodByHim = 16
          TurnedOnHim = -24
          HelpedSettle = 16
          // He was out of football and the manager opened the door.
          SecondChance = 28
          // The shirt every boy dreams of: nobody forgets who gave it to him, or who kept him from a tournament.
          FirstCallUp = 26
          MissedTournament = -26
          // Two seasons on, a favour is worth half; five seasons on, an offence is.
          GoodHalfLifeYears = 2.5
          BadHalfLifeYears = 5.0
          // Eight entries cover a decade together and bound the save.
          MaxPerPerson = 8
          FadedBelow = 4.0
          // One betrayal, or a debut and a trophy together, is a strong feeling.
          StrongTrust = 25
          // A full point equals 1500 of club reputation, about the step from mid table to a top club.
          AppealAtFullTrust = 1.0
          // Two broken promises and the next one is just words.
          PromiseTrustSpan = 50
          PromiseWorthMax = 1.5
          MoraleSwing = 0.5
          // Thirty per cent: noticeable in a negotiation, never the whole of it.
          RenewWageSwing = 0.3
          RefuseRenewBelow = -50
          // About a quarter of a season is enough to feel part of it.
          TogetherAppearances = 10
          // Most of a season: less than that and he was passing through.
          PartingAppearances = 25
          // Two months out of the side as a regular is a judgement, not rotation.
          LeftOutWeeks = 8
          // Early enough to plan for him, and clear of the day before, which belongs to the matchday preview.
          FacesPreviewDays = 2 }

    let validate (config: ManagerMemoryConfig) : string list =
        let good =
            [ "PromiseKept", config.PromiseKept
              "GaveDebut", config.GaveDebut
              "RenewedInDoubt", config.RenewedInDoubt
              "GrantedLeave", config.GrantedLeave
              "TrophyTogether", config.TrophyTogether
              "PromotionTogether", config.PromotionTogether
              "AllowedMove", config.AllowedMove
              "GoodFarewell", config.GoodFarewell
              "StoodByHim", config.StoodByHim
              "HelpedSettle", config.HelpedSettle
              "SecondChance", config.SecondChance
              "FirstCallUp", config.FirstCallUp ]

        let bad =
            [ "PromiseBroken", config.PromiseBroken
              "SoldAgainstWill", config.SoldAgainstWill
              "LetGoForFree", config.LetGoForFree
              "ReleasedYoung", config.ReleasedYoung
              "RefusedLeave", config.RefusedLeave
              "LeftOut", config.LeftOut
              "BlockedMove", config.BlockedMove
              "MissedTournament", config.MissedTournament
              "DeniedFarewell", config.DeniedFarewell
              "TurnedOnHim", config.TurnedOnHim ]

        [ for name, weight in good do
              if weight <= 0 || weight > 100 then
                  yield $"WorldEngine.Memory.{name} must be in [1, 100]"
          for name, weight in bad do
              if weight >= 0 || weight < -100 then
                  yield $"WorldEngine.Memory.{name} must be in [-100, -1]"
          if config.GoodHalfLifeYears <= 0.0 then
              yield "WorldEngine.Memory.GoodHalfLifeYears must be > 0"
          if config.BadHalfLifeYears < config.GoodHalfLifeYears then
              yield "WorldEngine.Memory.BadHalfLifeYears must be >= GoodHalfLifeYears"
          if config.MaxPerPerson < 1 then
              yield "WorldEngine.Memory.MaxPerPerson must be >= 1"
          if config.FadedBelow <= 0.0 then
              yield "WorldEngine.Memory.FadedBelow must be > 0"
          if config.StrongTrust < 1 || config.StrongTrust > 100 then
              yield "WorldEngine.Memory.StrongTrust must be in [1, 100]"
          if config.AppealAtFullTrust < 0.0 then
              yield "WorldEngine.Memory.AppealAtFullTrust must be >= 0"
          if config.PromiseTrustSpan < 1 then
              yield "WorldEngine.Memory.PromiseTrustSpan must be >= 1"
          if config.PromiseWorthMax < 1.0 then
              yield "WorldEngine.Memory.PromiseWorthMax must be >= 1"
          if config.MoraleSwing < 0.0 || config.MoraleSwing > 1.0 then
              yield "WorldEngine.Memory.MoraleSwing must be in [0, 1]"
          if config.RenewWageSwing < 0.0 || config.RenewWageSwing >= 1.0 then
              yield "WorldEngine.Memory.RenewWageSwing must be in [0, 1)"
          if config.RefuseRenewBelow >= 0 || config.RefuseRenewBelow < -100 then
              yield "WorldEngine.Memory.RefuseRenewBelow must be in [-100, -1]"
          if config.TogetherAppearances < 1 then
              yield "WorldEngine.Memory.TogetherAppearances must be >= 1"
          if config.PartingAppearances < 1 then
              yield "WorldEngine.Memory.PartingAppearances must be >= 1"
          if config.LeftOutWeeks < 1 then
              yield "WorldEngine.Memory.LeftOutWeeks must be >= 1"
          if config.FacesPreviewDays < 1 then
              yield "WorldEngine.Memory.FacesPreviewDays must be >= 1" ]

/// The user's manager as a character: how he grows, what earns him a name and what that name changes, his standing from
/// country to country and the goals his career proposes.
type ManagerCharacterConfig =
    {
        /// Points that take each ability from its first level to its second. The chances to learn differ: the dressing
        /// room asks him something every month, and a far bigger club is beaten once a year.
        ReadingPoints: int
        YouthPoints: int
        PeoplePoints: int
        RecruitmentPoints: int
        NegotiationPoints: int
        /// What each further level costs over the one before it, as a share of the first.
        AbilityPointsStep: float
        AbilityMaxLevel: int
        /// Share of the doubt in the report on the next rival that each level of reading the game removes.
        ReadingPerLevel: float
        /// Share by which each level of youth development speeds up the training of his young players.
        YouthGrowthPerLevel: float
        /// Oldest age that counts as young, for the training above and for the players his fame with youngsters draws.
        YoungAge: int
        /// Share of a morale loss he causes that each level of man management takes away.
        ShieldPerLevel: float
        /// What each level of man management adds to the chance that a quarrel he settles stays settled.
        PeacePerLevel: float
        /// Share of the doubt about a player that each level of recruitment removes.
        RecruitmentPerLevel: float
        /// Share each level of negotiation takes off the wages his players ask and the prices clubs ask him.
        NegotiationPerLevel: float
        /// Skill a player he signed has to gain at the club to prove him right about the signing.
        SigningGrowth: int
        /// A sale at this multiple of the player's value or more was well sold.
        SoldWellRatio: float
        /// A purchase at this multiple of the player's value or less was well bought.
        BoughtWellRatio: float
        /// Years his acts are kept as evidence.
        DeedYears: int

        /// Years back a trait looks for the behaviour that earns it.
        TraitYears: int
        /// Once earned, a trait stays while at least this share of what earned it is still true.
        TraitKeepShare: float
        /// Debuts given to players of his own academy.
        YoungsterDebuts: int
        /// Promises kept, or broken, that make his word known.
        WordPromises: int
        /// Broken promises, for each one kept, that are too many for a man of his word.
        WordBrokenShare: float
        /// Wins over clubs far bigger than his.
        GiantWins: int
        /// Fees paid in the last two seasons, as a multiple of the club's yearly wage budget.
        SpenderWageBudgets: float
        /// Days from the first of July in which a big spender is not yet judged on the new season.
        SpenderSummerDays: int
        /// Clubs taken near the bottom and kept up.
        Rescues: int
        /// Places from the bottom that count as near it.
        RescuePlaces: int
        /// Years back a rescue still counts; longer than other traits, since a manager does one at a time.
        RescueYears: int
        LoyalYears: int
        /// Clubs taken inside WandererYears.
        WandererClubs: int
        WandererYears: int
        /// Matches with a recorded shape before he can be known for one, or for many.
        ShapeMatches: int
        /// Share of those matches in one shape that makes him the man of one idea.
        OneIdeaShare: float
        /// Share of matches a shape needs to count as one he really uses.
        ShapeUsedShare: float
        /// Shapes really used that make him the one who reinvents himself.
        ReinventorShapes: int
        /// Trophies inside WinnerYears.
        WinnerTrophies: int
        WinnerYears: int
        /// What each trait changes: at least one help and one cost for every trait.
        TraitEffects: TraitEffect list
        /// The furthest the traits of one manager can push a channel together, either way.
        TraitEffectMax: float

        /// Highest standing a manager can reach.
        ReputationMax: int
        /// Share of what a season's results are worth that is heard in every country; the rest stays where he won it.
        FameAbroadShare: float

        /// Goals the career keeps open at a time.
        OpenGoals: int
        /// Debuts a goal about the academy asks for.
        GoalDebuts: int
        /// How far behind a rival coach the user has to be for beating him to be a goal.
        GoalRivalDeficit: int
        /// Years a goal waits to be reached before another takes its place.
        GoalYears: int
        /// Places in the top division from which the title is close enough to be a goal.
        GoalTitleReach: int
        /// Goals reached that are remembered when proposing new ones, so the same kind does not come twice in a row.
        GoalVariety: int
    }

module ManagerCharacterConfig =

    let private effect who channel value =
        { Trait = who
          Channel = channel
          Value = value }

    let defaults =
        { // A manager who lives off one of them gains about a level a season at first, whichever it is.
          ReadingPoints = 1
          YouthPoints = 4
          PeoplePoints = 6
          RecruitmentPoints = 2
          NegotiationPoints = 2
          // The first seasons show growth and the last levels are a career's work.
          AbilityPointsStep = 0.5
          AbilityMaxLevel = 10
          // At the top level the report keeps about a quarter of its doubt: very good, never certain.
          ReadingPerLevel = 0.08
          // The best youth manager adds about a quarter to a youngster's growth, less than a good academy does.
          YouthGrowthPerLevel = 0.03
          YoungAge = 21
          // The same size the attribute it replaces gave to a point of people management.
          ShieldPerLevel = 0.05
          PeacePerLevel = 0.03
          // At the top level half the doubt is left; the rest is what nobody can know about a young player.
          RecruitmentPerLevel = 0.055
          // Nine per cent at the top level is a good signing's wage over a season, not a free squad.
          NegotiationPerLevel = 0.01
          // More than a year of ordinary growth for a player already signed as a professional.
          SigningGrowth = 12
          SoldWellRatio = 1.15
          BoughtWellRatio = 0.95
          // Longer than any trait looks back.
          DeedYears = 6

          TraitYears = 3
          // Without the margin a trait would come and go with every match at the edge.
          TraitKeepShare = 0.6
          // More than five a season for three seasons; a club that only fills its bench from the academy gives three or four.
          YoungsterDebuts = 16
          WordPromises = 4
          WordBrokenShare = 0.34
          // A club beats one far bigger about once a year; this is twice that.
          GiantWins = 5
          // Fewer than one club in thirty spends this much of its wage budget on fees in two seasons.
          SpenderWageBudgets = 0.2
          // To the end of September, when the summer window has closed.
          SpenderSummerDays = 92
          Rescues = 2
          RescuePlaces = 5
          RescueYears = 8
          LoyalYears = 5
          WandererClubs = 3
          WandererYears = 5
          // More than a season, so nobody is known for the shape he happened to start with.
          ShapeMatches = 70
          OneIdeaShare = 0.9
          ShapeUsedShare = 0.15
          ReinventorShapes = 3
          WinnerTrophies = 3
          WinnerYears = 5
          TraitEffects =
            [ // Youngsters and their families go where they will play; big clubs want finished players on the pitch.
              effect ManagerTrait.TrustsYoungsters TraitChannel.YoungSigningAppeal 0.25
              effect ManagerTrait.TrustsYoungsters TraitChannel.AcademyMatters 1.0
              effect ManagerTrait.TrustsYoungsters TraitChannel.GiantOffers -0.3
              // Players take less from a man who delivers; a board knows whose side he will take.
              effect ManagerTrait.KeepsHisWord TraitChannel.RenewalWage -0.06
              effect ManagerTrait.KeepsHisWord TraitChannel.PromiseWorth 0.3
              effect ManagerTrait.KeepsHisWord TraitChannel.BoardImpatience 0.15
              // Nobody believes him cheaply, and a board that needs hard decisions looks for exactly that.
              effect ManagerTrait.BreaksHisWord TraitChannel.RenewalWage 0.1
              effect ManagerTrait.BreaksHisWord TraitChannel.PromiseWorth -0.5
              effect ManagerTrait.BreaksHisWord TraitChannel.Grievances 0.5
              effect ManagerTrait.BreaksHisWord TraitChannel.CrisisOffers 0.4
              // A giant prefers him on its own bench; his supporters now expect it every week.
              effect ManagerTrait.GiantKiller TraitChannel.GiantOffers 0.6
              effect ManagerTrait.GiantKiller TraitChannel.FansImpatience 0.15
              // Players see a club that invests; sellers see the money coming.
              effect ManagerTrait.BigSpender TraitChannel.SigningAppeal 0.15
              effect ManagerTrait.BigSpender TraitChannel.SellerPrice 0.1
              // The man for a fire is not the man for a title.
              effect ManagerTrait.Firefighter TraitChannel.CrisisOffers 1.0
              effect ManagerTrait.Firefighter TraitChannel.GiantOffers -0.4
              // His people wait for him, and other clubs stop asking.
              effect ManagerTrait.Loyal TraitChannel.FansImpatience -0.3
              effect ManagerTrait.Loyal TraitChannel.OffersAbroad -0.5
              effect ManagerTrait.Loyal TraitChannel.GiantOffers -0.2
              // He is at home anywhere, and players price in that he may leave.
              effect ManagerTrait.Wanderer TraitChannel.OffersAbroad 1.0
              effect ManagerTrait.Wanderer TraitChannel.RenewalWage 0.06
              // A board knows what it hired; so does the next rival.
              effect ManagerTrait.OneIdea TraitChannel.BoardImpatience -0.2
              effect ManagerTrait.OneIdea TraitChannel.RivalPlans 0.2
              // Nobody knows how he will play, his own supporters included.
              effect ManagerTrait.Reinventor TraitChannel.RivalPlans -0.2
              effect ManagerTrait.Reinventor TraitChannel.FansImpatience 0.15
              // Big clubs and players follow trophies; so do expectations.
              effect ManagerTrait.Winner TraitChannel.GiantOffers 1.0
              effect ManagerTrait.Winner TraitChannel.SigningAppeal 0.15
              effect ManagerTrait.Winner TraitChannel.BoardImpatience 0.2 ]
          TraitEffectMax = 1.5

          // Ten thousand is the top of the club reputation scale, shared by managers.
          ReputationMax = 10000
          // A good season is news abroad, but a board in another country has not seen him work.
          FameAbroadShare = 0.4

          OpenGoals = 3
          GoalDebuts = 5
          GoalRivalDeficit = 2
          // Long enough for a club to be rebuilt, short enough that a list never fills with what will not happen.
          GoalYears = 5
          GoalTitleReach = 4
          GoalVariety = 3 }

    let validate (config: ManagerCharacterConfig) : string list =
        let steps = float (config.AbilityMaxLevel - 1)

        let effects who =
            config.TraitEffects |> List.filter (fun e -> e.Trait = who)

        let traits =
            [ ManagerTrait.TrustsYoungsters
              ManagerTrait.KeepsHisWord
              ManagerTrait.BreaksHisWord
              ManagerTrait.GiantKiller
              ManagerTrait.BigSpender
              ManagerTrait.Firefighter
              ManagerTrait.Loyal
              ManagerTrait.Wanderer
              ManagerTrait.OneIdea
              ManagerTrait.Reinventor
              ManagerTrait.Winner ]

        [ for name, value in
              [ "ReadingPoints", config.ReadingPoints
                "YouthPoints", config.YouthPoints
                "PeoplePoints", config.PeoplePoints
                "RecruitmentPoints", config.RecruitmentPoints
                "NegotiationPoints", config.NegotiationPoints ] do
              if value < 1 then
                  yield $"WorldEngine.Character.{name} must be positive"
          if config.AbilityPointsStep < 0.0 then
              yield "WorldEngine.Character.AbilityPointsStep must not be negative"
          if config.AbilityMaxLevel < 2 then
              yield "WorldEngine.Character.AbilityMaxLevel must be >= 2"
          // An effect that reaches the whole figure would remove the doubt, the loss or the price altogether.
          for name, value in
              [ "ReadingPerLevel", config.ReadingPerLevel
                "ShieldPerLevel", config.ShieldPerLevel
                "PeacePerLevel", config.PeacePerLevel
                "RecruitmentPerLevel", config.RecruitmentPerLevel
                "NegotiationPerLevel", config.NegotiationPerLevel
                "YouthGrowthPerLevel", config.YouthGrowthPerLevel ] do
              if value <= 0.0 || value * steps >= 1.0 then
                  yield $"WorldEngine.Character.{name} must be positive and stay below 1 at the top level"
          for name, value in
              [ "YoungAge", config.YoungAge
                "SigningGrowth", config.SigningGrowth
                "DeedYears", config.DeedYears
                "TraitYears", config.TraitYears
                "YoungsterDebuts", config.YoungsterDebuts
                "WordPromises", config.WordPromises
                "GiantWins", config.GiantWins
                "Rescues", config.Rescues
                "RescuePlaces", config.RescuePlaces
                "RescueYears", config.RescueYears
                "LoyalYears", config.LoyalYears
                "WandererClubs", config.WandererClubs
                "WandererYears", config.WandererYears
                "ShapeMatches", config.ShapeMatches
                "ReinventorShapes", config.ReinventorShapes
                "WinnerTrophies", config.WinnerTrophies
                "WinnerYears", config.WinnerYears
                "ReputationMax", config.ReputationMax
                "OpenGoals", config.OpenGoals
                "GoalDebuts", config.GoalDebuts
                "GoalRivalDeficit", config.GoalRivalDeficit
                "GoalYears", config.GoalYears
                "GoalTitleReach", config.GoalTitleReach ] do
              if value < 1 then
                  yield $"WorldEngine.Character.{name} must be >= 1"
          if config.GoalVariety < 0 then
              yield "WorldEngine.Character.GoalVariety must be >= 0"
          if config.DeedYears < config.TraitYears then
              yield "WorldEngine.Character.DeedYears must be >= TraitYears"
          if config.BoughtWellRatio <= 0.0 || config.SoldWellRatio <= config.BoughtWellRatio then
              yield "WorldEngine.Character must satisfy 0 < BoughtWellRatio < SoldWellRatio"
          if config.SpenderWageBudgets <= 0.0 then
              yield "WorldEngine.Character.SpenderWageBudgets must be > 0"
          if config.SpenderSummerDays < 0 then
              yield "WorldEngine.Character.SpenderSummerDays must be >= 0"
          for name, value in
              [ "TraitKeepShare", config.TraitKeepShare
                "WordBrokenShare", config.WordBrokenShare
                "OneIdeaShare", config.OneIdeaShare
                "ShapeUsedShare", config.ShapeUsedShare
                "FameAbroadShare", config.FameAbroadShare ] do
              if value <= 0.0 || value > 1.0 then
                  yield $"WorldEngine.Character.{name} must be in (0, 1]"
          if float config.ReinventorShapes * config.ShapeUsedShare > 1.0 then
              yield "WorldEngine.Character asks for more shapes than ShapeUsedShare leaves room for"
          if config.TraitEffectMax <= 0.0 then
              yield "WorldEngine.Character.TraitEffectMax must be > 0"
          for who in traits do
              if not (effects who |> List.exists TraitEffect.helps) then
                  yield $"WorldEngine.Character.TraitEffects: {who} helps nowhere"

              if effects who |> List.forall TraitEffect.helps then
                  yield $"WorldEngine.Character.TraitEffects: {who} costs nothing"
          if config.TraitEffects |> List.exists (fun e -> e.Value = 0.0 || abs e.Value > 1.0) then
              yield "WorldEngine.Character.TraitEffects must each be in [-1, 1] and not 0" ]

/// Tuning for the decisions the world puts to the user: when they arise, what each one asks, and what an answer costs.
/// Morale losses are shielded by the manager's people management, so one number here is never the whole story.
type WorldSituationConfig =
    {
        /// Days an unanswered situation stays open before its default applies.
        ExpiryDays: int
        /// Days a resolved situation stays in the save; older ones are dropped with their messages' context.
        KeptDays: int
        /// Skill gained since the player joined the club before he asks for more money.
        WageSkillRise: int
        /// A wage below this share of his market salary for his skill is a grievance.
        WageSalaryShare: float
        WageRaiseMorale: int
        WagePromiseMorale: int
        WageRefuseMorale: int
        /// Morale lost when a promise is broken because the contract was not renewed.
        StallMorale: int
        /// A player under this morale asks for leave.
        LeaveMoraleBelow: int
        LeaveDays: int
        LeaveRecoveryMorale: int
        LeaveRefuseMorale: int
        /// The senior players who feel a refused leave, by age.
        SeniorTeamMorale: int
        SeniorTeamCount: int
        /// A tip concerns a fixture this many days ahead.
        TipWindowDays: int
        /// A coach who took over this recently is the one the press wants to talk about.
        TipCoachRecentDays: int
        TipLeakChance: float
        TipLeakFansMood: int
        /// The board offers money only to a manager it is confident in.
        BoardConfidenceMin: int
        /// Share of the club's expected annual revenue the board adds to the transfer budget.
        BoardBudgetShare: float
        /// Age at which a prospect's future has to be decided.
        YouthPleaAge: int
        /// Days before that birthday from which the question can come up.
        YouthPleaWindowDays: int
        /// Morale a player gains from being promoted, when the user gives him the chance.
        PromoteMorale: int
        /// How much more than an ordinary matter an urgent one weighs when several could be raised: a chance that passes
        /// within days, or a trouble that will not wait.
        UrgentWeight: float
        /// The same for a matter tied to this part of the season.
        TimelyWeight: float
        /// Days between one situation and the next, so the inbox never becomes a queue of decisions.
        DaysBetween: int
        /// Days before the same kind of situation can be raised again.
        KindRestDays: int
        /// The same for what some player always has reason to ask: minutes, or days at home.
        EverydayRestDays: int
        /// Days after which a kind weighs in full again; until then it weighs less than kinds not seen lately.
        KindFullDays: int
        /// Days after which a person weighs in full again.
        PersonFullDays: int
        /// Weeks out of the side after which a regular asks for minutes.
        BenchWeeksAsk: int
        /// Days the manager has to keep a promise of minutes.
        PlayingTimeDays: int
        /// Matches that keep a promise of minutes.
        PlayingTimeMatches: int
        /// Places from the top of the squad a bigger club looks at.
        StarRank: int
        /// A star at or over this morale does not listen to other clubs.
        StarSettledMorale: int
        /// Fans' mood when a star is let go.
        StarMoveFans: int
        /// Morale lift of being promised a move next summer.
        MovePromiseMorale: int
        /// Morale lost by a star who is refused a move.
        MoveBlockedMorale: int
        /// Days until a blocked star has either got over it or asked to leave.
        MoveReviewDays: int
        /// Morale from which a blocked star has got over it.
        MoveOverMorale: int
        /// Days into the summer window at which a promised move is called in.
        MoveCalledDays: int
        /// The hothead of a quarrel is a regular under this morale.
        FeudMoraleBelow: int
        /// Aggression from which a player starts a quarrel.
        FeudAggression: int
        /// Morale lift of the one the manager backs.
        FeudBackedMorale: int
        /// Morale lost by the one the manager turned against.
        FeudLoserMorale: int
        /// Morale each side gains when the peace holds.
        PeaceMorale: int
        /// Morale each side loses when the peace breaks.
        PeaceBrokenMorale: int
        /// Chance that a peace holds with an ordinary manager and nobody to lead the group.
        PeaceChance: float
        /// What each point of the manager's people management or of the best leader over 10 adds to that chance.
        PeacePerPoint: float
        /// Days until a peace is known to have held.
        FeudReviewDays: int
        /// Age from which a veteran asks how it ends.
        IdolAge: int
        /// Matches at the club that make a veteran an idol.
        IdolAppearances: int
        /// Matches a farewell season owes him.
        FarewellMatches: int
        /// Morale of a veteran who is told how it ends, and of keeping that word.
        FarewellMorale: int
        /// Fans' mood when an idol gets his farewell.
        FarewellFans: int
        /// Fans' mood when an idol is turned down.
        DenyFarewellFans: int
        /// A foreigner in his first year under this morale does not settle.
        HomesickMorale: int
        /// Days after signing during which a foreigner may struggle to settle.
        SettleDays: int
        /// Weeks of his wage that a house, a school and lessons cost.
        SettleCostWeeks: int
        /// Chance that a player whose family was brought over settles.
        SettlePaidChance: float
        /// Chance that a player given time at home settles.
        SettleTimeChance: float
        /// Days until it is known whether he has settled.
        SettleReviewDays: int
        /// Matches a player given time at home misses.
        TimeAtHomeMatches: int
        /// Morale of a foreigner who settles.
        SettledMorale: int
        /// Morale of a foreigner who does not.
        UnsettledMorale: int
        /// Age from which a player can be a mentor.
        MentorAge: int
        /// Leadership a mentor needs.
        MentorLeadership: int
        /// Oldest age at which a prospect takes a mentor.
        MentorProspectAge: int
        /// Days a mentorship runs before it shows.
        MentorDays: int
        /// Points of composure and concentration a mentor adds to a prospect.
        MentorGain: int
        /// Points a paid specialist adds instead.
        CoachGain: int
        /// Weeks of the veteran's wage a specialist costs.
        CoachCostWeeks: int
        /// Morale of a veteran whose offer is declined.
        SnubbedVeteranMorale: int
        /// Matches without a win after which the supporters speak.
        SupportersRun: int
        /// Fans' mood when they are heard, or proved wrong.
        SupportersHeardFans: int
        /// Fans' mood when they are ignored, or proved right.
        SupportersIgnoredFans: int
        /// Days until the supporters judge the answer.
        SupportersDays: int
        /// Morale of a regular dropped because the stand asked.
        DroppedMorale: int
        /// Morale of a player the manager defends in public.
        StoodByMorale: int
        /// Morale of a player the supporters asked for and the manager did not play.
        OverlookedMorale: int
        /// Months of wages in cash under which the board asks for a sale.
        BoardSaleMonths: float
        /// Days the board gives to balance the books.
        BoardSaleDays: int
        /// Confidence spent on asking the board for time.
        BoardTimeConfidence: int
        /// Confidence lost by refusing the board.
        BoardRefusedConfidence: int
        /// Confidence gained when the books balance on time.
        BoardSoldConfidence: int
        /// Confidence lost when they do not.
        BoardFailedConfidence: int
        /// Days before a derby in which the rival coach talks.
        RivalTalkDays: int
        /// Rivalry heat from which a rival's coach bothers to talk: some history between the clubs, short of a derby.
        RivalTalkHeat: float
        /// Fans' mood after answering back and winning.
        TalkWinFans: int
        /// Fans' mood after answering back and losing.
        TalkLossFans: int
        /// Morale the squad gains when the manager answers, and again when he is right.
        TalkMorale: int
        /// Morale the squad loses when he was wrong.
        TalkLossMorale: int
        /// Fans' mood when the rival goes unanswered.
        QuietFans: int
        /// Fans' mood when the rival is praised.
        PraiseFans: int
        /// Fans' mood recovered after a defeat nobody had promised to avoid.
        PraiseLossFans: int
        /// Share of the squad's median skill a former player needs to be worth a trial.
        TrialSkillShare: float
        /// Share of his market wage a player on trial takes.
        TrialSalaryShare: float
        /// Days a player on trial has.
        TrialDays: int
        /// Matches that make a trial a real chance.
        TrialMatches: int
        /// Morale moved by a trial that was one, or was not.
        TrialMorale: int
        /// Matches at the club behind a retired player who asks for a job.
        StaffAppearances: int
        /// Fans' mood when a retired favourite is turned away.
        DeclineStaffFans: int
        /// Trust at or under which a key player is against the manager.
        SplitTrust: int
        /// Key players against the manager that split a dressing room.
        SplitVoices: int
        /// Places from the top of the squad that count as key players.
        SplitRank: int
        /// Morale of the group when it comes back together.
        SplitHealedMorale: int
        /// Morale of the group when it does not.
        SplitBrokenMorale: int
        /// Days until it is known.
        SplitReviewDays: int
        /// Month of a contract's last season from which the board talks to the manager about staying.
        ContractTalksMonth: int
        /// Seasons a manager's renewal adds.
        ContractTalksYears: int
        /// Days before a national squad gathers on which a club asks for its tired player.
        RestAskDays: int
        /// Condition under which a club asks for him to be spared.
        RestCondition: int
        /// Best players of a country whose clubs would ask.
        RestStars: int
        /// Age up to which the country gets excited about a youngster.
        CountryWantsAge: int
        /// Places from the top of the nationality, in list sizes, from which a player can hope for a call.
        CallUpReach: int
    }

module WorldSituationConfig =

    let defaults =
        { // Two weeks to answer is the usual length of a lull; the decision stops mattering after that.
          ExpiryDays = 14
          // A season of history keeps the save small and still shows what the user decided last year.
          KeptDays = 365
          // Eight points of growth means a player has outgrown the deal he signed, not just had a good month.
          WageSkillRise = 8
          // Below four fifths of his market value the grievance is real; above it the wage is fair.
          WageSalaryShare = 0.8
          WageRaiseMorale = 6
          WagePromiseMorale = 3
          WageRefuseMorale = -8
          StallMorale = -5
          // Forty is the morale a player falls to after a run of bad weeks.
          LeaveMoraleBelow = 40
          // A week is the usual family leave.
          LeaveDays = 7
          LeaveRecoveryMorale = 8
          LeaveRefuseMorale = -6
          SeniorTeamMorale = -2
          // The three oldest teammates feel a refused leave; more would make it a team crisis rather than a single case.
          SeniorTeamCount = 3
          // Two weeks ahead is when a journalist's tip still matters for the fixture.
          TipWindowDays = 14
          // A month after a new coach arrives he is still news.
          TipCoachRecentDays = 30
          // A leak is possible but not the norm; the tip is worth more than the risk.
          TipLeakChance = 0.3
          TipLeakFansMood = -3
          // Seventy is the board's level of confidence in a manager it wants to back with money.
          BoardConfidenceMin = 70
          // A fifth of expected revenue is a real boost to the budget without breaking the club's finances.
          BoardBudgetShare = 0.2
          // Eighteen is the age a prospect can sign his first professional contract.
          YouthPleaAge = 18
          // A week is enough notice; from his birthday on the question stays open until it is answered.
          YouthPleaWindowDays = 7
          PromoteMorale = 5
          UrgentWeight = 3.0
          TimelyWeight = 2.0
          // One a week at most. The rest each kind takes is what paces them: about eighteen a season.
          DaysBetween = 7
          // Four months apart, the same kind comes back at most twice more in a season.
          KindRestDays = 120
          // With the ordinary rest these two were a quarter of all decisions and came back twice a season.
          EverydayRestDays = 240
          // Most of a year, so what happened last season gives way to what did not.
          KindFullDays = 330
          // Eight months: the same name does not carry two stories in one season when another has one to tell.
          PersonFullDays = 240
          // Two matches in a row are no longer rotation.
          BenchWeeksAsk = 2
          // A month holds four or five matches.
          PlayingTimeDays = 30
          // Two in a month is a real place in the squad, not a gesture.
          PlayingTimeMatches = 2
          // The three best are the ones a bigger club would start.
          StarRank = 3
          // Only a star in a very good mood says no to a bigger club; a side that does well sits in the high seventies.
          StarSettledMorale = 80
          // As much as a bad defeat.
          StarMoveFans = -6
          // He has a date; worth nearly a raise.
          MovePromiseMorale = 5
          // The hardest no a player hears.
          MoveBlockedMorale = -10
          // Six weeks of results decide whether he forgets.
          MoveReviewDays = 45
          // The middle of the scale.
          MoveOverMorale = 50
          // Two weeks in, the bigger clubs know whom they want.
          MoveCalledDays = 14
          // A settled player shrugs a bad tackle off.
          FeudMoraleBelow = 55
          // The top third of the 1..20 scale.
          FeudAggression = 13
          // He was told he was right in front of the group.
          FeudBackedMorale = 6
          // Losing face costs more than winning the argument gives.
          FeudLoserMorale = -9
          // Smaller than being backed: nobody won.
          PeaceMorale = 4
          // Both lose, and the manager with them.
          PeaceBrokenMorale = -7
          // Slightly worse than even: sitting them down is the gamble, not the safe answer.
          PeaceChance = 0.45
          // Two men at 16 take it to about eight in ten.
          PeacePerPoint = 0.03
          // Five weeks of training together.
          FeudReviewDays = 35
          // The age at which clubs stop renewing by habit.
          IdolAge = 33
          // About three seasons as a regular.
          IdolAppearances = 100
          // One a month until the end.
          FarewellMatches = 4
          // The best news he can still get.
          FarewellMorale = 10
          // A full ground on the last day.
          FarewellFans = 5
          // They do not forgive this for one season's wage.
          DenyFarewellFans = -7
          // Just under a normal mood.
          HomesickMorale = 62
          // The first year is the hard one.
          SettleDays = 365
          // Real money, within what a club can pay.
          SettleCostWeeks = 10
          // Most do once the family is there.
          SettlePaidChance = 0.8
          // He comes back rested, to the same empty flat.
          SettleTimeChance = 0.5
          // Two months.
          SettleReviewDays = 60
          // A fortnight away.
          TimeAtHomeMatches = 2
          // He finally has a life outside training.
          SettledMorale = 12
          // The second disappointment weighs more.
          UnsettledMorale = -8
          // He has seen most of it.
          MentorAge = 30
          // One player in five: the dressing room already listens to him.
          MentorLeadership = 10
          // After that he is one more in the squad.
          MentorProspectAge = 20
          // Four months of daily work.
          MentorDays = 120
          // As much as a good season of growth.
          MentorGain = 2
          // Half of it: he is not in the dressing room.
          CoachGain = 1
          // Cheaper than the extra year the veteran wants.
          CoachCostWeeks = 12
          // He offered; it was not taken.
          SnubbedVeteranMorale = -4
          // A month without winning.
          SupportersRun = 4
          // They like being right, and a win better.
          SupportersHeardFans = 5
          // The mirror of being heard.
          SupportersIgnoredFans = -5
          // A month of matches.
          SupportersDays = 30
          // He was judged by the stand, not by the coach.
          DroppedMorale = -8
          // The mirror of being dropped, a little smaller.
          StoodByMorale = 6
          // He heard them too.
          OverlookedMorale = -3
          // Under five months the season is not covered.
          BoardSaleMonths = 5.0
          // Long enough to reach or use a window.
          BoardSaleDays = 60
          // It is patience, and patience runs out.
          BoardTimeConfidence = -3
          // Two bad defeats.
          BoardRefusedConfidence = -10
          // A manager who can also run a club.
          BoardSoldConfidence = 6
          // The board warned and nothing changed.
          BoardFailedConfidence = -8
          // The week of the match.
          RivalTalkDays = 7
          // One meeting that mattered in the last two seasons; a derby takes years, and most clubs never have one.
          RivalTalkHeat = 1.0
          // The answer and the result, both.
          TalkWinFans = 6
          // He talked and lost.
          TalkLossFans = -7
          // They like that he stands up for them.
          TalkMorale = 2
          // The talk came back at them.
          TalkLossMorale = -4
          // They wanted a word.
          QuietFans = -2
          // Praise for that shirt hurts.
          PraiseFans = -4
          // The defeat was already half accepted.
          PraiseLossFans = 5
          // Good enough to train, not to start.
          TrialSkillShare = 0.85
          // He needs the door more than the money.
          TrialSalaryShare = 0.6
          // Two months.
          TrialDays = 60
          // Two matches show him to the world.
          TrialMatches = 2
          // It is his career.
          TrialMorale = 10
          // Enough for the stand to know him.
          StaffAppearances = 60
          // They would have liked him around.
          DeclineStaffFans = -4
          // Half a broken promise, still fresh.
          SplitTrust = -15
          // Two are a complaint, three are a group.
          SplitVoices = 3
          // The eleven and the first changes.
          SplitRank = 16
          // A weight off everyone.
          SplitHealedMorale = 7
          // Less than a quarrel each, but it is all of them.
          SplitBrokenMorale = -6
          // Six weeks.
          SplitReviewDays = 45
          // March leaves a spring to win back a board that has doubts.
          ContractTalksMonth = 3
          // Long enough to build something, short enough to have to earn the next one.
          ContractTalksYears = 2
          // Before the list closes, with days left to think of somebody else.
          RestAskDays = 7
          // Spent, not merely busy: above this a club asks before every window and the question wears out.
          RestCondition = 55
          // An eleven: the others are not missed enough to argue about.
          RestStars = 11
          // At twenty two he is no longer a promise.
          CountryWantsAge = 21
          // Two lists: the squad and the men who would replace it.
          CallUpReach = 2 }

    let validate (config: WorldSituationConfig) : string list =
        [ if config.ExpiryDays < 1 then
              yield "WorldEngine.Situations.ExpiryDays must be >= 1"
          if config.KeptDays < config.ExpiryDays then
              yield "WorldEngine.Situations.KeptDays must be >= ExpiryDays"
          if config.WageSalaryShare <= 0.0 || config.WageSalaryShare > 1.0 then
              yield "WorldEngine.Situations.WageSalaryShare must be in (0, 1]"
          if config.TipLeakChance < 0.0 || config.TipLeakChance > 1.0 then
              yield "WorldEngine.Situations.TipLeakChance must be in [0, 1]"
          if config.BoardBudgetShare < 0.0 then
              yield "WorldEngine.Situations.BoardBudgetShare must be >= 0"
          for name, value in
              [ "DaysBetween", config.DaysBetween
                "KindRestDays", config.KindRestDays
                "KindFullDays", config.KindFullDays
                "PersonFullDays", config.PersonFullDays
                "BenchWeeksAsk", config.BenchWeeksAsk
                "PlayingTimeDays", config.PlayingTimeDays
                "PlayingTimeMatches", config.PlayingTimeMatches
                "StarRank", config.StarRank
                "StarSettledMorale", config.StarSettledMorale
                "MovePromiseMorale", config.MovePromiseMorale
                "MoveReviewDays", config.MoveReviewDays
                "MoveOverMorale", config.MoveOverMorale
                "MoveCalledDays", config.MoveCalledDays
                "FeudMoraleBelow", config.FeudMoraleBelow
                "FeudAggression", config.FeudAggression
                "FeudBackedMorale", config.FeudBackedMorale
                "PeaceMorale", config.PeaceMorale
                "FeudReviewDays", config.FeudReviewDays
                "IdolAge", config.IdolAge
                "IdolAppearances", config.IdolAppearances
                "FarewellMatches", config.FarewellMatches
                "FarewellMorale", config.FarewellMorale
                "FarewellFans", config.FarewellFans
                "HomesickMorale", config.HomesickMorale
                "SettleDays", config.SettleDays
                "SettleCostWeeks", config.SettleCostWeeks
                "SettleReviewDays", config.SettleReviewDays
                "TimeAtHomeMatches", config.TimeAtHomeMatches
                "SettledMorale", config.SettledMorale
                "MentorAge", config.MentorAge
                "MentorLeadership", config.MentorLeadership
                "MentorProspectAge", config.MentorProspectAge
                "MentorDays", config.MentorDays
                "MentorGain", config.MentorGain
                "CoachGain", config.CoachGain
                "CoachCostWeeks", config.CoachCostWeeks
                "SupportersRun", config.SupportersRun
                "SupportersHeardFans", config.SupportersHeardFans
                "SupportersDays", config.SupportersDays
                "StoodByMorale", config.StoodByMorale
                "BoardSaleDays", config.BoardSaleDays
                "BoardSoldConfidence", config.BoardSoldConfidence
                "RivalTalkDays", config.RivalTalkDays
                "TalkWinFans", config.TalkWinFans
                "TalkMorale", config.TalkMorale
                "PraiseLossFans", config.PraiseLossFans
                "TrialDays", config.TrialDays
                "TrialMatches", config.TrialMatches
                "TrialMorale", config.TrialMorale
                "StaffAppearances", config.StaffAppearances
                "SplitVoices", config.SplitVoices
                "SplitRank", config.SplitRank
                "SplitHealedMorale", config.SplitHealedMorale
                "SplitReviewDays", config.SplitReviewDays
                "ContractTalksYears", config.ContractTalksYears
                "RestAskDays", config.RestAskDays
                "RestCondition", config.RestCondition
                "RestStars", config.RestStars
                "CountryWantsAge", config.CountryWantsAge
                "CallUpReach", config.CallUpReach ] do
              if value < 1 then
                  yield $"WorldEngine.Situations.{name} must be >= 1"
          for name, value in
              [ "StarMoveFans", config.StarMoveFans
                "MoveBlockedMorale", config.MoveBlockedMorale
                "FeudLoserMorale", config.FeudLoserMorale
                "PeaceBrokenMorale", config.PeaceBrokenMorale
                "DenyFarewellFans", config.DenyFarewellFans
                "UnsettledMorale", config.UnsettledMorale
                "SnubbedVeteranMorale", config.SnubbedVeteranMorale
                "SupportersIgnoredFans", config.SupportersIgnoredFans
                "DroppedMorale", config.DroppedMorale
                "OverlookedMorale", config.OverlookedMorale
                "BoardTimeConfidence", config.BoardTimeConfidence
                "BoardRefusedConfidence", config.BoardRefusedConfidence
                "BoardFailedConfidence", config.BoardFailedConfidence
                "TalkLossFans", config.TalkLossFans
                "TalkLossMorale", config.TalkLossMorale
                "QuietFans", config.QuietFans
                "PraiseFans", config.PraiseFans
                "DeclineStaffFans", config.DeclineStaffFans
                "SplitTrust", config.SplitTrust
                "SplitBrokenMorale", config.SplitBrokenMorale ] do
              if value > 0 then
                  yield $"WorldEngine.Situations.{name} must be <= 0"
          for name, value in
              [ "PeaceChance", config.PeaceChance
                "PeacePerPoint", config.PeacePerPoint
                "SettlePaidChance", config.SettlePaidChance
                "SettleTimeChance", config.SettleTimeChance
                "TrialSkillShare", config.TrialSkillShare
                "TrialSalaryShare", config.TrialSalaryShare ] do
              if value < 0.0 || value > 1.0 then
                  yield $"WorldEngine.Situations.{name} must be in [0, 1]"
          if config.ContractTalksMonth < 1 || config.ContractTalksMonth > 5 then
              yield "WorldEngine.Situations.ContractTalksMonth must be in [1, 5], inside the season's second half"
          if config.TimelyWeight < 1.0 || config.UrgentWeight < config.TimelyWeight then
              yield "WorldEngine.Situations weights must satisfy 1 <= TimelyWeight <= UrgentWeight"
          if config.BoardSaleMonths < 0.0 then
              yield "WorldEngine.Situations.BoardSaleMonths must be >= 0"
          if config.RivalTalkHeat <= 0.0 then
              yield "WorldEngine.Situations.RivalTalkHeat must be > 0"
          if config.KindFullDays < config.KindRestDays then
              yield "WorldEngine.Situations.KindFullDays must be >= KindRestDays"
          if
              config.EverydayRestDays < config.KindRestDays
              || config.EverydayRestDays > config.KeptDays
          then
              yield "WorldEngine.Situations.EverydayRestDays must be between KindRestDays and KeptDays"
          if config.KeptDays < config.KindFullDays then
              yield "WorldEngine.Situations.KeptDays must be >= KindFullDays" ]

/// How the population of the world stays in balance across decades: which contracts clubs renew, how youth enters
/// and leaves the game, how long the retired remain in the world, and how many coaches stay available to hire.
type PopulationConfig =
    {
        RenewMaxAge: int
        RenewSquadRank: int
        CrisisRenewRank: int
        RenewPotentialMaxAge: int
        RenewYearsByAge: (int * int) list
        RenewRaise: float
        YouthIntakeBase: int
        YouthIntakeReputationBonus: int
        YouthPromotionAge: int
        GeneratedMaturityStartAge: int
        GeneratedMaturityStartShare: float
        GeneratedPeakAge: int
        GeneratedStatureSkillSpan: float
        YouthReleaseAge: int
        WonderkidChance: float
        WonderkidPotentialBonus: int
        WonderkidPotentialCap: int
        YouthSkillMin: int
        YouthSkillMax: int
        YouthSkillShareOfMedian: float
        YouthSkillSd: float
        YouthPotentialShareOfMedian: float
        YouthPotentialSd: float
        YouthPromotePotentialShare: float
        YouthPromotionsPerSeason: int
        FreeAgentRetireAge: int
        RetiredKeepSeasons: int
        StaffRetireAge: int
        StaffPoolMinPerClub: float
        AcademyQualityMin: float
        AcademyQualityMax: float
        AcademyTurnSeasons: int
        AcademyLineWeight: float
        AcademySchoolPoints: int
        GeneratedProspectYearShare: float
        SonChance: float
        BrotherChance: float
        FamilyAppearances: int
        FatherMinAge: int
        BrotherMaxAge: int
        InitialFreeAgentShare: float
        /// Players drawn at most for each place of the first pool, until one is found his club would leave out.
        ReleaseDraws: int
    }

module PopulationConfig =

    let defaults =
        { // Past 33 a club stops offering a new contract; the market, not a renewal, decides what an old player is worth.
          RenewMaxAge = 33
          // The best 26 of a squad are the ones a club cannot replace in a window, so it keeps them on new terms.
          RenewSquadRank = 26
          // A club in crisis keeps only its best 18: the money for the rest is not there, so their terms are not offered.
          CrisisRenewRank = 18
          // A young player who could still grow past the club's median is kept whatever his rank in the squad.
          RenewPotentialMaxAge = 23
          // Younger players take longer deals, which keeps the best prospects from reaching the market in their prime.
          RenewYearsByAge = [ 24, 4; 29, 3; 32, 2 ]
          // A modest 6% renewal raise stops compounding multi-decade wage inflation while rewarding loyalty.
          RenewRaise = 1.06
          // Every club takes in a few prospects a season, which keeps squads from ageing faster than they are replaced.
          YouthIntakeBase = 3
          // A club with the full reputation of 10000 gets four more, so big academies produce more players than small ones.
          YouthIntakeReputationBonus = 4
          // Eighteen is the first age a club can give a professional contract without a special case.
          YouthPromotionAge = 18
          // A generated world is a snapshot of careers in progress: a player drawn at 17 plays at a share of the level
          // his division gives him at his peak, as no real 17-year-old is already as good as he will be at 25. Without
          // it a generated teenager is rated with the seniors and plays a senior's minutes.
          GeneratedMaturityStartAge = 17
          // Seventy per cent puts a top-flight 17-year-old a little below its weakest regulars, so few start a season.
          GeneratedMaturityStartShare = 0.8
          // Footballers reach their level around 24 and hold it until decline sets in.
          GeneratedPeakAge = 24
          // The clubs of a division are listed biggest first. The biggest draws its players this many points above
          // the division's level and the smallest this many below, so a giant starts stronger than a newly promoted
          // side instead of the table being decided by the draw alone.
          GeneratedStatureSkillSpan = 12.0
          // At nineteen a prospect the club did not promote has no further use to it and goes to the free-agent pool.
          YouthReleaseAge = 19
          // One boy in twenty: enough stars are born to replace the hundred best of the world, which at 0.03 fell a point
          // a season, and most clubs still wait years for theirs.
          WonderkidChance = 0.05
          // A wonderkid gains enough potential to become a star, far above the normal spread of prospects.
          WonderkidPotentialBonus = 50
          // The game's potential ceiling: no prospect can be projected beyond what any player can reach.
          WonderkidPotentialCap = 200
          // Below 40 a prospect is not a player the game can meaningfully develop within a career.
          YouthSkillMin = 40
          // Above 95 a prospect would already be a senior starter, which a youth cohort is not meant to produce.
          YouthSkillMax = 95
          // Two thirds of the senior median at 16 leaves the four or five years of growing up that a career can follow.
          YouthSkillShareOfMedian = 0.64
          // Spread of a cohort's starting skill, so a club's intake varies rather than arriving in identical copies.
          YouthSkillSd = 8.0
          // Most boys project under the first team, because a club keeps its best from a larger pool than it needs. The
          // share and the spread below were set together over twenty seasons and three worlds, so that neither the
          // ordinary player nor the hundred best drift.
          YouthPotentialShareOfMedian = 0.79
          // Wide on purpose: most of a cohort leaves football and now and then a small club finds a great player.
          YouthPotentialSd = 26.0
          // A contract is for a boy who may become as good as the players already here.
          YouthPromotePotentialShare = 1.0
          // Two a season replace the men who retire; at three, boys took more minutes than they take in real leagues.
          YouthPromotionsPerSeason = 2
          // A player a whole season without a club past 31 has no market left, so his career ends.
          FreeAgentRetireAge = 31
          // A retiree's row stays for one season: the season's ceremony and news still read him from the player map, and
          // FormerPlayers keeps his name after that.
          RetiredKeepSeasons = 1
          // Coaches past 67 are no longer hired; a coach still employed retires only when his contract ends.
          StaffRetireAge = 67
          // One unemployed candidate per club keeps a sacked club able to hire without a generation pause.
          StaffPoolMinPerClub = 1.0
          // Below 0.9 a hidden academy would be a weak one; a secret is only worth finding if it is a real edge either way.
          AcademyQualityMin = 0.9
          // Up to 1.25 a hidden academy turns out a clearly better intake, without making a small club rival the giants.
          AcademyQualityMax = 1.25
          // The boys of a new idea are found and brought in over three intakes; the first season changes nothing.
          AcademyTurnSeasons = 3
          // An academy that looks for attackers still needs a keeper: three times the weight makes half the intake.
          AcademyLineWeight = 3.0
          // Two points of twenty in four things: plain to see in a cohort, and paid for with everything else.
          AcademySchoolPoints = 2
          // The part of the distance to their potential that the boys of 17 and 18 a world is born with have already
          // covered each year since they arrived, as the training of an ordinary academy would have done.
          GeneratedProspectYearShare = 0.2
          // For a boy whose club has an old player with a son to bring, about one club in three each year. At 0.08 a club
          // saw a son every ten years, longer than most careers.
          SonChance = 0.2
          // Two brothers in one squad happen a few times in a career.
          BrotherChance = 0.015
          // A season of matches: the crowd remembers the surname.
          FamilyAppearances = 30
          // Eighteen when a boy of sixteen was born.
          FatherMinAge = 34
          // Past this age the brother of a boy of sixteen would be nearer to an uncle.
          BrotherMaxAge = 24
          // A summer window in the long-run soak opens with about 15% of contracted players free, the contracts that ended
          // the day before. A world born on 1 July holds that same pool, or its first windows have nobody to sign.
          InitialFreeAgentShare = 0.15
          // Two in five of a squad are outside its first eighteen, so twenty draws miss about once in twenty thousand; the
          // weakest of them stands in then.
          ReleaseDraws = 20 }

    let validate (config: PopulationConfig) : string list =
        let yearsAscending =
            config.RenewYearsByAge
            |> List.pairwise
            |> List.forall (fun ((a, _), (b, _)) -> a < b)

        [ if config.AcademyTurnSeasons < 1 || config.AcademyTurnSeasons > 10 then
              yield "WorldEngine.Population.AcademyTurnSeasons must be in [1, 10]"
          if config.AcademyLineWeight < 1.0 || config.AcademyLineWeight > 10.0 then
              yield "WorldEngine.Population.AcademyLineWeight must be in [1, 10]"
          if config.AcademySchoolPoints < 0 || config.AcademySchoolPoints > 6 then
              yield "WorldEngine.Population.AcademySchoolPoints must be in [0, 6]"
          if
              config.GeneratedProspectYearShare < 0.0
              || config.GeneratedProspectYearShare > 1.0
          then
              yield "WorldEngine.Population.GeneratedProspectYearShare must be in [0, 1]"
          if
              [ config.SonChance; config.BrotherChance ]
              |> List.exists (fun chance -> chance < 0.0 || chance > 1.0)
          then
              yield "WorldEngine.Population.SonChance and BrotherChance must be in [0, 1]"
          if config.FamilyAppearances < 0 then
              yield "WorldEngine.Population.FamilyAppearances must be >= 0"
          if config.FatherMinAge < 32 || config.BrotherMaxAge < 17 then
              yield "WorldEngine.Population.FatherMinAge must be >= 32 and BrotherMaxAge >= 17"
          if config.RenewMaxAge < 16 then
              yield "WorldEngine.Population.RenewMaxAge must be >= 16"
          if config.CrisisRenewRank < 1 || config.CrisisRenewRank > config.RenewSquadRank then
              yield "WorldEngine.Population.CrisisRenewRank must be in [1, RenewSquadRank]"
          if config.RenewSquadRank < 1 then
              yield "WorldEngine.Population.RenewSquadRank must be >= 1"
          if config.RenewPotentialMaxAge < 16 then
              yield "WorldEngine.Population.RenewPotentialMaxAge must be >= 16"
          if config.RenewYearsByAge |> List.exists (fun (_, years) -> years < 1) then
              yield "WorldEngine.Population.RenewYearsByAge must give at least one year"
          if not yearsAscending then
              yield "WorldEngine.Population.RenewYearsByAge must list ages in ascending order"
          if config.RenewRaise < 1.0 then
              yield "WorldEngine.Population.RenewRaise must be >= 1"
          if config.YouthIntakeBase < 0 || config.YouthIntakeReputationBonus < 0 then
              yield "WorldEngine.Population youth intake must be >= 0"
          if config.GeneratedMaturityStartAge >= config.GeneratedPeakAge then
              yield "WorldEngine.Population.GeneratedMaturityStartAge must be below GeneratedPeakAge"
          if
              config.GeneratedMaturityStartShare <= 0.0
              || config.GeneratedMaturityStartShare > 1.0
          then
              yield "WorldEngine.Population.GeneratedMaturityStartShare must be in (0, 1]"
          if config.GeneratedStatureSkillSpan < 0.0 then
              yield "WorldEngine.Population.GeneratedStatureSkillSpan must be >= 0"
          if config.YouthPromotionAge >= config.YouthReleaseAge then
              yield "WorldEngine.Population.YouthPromotionAge must be below YouthReleaseAge"
          if config.WonderkidChance < 0.0 || config.WonderkidChance > 1.0 then
              yield "WorldEngine.Population.WonderkidChance must be in [0, 1]"
          if config.WonderkidPotentialBonus < 0 then
              yield "WorldEngine.Population.WonderkidPotentialBonus must be >= 0"
          if config.WonderkidPotentialCap < config.YouthSkillMax then
              yield "WorldEngine.Population.WonderkidPotentialCap must be >= YouthSkillMax"
          if config.YouthSkillMin < 1 || config.YouthSkillMin >= config.YouthSkillMax then
              yield "WorldEngine.Population youth skill range must satisfy 1 <= YouthSkillMin < YouthSkillMax"
          if config.YouthSkillShareOfMedian <= 0.0 || config.YouthSkillShareOfMedian > 1.0 then
              yield "WorldEngine.Population.YouthSkillShareOfMedian must be in (0, 1]"
          if config.YouthSkillSd < 0.0 then
              yield "WorldEngine.Population.YouthSkillSd must be >= 0"
          if config.YouthPotentialShareOfMedian <= 0.0 then
              yield "WorldEngine.Population.YouthPotentialShareOfMedian must be > 0"
          if config.YouthPotentialSd < 0.0 then
              yield "WorldEngine.Population.YouthPotentialSd must be >= 0"
          if config.YouthPromotePotentialShare <= 0.0 then
              yield "WorldEngine.Population.YouthPromotePotentialShare must be > 0"
          if config.YouthPromotionsPerSeason < 0 then
              yield "WorldEngine.Population.YouthPromotionsPerSeason must be >= 0"
          if config.FreeAgentRetireAge < 16 then
              yield "WorldEngine.Population.FreeAgentRetireAge must be >= 16"
          if config.RetiredKeepSeasons < 0 then
              yield "WorldEngine.Population.RetiredKeepSeasons must be >= 0"
          if config.StaffRetireAge < 40 then
              yield "WorldEngine.Population.StaffRetireAge must be >= 40"
          if config.StaffPoolMinPerClub < 0.0 then
              yield "WorldEngine.Population.StaffPoolMinPerClub must be >= 0"
          if config.AcademyQualityMin <= 0.0 || config.AcademyQualityMin > 1.0 then
              yield "WorldEngine.Population.AcademyQualityMin must be in (0, 1]"
          if
              config.AcademyQualityMax < 1.0
              || config.AcademyQualityMax < config.AcademyQualityMin
          then
              yield "WorldEngine.Population.AcademyQualityMax must be >= 1 and >= AcademyQualityMin"
          if config.InitialFreeAgentShare < 0.0 || config.InitialFreeAgentShare > 1.0 then
              yield "WorldEngine.Population.InitialFreeAgentShare must be in [0, 1]"
          if config.ReleaseDraws < 1 then
              yield "WorldEngine.Population.ReleaseDraws must be >= 1" ]

/// A stretch of the calendar in which national squads are called up and play. Dates are month and day pairs read against
/// the season, like the league window.
[<Struct>]
type InternationalWindow =
    { FromMonth: int
      FromDay: int
      ToMonth: int
      ToDay: int }

/// National teams: who a squad is drawn from, when squads are called up, and the summer tournament they take part in.
[<Struct>]
type NationalTeamConfig =
    {
        /// Players in a national squad; a country gets a national team once it has this many players of its nationality.
        SquadSize: int
        /// Goalkeepers a call-up list must carry, so a squad can always field a keeper through injuries.
        MinGoalkeepers: int
        /// Windows in which squads play. Clubs do not play inside them, so called-up players miss no club fixture.
        Windows: InternationalWindow list
        /// Days after each window's first day on which the window's matches fall. Each offset is one match per squad.
        MatchDayOffsets: int list
        /// The tournament comes round every this many seasons, so an international summer is an event rather than routine.
        NationsCupEveryYears: int
        /// Best national teams of the season that play the tournament, ranked by the series table.
        NationsCupTeams: int
        /// The tournament is played in June, inside the season, so its rounds cannot spill into the next one.
        NationsCupStartMonth: int
        NationsCupStartDay: int
        /// Days before a squad gathers on which the user, when he coaches it, is told that his list closes.
        ListNoticeDays: int
        /// Names the monthly report of a national coach brings of each kind.
        ReportNames: int
    }

module NationalTeamConfig =

    let defaults =
        { // The usual senior squad for a tournament; fewer players cannot cover the rotation a squad needs.
          SquadSize = 23
          // Three keepers are the usual minimum: one starts, one covers injury, one is a spare on the bench.
          MinGoalkeepers = 3
          // Four windows match the FIFA-style international dates of a European and South American season.
          Windows =
            [ { FromMonth = 9
                FromDay = 1
                ToMonth = 9
                ToDay = 9 }
              { FromMonth = 10
                FromDay = 6
                ToMonth = 10
                ToDay = 14 }
              { FromMonth = 11
                FromDay = 10
                ToMonth = 11
                ToDay = 18 }
              { FromMonth = 3
                FromDay = 16
                ToMonth = 3
                ToDay = 24 } ]
          // Two matches per window: the first a few days in, so the squad has time to gather before it plays.
          MatchDayOffsets = [ 2; 6 ]
          NationsCupEveryYears = 4
          // Eight teams make a tournament of three rounds, which fits in June.
          NationsCupTeams = 8
          NationsCupStartMonth = 6
          NationsCupStartDay = 1
          // Late enough to know who arrives fit after the last club round, early enough to change the list calmly.
          ListNoticeDays = 4
          // Enough to follow somebody by name; more would be a table.
          ReportNames = 3 }

    let validate (config: NationalTeamConfig) : string list =
        let longest m =
            match m with
            | 2 -> 28
            | 4
            | 6
            | 9
            | 11 -> 30
            | _ -> 31

        [ if config.SquadSize < 11 then
              yield "WorldEngine.NationalTeams.SquadSize must be >= 11"
          if config.MinGoalkeepers < 1 || config.MinGoalkeepers > config.SquadSize then
              yield "WorldEngine.NationalTeams.MinGoalkeepers must be in [1, SquadSize]"
          if config.Windows.IsEmpty then
              yield "WorldEngine.NationalTeams.Windows must not be empty"
          for window in config.Windows do
              let validDay month day =
                  month >= 1 && month <= 12 && day >= 1 && day <= longest month

              if not (validDay window.FromMonth window.FromDay && validDay window.ToMonth window.ToDay) then
                  yield "WorldEngine.NationalTeams.Windows holds a date that does not exist"
          if config.MatchDayOffsets.IsEmpty then
              yield "WorldEngine.NationalTeams.MatchDayOffsets must not be empty"
          if config.MatchDayOffsets |> List.exists (fun offset -> offset < 0 || offset > 6) then
              yield "WorldEngine.NationalTeams.MatchDayOffsets must be within the first week of a window"
          if config.NationsCupEveryYears < 1 then
              yield "WorldEngine.NationalTeams.NationsCupEveryYears must be >= 1"
          if config.NationsCupTeams < 2 then
              yield "WorldEngine.NationalTeams.NationsCupTeams must be >= 2"
          if config.NationsCupStartMonth < 1 || config.NationsCupStartMonth > 12 then
              yield "WorldEngine.NationalTeams.NationsCupStartMonth must be in [1, 12]"
          if config.ListNoticeDays < 1 then
              yield "WorldEngine.NationalTeams.ListNoticeDays must be >= 1"
          if config.ReportNames < 1 then
              yield "WorldEngine.NationalTeams.ReportNames must be >= 1" ]

/// How a scouting assignment becomes a report: how wide the ranges are, how judging and time narrow them, and where the
/// age and form bands that the evidence lines name fall. The range formula is authored here so one number never hides in code.
type ScoutingConfig =
    {
        /// Half-width, in skill points, of a range from a scout with no judging over a reference-length assignment.
        BaseHalfWidth: float
        /// The narrowest a range may get: a rating is a rounded estimate, so no report claims a skill to the exact point.
        MinHalfWidth: int
        /// Judging at this value is the ideal: the width factor is 1 - judging / JudgingCeiling.
        JudgingCeiling: float
        /// The assignment length, in days, the width is quoted for; a longer one narrows the range by the square root of its length.
        ReferenceDays: float
        /// Skill gained or lost since the season started that reads as form rather than rounding.
        FormSwing: int
        /// Under this age a rating is still a projection, and the report says so.
        YoungMaxAge: int
        /// From this age on, decline is the story a report tells.
        VeteranMinAge: int
        /// What one day of a scout on the road costs the club.
        DailyCost: Money
        /// Half-width, in skill points, of what can be told about a player nobody has scouted.
        HearsayHalfWidth: int
        /// Half-width, on the 1 to 20 scale, of an attribute of a player nobody has scouted.
        HearsayAttributeHalfWidth: int
        /// Days of watching that seeing your own player in training is worth when his potential is judged.
        OwnPlayerDays: int
        YoungDoubtPerYear: float
    }

module ScoutingConfig =

    let defaults =
        { // Without judging a week-long report spans forty skill points: wide enough to say a player is good or poor, no more.
          BaseHalfWidth = 20.0
          // Two points is the smallest honest uncertainty: a rating is a rounded estimate, not an exact reading.
          MinHalfWidth = 2
          // Staff judging reads on a 0 to 25 scale. A perfect judge still keeps MinHalfWidth, so the ideal scout is never certain.
          JudgingCeiling = 25.0
          // A week is the unit the width is quoted for, so the reference length is the one a user is most likely to commission.
          ReferenceDays = 7.0
          // Three points since the season began is the smallest move that a scout would call form rather than noise.
          FormSwing = 3
          // Players under 23 are still growing, so a rating for them is a projection rather than a measurement.
          YoungMaxAge = 23
          // From 31 a player's decline is the main question a report answers.
          VeteranMinAge = 31
          // Two weeks on one player cost about a week of a squad player's wage: cheap next to a bad signing, not free.
          DailyCost = 1_500m<eur>
          // Worse than the poorest week-long report by an average scout, so any report is worth having, yet narrow
          // enough to tell a star from a reserve by reputation alone.
          HearsayHalfWidth = 16
          // Three points either way keeps the shape of a player readable without giving away the number.
          HearsayAttributeHalfWidth = 3
          // Four weeks of daily training: the staff know their own better than any report, but nobody reads a
          // ceiling exactly.
          OwnPlayerDays = 28
          // Nobody knows how far a boy of sixteen will go: his ceiling is read four times as wide as a grown man's, and
          // the doubt closes a little every year, which is what makes keeping him or letting him go a decision.
          YoungDoubtPerYear = 0.6 }

    let validate (config: ScoutingConfig) : string list =
        [ if config.BaseHalfWidth <= 0.0 then
              yield "WorldEngine.Scouting.BaseHalfWidth must be > 0"
          if config.MinHalfWidth < 0 then
              yield "WorldEngine.Scouting.MinHalfWidth must be >= 0"
          if config.JudgingCeiling <= 0.0 then
              yield "WorldEngine.Scouting.JudgingCeiling must be > 0"
          if config.ReferenceDays <= 0.0 then
              yield "WorldEngine.Scouting.ReferenceDays must be > 0"
          if config.FormSwing < 0 then
              yield "WorldEngine.Scouting.FormSwing must be >= 0"
          if config.YoungMaxAge < 0 || config.VeteranMinAge <= config.YoungMaxAge then
              yield "WorldEngine.Scouting age bands must satisfy 0 <= YoungMaxAge < VeteranMinAge"
          if config.DailyCost < 0m<eur> then
              yield "WorldEngine.Scouting.DailyCost must be >= 0"
          if config.HearsayHalfWidth < config.MinHalfWidth then
              yield "WorldEngine.Scouting.HearsayHalfWidth must be >= MinHalfWidth"
          if config.HearsayAttributeHalfWidth < 0 then
              yield "WorldEngine.Scouting.HearsayAttributeHalfWidth must be >= 0"
          if config.OwnPlayerDays < 1 then
              yield "WorldEngine.Scouting.OwnPlayerDays must be >= 1"
          if config.YoungDoubtPerYear < 0.0 || config.YoungDoubtPerYear > 2.0 then
              yield "WorldEngine.Scouting.YoungDoubtPerYear must be in [0, 2]" ]

/// How a club of one model spends and sells. The shares scale the season budget the economy plans for every club; the
/// selling terms scale the price the market would ask.
type ClubModelProfile =
    {
        /// Multiplier on the transfer cash the season budget releases.
        TransferShare: float
        /// Multiplier on the wage budget the season budget plans.
        WageShare: float
        /// Share of a year's expected revenue the board keeps in the bank before it releases anything.
        CashReserveShare: float
        /// Most a club with a mildly ambitious board pays over the going price for a player who improves its team.
        UpgradePremium: float
        /// Share of a sale's fee the board gives back to the transfer budget.
        SaleReinvestShare: float
        /// Share of the season's expected revenue set aside for academy, training ground and scouting network.
        InfrastructureShare: float
        /// Multiplier on the market's asking price for any player of the club.
        SellMargin: float
        /// Multiple of market value below which a starter is not for sale; 0 leaves the market's own ask.
        StarterReleaseMultiple: float
        /// Share of the next sale the club writes into the contract of a young player it sells; 0 writes none.
        SellOnShare: float
        /// Multiplier on the ask for a player of the club's own nationality.
        HomegrownMultiple: float
        /// The patience (0..100) a club of this model is generated with.
        Patience: int
        /// Share of its cash above the reserve the board adds to the transfer budget at the winter window when the
        /// club is on course for its expected finish.
        WinterPushShare: float
        /// Share of the unspent transfer budget the board moves into infrastructure at the winter window.
        WinterInfrastructureShift: float
    }

module ClubModelProfile =

    let validate (name: string) (profile: ClubModelProfile) : string list =
        let field = $"WorldEngine.Identity.{name}"

        [ if profile.TransferShare < 0.0 then
              yield $"{field}.TransferShare must be >= 0"
          if profile.WageShare <= 0.0 then
              yield $"{field}.WageShare must be > 0"
          if profile.CashReserveShare < 0.0 || profile.CashReserveShare > 1.0 then
              yield $"{field}.CashReserveShare must be in [0, 1]"
          if profile.UpgradePremium < 0.0 then
              yield $"{field}.UpgradePremium must be >= 0"
          if profile.SaleReinvestShare < 0.0 || profile.SaleReinvestShare > 1.0 then
              yield $"{field}.SaleReinvestShare must be in [0, 1]"
          if profile.InfrastructureShare < 0.0 || profile.InfrastructureShare > 1.0 then
              yield $"{field}.InfrastructureShare must be in [0, 1]"
          if profile.SellMargin <= 0.0 then
              yield $"{field}.SellMargin must be > 0"
          if profile.StarterReleaseMultiple < 0.0 then
              yield $"{field}.StarterReleaseMultiple must be >= 0"
          if profile.SellOnShare < 0.0 || profile.SellOnShare >= 1.0 then
              yield $"{field}.SellOnShare must be in [0, 1)"
          if profile.HomegrownMultiple <= 0.0 then
              yield $"{field}.HomegrownMultiple must be > 0"
          if profile.Patience < 0 || profile.Patience > 100 then
              yield $"{field}.Patience must be in [0, 100]"
          if profile.WinterPushShare < 0.0 || profile.WinterPushShare > 1.0 then
              yield $"{field}.WinterPushShare must be in [0, 1]"
          if
              profile.WinterInfrastructureShift < 0.0
              || profile.WinterInfrastructureShift > 1.0
          then
              yield $"{field}.WinterInfrastructureShift must be in [0, 1]" ]

/// How a club's identity is read from what it is (reputation, money, academy, country) and what each identity does.
type IdentityConfig =
    {
        /// Reputation from which a club with the money for it is expected to chase trophies.
        WinNowReputation: int
        /// Largest wealth deficit (reputation rank minus cash rank in its country, 0..1) a club can carry and still spend
        /// to win now.
        WinNowMaxWealthDeficit: float
        /// Academy quality from which a club builds on its own academy.
        YouthAcademyQuality: float
        /// Technique shift of a country's culture (-3..3) from which its clubs may lean on their academies.
        YouthCultureTechnique: int
        /// Share of the clubs of such a culture that do; the rest follow the other rules.
        YouthCultureShare: float
        /// Reputation below which a club lives on players from its own country.
        LocalCoreReputation: int
        /// Wealth edge at or below the negative of which a club must buy cheap and sell at the peak.
        SmartValueWealthGap: float
        /// Oldest age at which a sold player carries a sell-on for his old club.
        SellOnMaxAge: int
        /// The top of the staff attribute scale a coach's ability is read on.
        CoachAbilityScale: float
        /// The top of the staff reputation scale.
        CoachReputationScale: float
        /// Weight of a coach's ability, as a share of CoachAbilityScale, when a club picks one.
        CoachAbilityWeight: float
        /// Weight of a coach's reputation (0..10000 scale).
        CoachReputationWeight: float
        /// Weight of a coach whose philosophy is the club's, scaled by the club's patience.
        CoachPhilosophyWeight: float
        /// Weight of how well a coach's ambition (Pride) matches the board's.
        CoachAmbitionWeight: float
        /// Oldest age at which a player's untapped potential counts when an AI coach picks his team.
        YoungPlayerMaxAge: int
        /// Skill points a fully patient club (patience 100) credits a young player per point of potential he has yet
        /// to reach, when it picks its team. Patience scales it, so the club's model sets how much youth it plays.
        YouthPotentialWeight: float
        /// Share by which a fully patient club lowers the potential bar a prospect must clear to be promoted.
        YouthPromotionLeniency: float
        YouthDeveloper: ClubModelProfile
        WinNow: ClubModelProfile
        SmartValue: ClubModelProfile
        LocalCore: ClubModelProfile
        Balanced: ClubModelProfile
    }

module IdentityConfig =

    let defaults =
        { // The top tenth of the reputation scale: the clubs whose fans expect a trophy every season.
          WinNowReputation = 7500
          // A big club with less money than its peers has to be careful, not reckless.
          WinNowMaxWealthDeficit = 0.15
          // An academy 10% better than ordinary is something a club builds its model around.
          YouthAcademyQuality = 1.1
          // A culture one point above neutral in technique has a tradition of developing its own players.
          YouthCultureTechnique = 1
          // About a third of such clubs make it their model; the others are pulled by money or size.
          YouthCultureShare = 0.35
          // Below 3500 a club cannot attract foreign players and lives on its own country's.
          LocalCoreReputation = 3500
          // A club a quarter of its league below where its reputation would put its cash buys cheap and sells high.
          SmartValueWealthGap = 0.25
          // A sell-on is a bet on growth; past 23 a player has mostly grown into what he will be.
          SellOnMaxAge = 23
          // Staff attributes run 1..20, as player attributes do.
          CoachAbilityScale = 20.0
          // Staff reputation is clamped to 0..10000 like club reputation.
          CoachReputationScale = 10000.0
          // Ability counts most: a coach is hired to make the team better.
          CoachAbilityWeight = 1.0
          // Reputation counts half as much: it sells shirts and calms fans, it does not coach.
          CoachReputationWeight = 0.5
          // A fully patient club values a coach who plays its football more than half a level of ability.
          CoachPhilosophyWeight = 0.6
          // An ambitious coach at a modest board, or the reverse, is a source of friction, not a deal breaker.
          CoachAmbitionWeight = 0.3
          // Up to 21 a player is still growing into his level; past it, what he is counts, not what he may become.
          YoungPlayerMaxAge = 21
          // At patience 75 (a youth developer) a prospect 40 points short of his potential is picked over a veteran
          // up to 6 points better; at patience 25 (a club chasing trophies) over one only 2 points better. At 0.5 boys
          // of twenty took more of the season's minutes than their share of the squads.
          YouthPotentialWeight = 0.2
          // A fully patient club promotes a prospect whose potential is 30% below the bar an impatient one sets.
          YouthPromotionLeniency = 0.3
          YouthDeveloper =
            { // The academy, not the market, is where its squad comes from.
              TransferShare = 0.7
              WageShare = 0.9
              CashReserveShare = 0.25
              UpgradePremium = 0.2
              // Half of a sale goes back into the team; the other half is what keeps the academy open.
              SaleReinvestShare = 0.5
              // The academy is the model, so it gets twice the Balanced share.
              InfrastructureShare = 0.06
              SellMargin = 1.0
              // A starter goes at half again his value: selling at a profit is the plan.
              StarterReleaseMultiple = 1.5
              // A share of the next sale keeps the club in on the player it developed.
              SellOnShare = 0.15
              HomegrownMultiple = 1.0
              Patience = 75
              WinterPushShare = 0.0
              // A developing club does not chase a season; it puts unspent money into the academy.
              WinterInfrastructureShift = 0.3 }
          WinNow =
            { // Trophies are bought: transfers and wages run above the plan.
              TransferShare = 1.3
              WageShare = 1.15
              // It lives close to the edge: money in the bank wins nothing.
              CashReserveShare = 0.08
              UpgradePremium = 0.7
              // A star sold is a star to replace.
              SaleReinvestShare = 1.0
              InfrastructureShare = 0.02
              SellMargin = 1.1
              // Four times value is the fee no title chaser can turn down; below it starters stay.
              StarterReleaseMultiple = 4.0
              SellOnShare = 0.0
              HomegrownMultiple = 1.0
              Patience = 25
              // A title chaser on course spends a fifth of its spare cash to make sure of it.
              WinterPushShare = 0.2
              WinterInfrastructureShift = 0.0 }
          SmartValue =
            { TransferShare = 1.0
              // It keeps its bill lean so it can afford to buy the next one cheap.
              WageShare = 0.9
              CashReserveShare = 0.15
              // It buys at the going price or not at all.
              UpgradePremium = 0.1
              // Buying the next one with the last one is the whole model.
              SaleReinvestShare = 0.8
              InfrastructureShare = 0.03
              // A willing seller: everyone is for sale near his value.
              SellMargin = 0.95
              StarterReleaseMultiple = 1.6
              SellOnShare = 0.1
              HomegrownMultiple = 1.0
              Patience = 55
              WinterPushShare = 0.0
              WinterInfrastructureShift = 0.0 }
          LocalCore =
            { // Little money goes abroad; the squad is grown and kept.
              TransferShare = 0.6
              WageShare = 0.95
              // It saves for its ground and for a bad year, since nobody will bail it out.
              CashReserveShare = 0.3
              UpgradePremium = 0.2
              SaleReinvestShare = 0.6
              InfrastructureShare = 0.05
              SellMargin = 1.0
              StarterReleaseMultiple = 2.0
              SellOnShare = 0.0
              // A local player is worth half again to the club whose identity he is.
              HomegrownMultiple = 1.5
              Patience = 65
              WinterPushShare = 0.0
              // Its squad is grown at home, so spare money goes into the academy too.
              WinterInfrastructureShift = 0.3 }
          Balanced =
            { TransferShare = 1.0
              WageShare = 1.0
              // Six weeks of income: enough to pay the wages through a bad patch.
              CashReserveShare = 0.12
              UpgradePremium = 0.35
              SaleReinvestShare = 0.75
              // The reference club: three percent of revenue keeps its facilities where they are.
              InfrastructureShare = 0.03
              SellMargin = 1.0
              StarterReleaseMultiple = 0.0
              SellOnShare = 0.0
              HomegrownMultiple = 1.0
              Patience = 50
              WinterPushShare = 0.0
              WinterInfrastructureShift = 0.0 } }

    let validate (config: IdentityConfig) : string list =
        [ yield! ClubModelProfile.validate "YouthDeveloper" config.YouthDeveloper
          yield! ClubModelProfile.validate "WinNow" config.WinNow
          yield! ClubModelProfile.validate "SmartValue" config.SmartValue
          yield! ClubModelProfile.validate "LocalCore" config.LocalCore
          yield! ClubModelProfile.validate "Balanced" config.Balanced
          if config.WinNowReputation < 0 || config.WinNowReputation > 10000 then
              yield "WorldEngine.Identity.WinNowReputation must be in [0, 10000]"
          if
              config.LocalCoreReputation < 0
              || config.LocalCoreReputation > config.WinNowReputation
          then
              yield "WorldEngine.Identity.LocalCoreReputation must be in [0, WinNowReputation]"
          if config.WinNowMaxWealthDeficit < 0.0 || config.WinNowMaxWealthDeficit > 1.0 then
              yield "WorldEngine.Identity.WinNowMaxWealthDeficit must be in [0, 1]"
          if config.SmartValueWealthGap < 0.0 || config.SmartValueWealthGap > 1.0 then
              yield "WorldEngine.Identity.SmartValueWealthGap must be in [0, 1]"
          if config.YouthAcademyQuality <= 0.0 then
              yield "WorldEngine.Identity.YouthAcademyQuality must be > 0"
          if config.YouthCultureShare < 0.0 || config.YouthCultureShare > 1.0 then
              yield "WorldEngine.Identity.YouthCultureShare must be in [0, 1]"
          if config.CoachAbilityScale <= 0.0 || config.CoachReputationScale <= 0.0 then
              yield "WorldEngine.Identity coach scales must be > 0"
          if config.SellOnMaxAge < 15 then
              yield "WorldEngine.Identity.SellOnMaxAge must be >= 15"
          if
              config.CoachAbilityWeight < 0.0
              || config.CoachReputationWeight < 0.0
              || config.CoachPhilosophyWeight < 0.0
              || config.CoachAmbitionWeight < 0.0
          then
              yield "WorldEngine.Identity coach weights must be >= 0"
          if config.YoungPlayerMaxAge < 15 then
              yield "WorldEngine.Identity.YoungPlayerMaxAge must be >= 15"
          if config.YouthPotentialWeight < 0.0 then
              yield "WorldEngine.Identity.YouthPotentialWeight must be >= 0"
          if config.YouthPromotionLeniency < 0.0 || config.YouthPromotionLeniency >= 1.0 then
              yield "WorldEngine.Identity.YouthPromotionLeniency must be in [0, 1)" ]

/// A club's academy, training centre and scouting network: levels bought from the season's infrastructure budget, kept
/// up through the weekly accounts, and each with an effect on the pitch or the market.
type InfrastructureConfig =
    {
        /// Highest level a facility reaches.
        MaxLevel: int
        /// Level at which a facility neither helps nor hurts: growth, intake and judging read as without levels.
        NeutralLevel: int
        /// Reputation per level a generated club starts with, so big clubs start with better facilities.
        ReputationPerLevel: int
        /// Building level n costs n times this.
        LevelCost: Money
        /// Weekly upkeep of one level of one facility.
        UpkeepPerLevelPerWeek: Money
        /// Growth chance gained per training level above neutral (lost per level below).
        TrainingGrowthPerLevel: float
        /// Youth potential gained per academy level above neutral (lost per level below).
        AcademyPotentialPerLevel: float
        /// Scouting level from which a club watches its whole confederation, and from which it watches the world.
        ScoutingRegionalLevel: int
        ScoutingGlobalLevel: int
        /// Skill points an AI club may misread a player by with no scouting network, and the points each level removes.
        ScoutingBaseError: int
        ScoutingErrorPerLevel: int
    }

module InfrastructureConfig =

    let defaults =
        { // Five levels: from a club ground with a scout who watches local games to a world-class campus and network.
          MaxLevel = 5
          // A middling club's facilities, which the existing growth and intake rates were tuned for.
          NeutralLevel = 2
          // 2000 reputation per level puts a top club (8000+) at level 4 and a small club (under 2000) at level 0.
          ReputationPerLevel = 2000
          // A level costs about a month of a middling top-flight club's sponsorship; the fifth costs five of them.
          LevelCost = 1_500_000m<eur>
          // Upkeep of a whole level a week is about a squad player's wage.
          UpkeepPerLevelPerWeek = 4_000m<eur>
          // Each level is worth 8% more growth: a level-5 centre grows players about a quarter faster than neutral.
          TrainingGrowthPerLevel = 0.08
          // Each academy level adds 3% to the potential of its intake.
          AcademyPotentialPerLevel = 0.03
          // A level-2 network covers its confederation; only a level-4 network covers the world.
          ScoutingRegionalLevel = 2
          ScoutingGlobalLevel = 4
          // With no network a club misreads a player by up to 12 points; each level removes 2.
          ScoutingBaseError = 12
          ScoutingErrorPerLevel = 2 }

    let validate (config: InfrastructureConfig) : string list =
        [ if config.MaxLevel < 1 then
              yield "WorldEngine.Infrastructure.MaxLevel must be >= 1"
          if config.NeutralLevel < 0 || config.NeutralLevel > config.MaxLevel then
              yield "WorldEngine.Infrastructure.NeutralLevel must be in [0, MaxLevel]"
          if config.ReputationPerLevel <= 0 then
              yield "WorldEngine.Infrastructure.ReputationPerLevel must be > 0"
          if config.LevelCost < Money.zero || config.UpkeepPerLevelPerWeek < Money.zero then
              yield "WorldEngine.Infrastructure costs must be >= 0"
          if config.TrainingGrowthPerLevel < 0.0 || config.AcademyPotentialPerLevel < 0.0 then
              yield "WorldEngine.Infrastructure effects per level must be >= 0"
          if float config.NeutralLevel * config.TrainingGrowthPerLevel >= 1.0 then
              yield "WorldEngine.Infrastructure.TrainingGrowthPerLevel must leave level 0 some growth"
          if float config.NeutralLevel * config.AcademyPotentialPerLevel >= 1.0 then
              yield "WorldEngine.Infrastructure.AcademyPotentialPerLevel must leave level 0 some potential"
          if
              config.ScoutingRegionalLevel < 0
              || config.ScoutingGlobalLevel < config.ScoutingRegionalLevel
          then
              yield "WorldEngine.Infrastructure scouting reach levels must satisfy 0 <= regional <= global"
          if config.ScoutingBaseError < 0 || config.ScoutingErrorPerLevel < 0 then
              yield "WorldEngine.Infrastructure scouting errors must be >= 0" ]

/// What building seats and roofs costs, how long it takes, and when a club run by the computer builds.
type StadiumConfig =
    {
        /// Share of its support a generated club can seat, so good days sell out and more seats have a use.
        StartingShare: float
        /// Euros per seat by the tier it stands in, bottom first; the last entry serves every tier above.
        SeatCostByTier: Money list
        RoofCostPerSeat: Money
        /// Design, permits and a site kept safe beside a pitch in use: paid once per work, whatever its size.
        SiteCost: Money
        /// Land, roads and services of a new ground, on top of building it.
        NewGroundCost: Money
        /// How many seats a new ground offers for each seat of the old one.
        NewGroundGrowth: float
        /// Designs the architects put in front of the board at a time.
        NewGroundDesigns: int
        SetupDays: int
        /// Days for a work of one million euros; the time grows with the square root of the cost.
        DaysPerRootMillion: float
        /// A computer-run club adds seats when an ordinary crowd would fill this share of its ground.
        CrowdedShare: float
        /// Such a club spends at most this share of the cash above its reserve on one work.
        CashShare: float
    }

module StadiumConfig =

    let defaults =
        { // An ordinary crowd is 0.70 of support, so a ground starts about four fifths full.
          StartingShare = 0.85
          // Lower tiers stand on the ground; each tier above pays for its own columns, stairs and concourse.
          SeatCostByTier = [ 1_900m<eur>; 4_200m<eur>; 6_500m<eur> ]
          // A roof's girders and columns cost about half a lower-tier seat for each seat they cover.
          RoofCostPerSeat = 1_100m<eur>
          // A quarter of the smallest extension, so many small works cost more than one planned well.
          SiteCost = 750_000m<eur>
          // Moving has to cost clearly more than extending, or no club would ever keep its old ground.
          NewGroundCost = 25_000_000m<eur>
          // A club moves to grow: a third more seats is a step it can fill within a few good seasons.
          NewGroundGrowth = 1.35
          // Enough to choose from, few enough to compare on one screen.
          NewGroundDesigns = 3
          // Two months of tenders and permits before the first machine arrives.
          SetupDays = 45
          // Thirty million take about a year and a large new ground about two and a half: bigger sites get more crews.
          DaysPerRootMillion = 55.0
          // Above this, half of the home matches already turn people away.
          CrowdedShare = 0.97
          // The rest of the cash stays for wages and transfers.
          CashShare = 0.6 }

    let validate (config: StadiumConfig) : string list =
        [ if config.StartingShare <= 0.0 then
              yield "WorldEngine.Stadium.StartingShare must be > 0"
          if
              config.SeatCostByTier.IsEmpty
              || config.SeatCostByTier |> List.exists (fun cost -> cost < Money.zero)
          then
              yield "WorldEngine.Stadium.SeatCostByTier must be a non-empty list of amounts >= 0"
          if
              config.RoofCostPerSeat < Money.zero
              || config.SiteCost < Money.zero
              || config.NewGroundCost < Money.zero
          then
              yield "WorldEngine.Stadium costs must be >= 0"
          if config.NewGroundGrowth < 1.0 then
              yield "WorldEngine.Stadium.NewGroundGrowth must be >= 1"
          if config.NewGroundDesigns < 1 then
              yield "WorldEngine.Stadium.NewGroundDesigns must be >= 1"
          if config.SetupDays < 0 || config.DaysPerRootMillion < 0.0 then
              yield "WorldEngine.Stadium days must be >= 0"
          if config.CrowdedShare <= 0.0 || config.CashShare < 0.0 || config.CashShare > 1.0 then
              yield "WorldEngine.Stadium.CrowdedShare must be > 0 and CashShare in [0, 1]" ]

/// Sponsorship as a contract: signed at a value read from the club's standing, paid weekly, and renegotiated only when
/// it runs out, so a club's rise or fall reaches its shirt money seasons later.
type SponsorConfig =
    {
        /// Seasons a deal runs.
        DealSeasons: int
    }

module SponsorConfig =

    let defaults =
        { // Three seasons is the usual length of a shirt deal.
          DealSeasons = 3 }

    let validate (config: SponsorConfig) : string list =
        [ if config.DealSeasons < 1 then
              yield "WorldEngine.Sponsor.DealSeasons must be >= 1" ]

/// The stages of financial control a club in debt passes through, each a share of the debt its board allows
/// (BoardPolicy.MaximumDebt). Administration, the last stage, keeps its own insolvency rule.
type FinanceControlConfig =
    {
        /// Debt share from which the board is alerted.
        AlertDebtShare: float
        /// Debt share from which the wage bill may not grow.
        WageCapDebtShare: float
        /// Debt share from which the club may not register new players.
        EmbargoDebtShare: float
        /// Share of a stage's threshold the debt must fall below before the stage is lifted.
        RecoveryShare: float
    }

module FinanceControlConfig =

    let defaults =
        { // Half the allowed debt is when a board starts asking questions.
          AlertDebtShare = 0.5
          // Three quarters: the wage bill is frozen before the debt reaches the limit.
          WageCapDebtShare = 0.75
          // At the limit the club is barred from registering players, the line Finance.inCrisis draws.
          EmbargoDebtShare = 1.0
          // A stage lifts only once the debt is a fifth under its line, so a club does not flicker in and out.
          RecoveryShare = 0.8 }

    let validate (config: FinanceControlConfig) : string list =
        [ if
              not (
                  config.AlertDebtShare > 0.0
                  && config.AlertDebtShare <= config.WageCapDebtShare
                  && config.WageCapDebtShare <= config.EmbargoDebtShare
              )
          then
              yield "WorldEngine.FinanceControl shares must satisfy 0 < alert <= wage cap <= embargo"
          if config.RecoveryShare <= 0.0 || config.RecoveryShare > 1.0 then
              yield "WorldEngine.FinanceControl.RecoveryShare must be in (0, 1]" ]

/// The career world's rules: calendar, squad shape, economy, market, population, people and scouting. A reference
/// record, since every system receives it and a struct of this size would be copied on each call.
type WorldEngineConfig =
    { MinSquad: int
      MaxSquad: int
      SeasonStartMonth: int
      SeasonStartDay: int
      LeagueStartMonth: int
      LeagueStartDay: int
      LeagueEndMonth: int
      LeagueEndDay: int
      WinterBreakStartMonth: int
      WinterBreakStartDay: int
      WinterBreakEndMonth: int
      WinterBreakEndDay: int
      InsolvencyWageYears: float
      LedgerRetentionDays: int
      FinanceEventsKept: int
      FinanceArchiveMonths: int
      MatchExecutionsKept: int
      InboxKept: int
      RestBelowCondition: int
      CupMidweekDay: System.DayOfWeek
      ContinentalMidweekDay: System.DayOfWeek
      CupRoundGapDays: int
      TwoLegGapDays: int
      NationalCupStartMonth: int
      NationalCupStartDay: int
      ContinentalStartMonth: int
      ContinentalStartDay: int
      NationalTeams: NationalTeamConfig
      Economy: EconomyConfig
      Market: MarketConfig
      Population: PopulationConfig
      Agenda: AgendaConfig
      Reputation: ReputationConfig
      Board: BoardConfig
      People: PeopleConfig
      Rivalry: RivalryConfig
      Memory: ManagerMemoryConfig
      Character: ManagerCharacterConfig
      Situations: WorldSituationConfig
      Scouting: ScoutingConfig
      Identity: IdentityConfig
      Infrastructure: InfrastructureConfig
      Stadium: StadiumConfig
      Sponsor: SponsorConfig
      FinanceControl: FinanceControlConfig }

module WorldEngineConfig =

    let defaults =
        { // Below 18 a club cannot cover injuries and suspensions with a full matchday squad.
          MinSquad = 18
          // Above 40 a squad is no longer a playing group. The transfer market now trims clubs to TargetSquadMax (32)
          // at each window, so a squad past 40 is a defect rather than a normal market outcome.
          MaxSquad = 40
          // Must match SeasonPhase.runEndOfSeason, which rolls the calendar on 1 July.
          SeasonStartMonth = 7
          SeasonStartDay = 1
          // A month after the roll leaves room for the summer break and preseason before the first round.
          LeagueStartMonth = 8
          LeagueStartDay = 1
          // June stays free, so the season roll never shares a day with a final league round.
          LeagueEndMonth = 5
          LeagueEndDay = 31
          // The Christmas and New Year gap: no league round is scheduled inside it.
          WinterBreakStartMonth = 12
          WinterBreakStartDay = 22
          WinterBreakEndMonth = 1
          WinterBreakEndDay = 8
          // Income now covers wages, so a club half a year of wages in the red has lost the budget it can recover within a
          // season; a full year would only flag clubs already past any realistic path back.
          InsolvencyWageYears = 0.5
          // The finance page shows recent detail; three months also covers a dispute about a recent payment.
          LedgerRetentionDays = 90
          // Each weekly wage writes two events, about 104 a season, so this keeps roughly two seasons of them.
          FinanceEventsKept = 200
          // Twenty seasons of monthly totals for history screens; older months are no longer shown.
          FinanceArchiveMonths = 240
          // Three seasons of user matches are enough for replays; older executions are no longer reachable.
          MatchExecutionsKept = 120
          // Read history beyond a season is noise in the inbox; pending actions are kept whatever their age.
          InboxKept = 300
          // Under 65 condition a player's sessions cost more than they build; the bulk "rest the tired" rule
          // sends everyone below it to rest.
          RestBelowCondition = 65
          // Saturdays belong to the league, so domestic cup rounds take the midweek slot.
          CupMidweekDay = System.DayOfWeek.Wednesday
          // Tuesday keeps continental ties off the domestic cup's night, so one club rarely has both on the same evening.
          ContinentalMidweekDay = System.DayOfWeek.Tuesday
          // Two weeks between rounds of one cup lets a squad recover from the previous round.
          CupRoundGapDays = 14
          // A week between legs is the usual rhythm of a two-legged tie.
          TwoLegGapDays = 7
          // The cup opens a month into the league, after the opening rounds have settled the calendar.
          NationalCupStartMonth = 9
          NationalCupStartDay = 1
          // Continental cups open on the same date as domestic ones so the two draw from the same early weeks.
          ContinentalStartMonth = 9
          ContinentalStartDay = 1
          NationalTeams = NationalTeamConfig.defaults
          Economy = EconomyConfig.defaults
          Market = MarketConfig.defaults
          Population = PopulationConfig.defaults
          Agenda = AgendaConfig.defaults
          Reputation = ReputationConfig.defaults
          Board = BoardConfig.defaults
          People = PeopleConfig.defaults
          Rivalry = RivalryConfig.defaults
          Memory = ManagerMemoryConfig.defaults
          Character = ManagerCharacterConfig.defaults
          Situations = WorldSituationConfig.defaults
          Scouting = ScoutingConfig.defaults
          Identity = IdentityConfig.defaults
          Infrastructure = InfrastructureConfig.defaults
          Stadium = StadiumConfig.defaults
          Sponsor = SponsorConfig.defaults
          FinanceControl = FinanceControlConfig.defaults }

    // February is capped at 28 so a calendar date is valid in every year, leap or not.
    let private isMonthDay (month: int) (day: int) =
        let longestDay =
            match month with
            | 2 -> 28
            | 4
            | 6
            | 9
            | 11 -> 30
            | _ -> 31

        month >= 1 && month <= 12 && day >= 1 && day <= longestDay

    // Ordering is taken from the season start, so a window that crosses 1 January still compares correctly.
    let private position (config: WorldEngineConfig) (month: int) (day: int) =
        let shifted =
            if month < config.SeasonStartMonth then
                month + 12
            else
                month

        shifted * 100 + day

    let validate (config: WorldEngineConfig) : string list =
        let calendarValid =
            isMonthDay config.SeasonStartMonth config.SeasonStartDay
            && isMonthDay config.LeagueStartMonth config.LeagueStartDay
            && isMonthDay config.LeagueEndMonth config.LeagueEndDay
            && isMonthDay config.WinterBreakStartMonth config.WinterBreakStartDay
            && isMonthDay config.WinterBreakEndMonth config.WinterBreakEndDay

        [ yield! EconomyConfig.validate config.Economy
          yield! MarketConfig.validate config.Market
          yield! PopulationConfig.validate config.Population
          yield! AgendaConfig.validate config.Agenda
          yield! ReputationConfig.validate config.Reputation
          yield! BoardConfig.validate config.Board
          yield! PeopleConfig.validate config.People
          yield! RivalryConfig.validate config.Rivalry
          yield! ManagerMemoryConfig.validate config.Memory
          yield! ManagerCharacterConfig.validate config.Character
          yield! WorldSituationConfig.validate config.Situations
          yield! ScoutingConfig.validate config.Scouting
          yield! IdentityConfig.validate config.Identity
          yield! InfrastructureConfig.validate config.Infrastructure
          yield! StadiumConfig.validate config.Stadium
          yield! SponsorConfig.validate config.Sponsor
          yield! FinanceControlConfig.validate config.FinanceControl
          yield! NationalTeamConfig.validate config.NationalTeams
          if config.RestBelowCondition < 1 || config.RestBelowCondition > 100 then
              yield "WorldEngine.RestBelowCondition must be in [1, 100]"
          if config.MinSquad < 11 then
              yield "WorldEngine.MinSquad must be >= 11"
          if config.MaxSquad < config.MinSquad then
              yield "WorldEngine.MaxSquad must be >= WorldEngine.MinSquad"
          if config.SeasonStartMonth < 1 || config.SeasonStartMonth > 12 then
              yield "WorldEngine.SeasonStartMonth must be in [1, 12]"
          if config.SeasonStartDay < 1 || config.SeasonStartDay > 28 then
              yield "WorldEngine.SeasonStartDay must be in [1, 28]"
          if not calendarValid then
              yield "WorldEngine league and winter break dates must be real month and day pairs"
          if calendarValid then
              let start = position config config.LeagueStartMonth config.LeagueStartDay
              let finish = position config config.LeagueEndMonth config.LeagueEndDay

              let breakStart =
                  position config config.WinterBreakStartMonth config.WinterBreakStartDay

              let breakEnd = position config config.WinterBreakEndMonth config.WinterBreakEndDay
              let seasonStart = position config config.SeasonStartMonth config.SeasonStartDay

              if start < seasonStart then
                  yield "WorldEngine.LeagueStart must not precede the season start"

              if finish < start then
                  yield "WorldEngine.LeagueEnd must not precede WorldEngine.LeagueStart"

              if finish >= seasonStart + 1200 then
                  yield "WorldEngine.LeagueEnd must fall before the next season start"

              if breakEnd < breakStart || breakStart < start || breakEnd > finish then
                  yield "WorldEngine winter break must start and end inside the league window"
          if config.InsolvencyWageYears <= 0.0 then
              yield "WorldEngine.InsolvencyWageYears must be > 0"
          // Crisis must come before insolvency: the crisis debt line, in income, has to sit above the insolvency line
          // reached by a club that spends its full wage share of income.
          if
              config.Economy.DebtLimitRevenueShare
              >= config.InsolvencyWageYears * config.Economy.WageRevenueRatio
          then
              yield
                  "WorldEngine.Economy.DebtLimitRevenueShare must be below InsolvencyWageYears * WageRevenueRatio, so crisis comes before insolvency"
          if config.LedgerRetentionDays < 1 then
              yield "WorldEngine.LedgerRetentionDays must be >= 1"
          if config.FinanceEventsKept < 1 then
              yield "WorldEngine.FinanceEventsKept must be >= 1"
          if config.FinanceArchiveMonths < 1 then
              yield "WorldEngine.FinanceArchiveMonths must be >= 1"
          if config.MatchExecutionsKept < 1 then
              yield "WorldEngine.MatchExecutionsKept must be >= 1"
          if config.InboxKept < 1 then
              yield "WorldEngine.InboxKept must be >= 1"
          if config.CupRoundGapDays < 1 then
              yield "WorldEngine.CupRoundGapDays must be >= 1"
          if config.TwoLegGapDays < 1 then
              yield "WorldEngine.TwoLegGapDays must be >= 1"
          if
              not (isMonthDay config.NationalCupStartMonth config.NationalCupStartDay)
              || not (isMonthDay config.ContinentalStartMonth config.ContinentalStartDay)
          then
              yield "WorldEngine cup start dates must be real month and day pairs"
          elif calendarValid then
              let seasonStart = position config config.SeasonStartMonth config.SeasonStartDay

              let nationalStart =
                  position config config.NationalCupStartMonth config.NationalCupStartDay

              let continentalStart =
                  position config config.ContinentalStartMonth config.ContinentalStartDay

              if nationalStart < seasonStart || nationalStart >= seasonStart + 1200 then
                  yield "WorldEngine.NationalCupStart must fall inside the season"

              if continentalStart < seasonStart || continentalStart >= seasonStart + 1200 then
                  yield "WorldEngine.ContinentalStart must fall inside the season" ]

/// The whole world's rules as one value inside BalanceConfig, so a mod or a career override reaches every world
/// system through the WorldContext the scheduler builds each day.
type WorldConfig =
    {
        /// The rules of the career world: calendar, economy, market, population, people and scouting.
        Engine: WorldEngineConfig
        /// The rules of the stories, board pressure and job market the world writes from what happened.
        Pulse: WorldPulseConfig
    }

module WorldConfig =

    let defaults =
        { Engine = WorldEngineConfig.defaults
          Pulse = WorldPulseConfig.defaults }

    let validate (config: WorldConfig) : string list =
        [ yield! WorldEngineConfig.validate config.Engine
          yield! WorldPulseConfig.validate config.Pulse ]
