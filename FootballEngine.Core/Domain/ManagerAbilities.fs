namespace FootballEngine.Domain

open System
open FootballEngine

/// Where an ability stands: its level and the points that take it to the next one.
type AbilityStanding =
    {
        Level: int
        /// Points earned towards the next level.
        Have: int
        /// Points the next level needs; zero at the top.
        Need: int
    }

/// The manager's abilities: how deeds become levels, and the one thing each level changes in the game.
module ManagerAbilities =

    let all =
        [ ManagerAbility.ReadingTheGame
          ManagerAbility.YouthDevelopment
          ManagerAbility.ManManagement
          ManagerAbility.Recruitment
          ManagerAbility.Negotiation ]

    let private firstPoints (config: ManagerCharacterConfig) (ability: ManagerAbility) : int =
        match ability with
        | ManagerAbility.ReadingTheGame -> config.ReadingPoints
        | ManagerAbility.YouthDevelopment -> config.YouthPoints
        | ManagerAbility.ManManagement -> config.PeoplePoints
        | ManagerAbility.Recruitment -> config.RecruitmentPoints
        | ManagerAbility.Negotiation -> config.NegotiationPoints

    /// Points that take `ability` from `level` to the next one.
    let pointsFrom (config: ManagerCharacterConfig) (ability: ManagerAbility) (level: int) : int =
        float (firstPoints config ability)
        * (1.0 + float (level - 1) * config.AbilityPointsStep)
        |> Math.Ceiling
        |> int

    let standingOf (config: ManagerCharacterConfig) (ability: ManagerAbility) (points: int) : AbilityStanding =
        let rec climb level left =
            let need = pointsFrom config ability level

            if level >= config.AbilityMaxLevel then
                { Level = level; Have = 0; Need = 0 }
            elif left < need then
                { Level = level
                  Have = left
                  Need = need }
            else
                climb (level + 1) (left - need)

        climb 1 points

    let standing (config: ManagerCharacterConfig) (character: ManagerCharacter) (ability: ManagerAbility) =
        character.Points
        |> Map.tryFind ability
        |> Option.defaultValue 0
        |> standingOf config ability

    let level (config: ManagerCharacterConfig) (gs: GameState) (ability: ManagerAbility) : int =
        (standing config gs.Manager ability).Level

    let private perLevel (config: ManagerCharacterConfig) (ability: ManagerAbility) : float =
        match ability with
        | ManagerAbility.ReadingTheGame -> config.ReadingPerLevel
        | ManagerAbility.YouthDevelopment -> config.YouthGrowthPerLevel
        | ManagerAbility.ManManagement -> config.ShieldPerLevel
        | ManagerAbility.Recruitment -> config.RecruitmentPerLevel
        | ManagerAbility.Negotiation -> config.NegotiationPerLevel

    /// What an ability changes at a level, as a share of the plain figure; nothing at the first level.
    let effectAt (config: ManagerCharacterConfig) (ability: ManagerAbility) (level: int) : float =
        perLevel config ability * float (level - 1)

    let effect (config: ManagerCharacterConfig) (gs: GameState) (ability: ManagerAbility) : float =
        effectAt config ability (level config gs ability)

    /// The share of the doubt in the report on the next rival that is left.
    let reportDoubt config gs =
        1.0 - effect config gs ManagerAbility.ReadingTheGame

    /// What the training of the club's young players is multiplied by.
    let youthGrowth config gs =
        1.0 + effect config gs ManagerAbility.YouthDevelopment

    /// The share of a morale loss he causes that reaches the player.
    let shield config gs =
        1.0 - effect config gs ManagerAbility.ManManagement

    /// The share of the doubt about a player that is left.
    let playerDoubt config gs =
        1.0 - effect config gs ManagerAbility.Recruitment

    /// The share he pays of the wages and prices he is asked.
    let bargain config gs =
        1.0 - effect config gs ManagerAbility.Negotiation

    /// Writes one deed: a point for the ability it teaches and the evidence of it. The point that completes a level is
    /// told to him the same day, so he can tie the level to what he had just done.
    let learn (config: ManagerCharacterConfig) (date: DateTime) (kind: ManagerDeedKind) (gs: GameState) : GameState =
        let ability = ManagerDeed.ability kind
        let character = gs.Manager
        let before = level config gs ability

        let deed =
            { Date = date
              Club = gs.UserClubId
              Kind = kind }

        let learnt =
            { gs with
                Manager =
                    { character with
                        Points =
                            character.Points
                            |> Map.change ability (fun points -> Some(1 + Option.defaultValue 0 points))
                        Deeds = deed :: character.Deeds } }

        let after = level config learnt ability

        if after > before then
            learnt
            |> GameState.addInboxMessage (
                Inbox.create
                    date
                    (InboxContent.Character(CharacterNote.AbilityRaised(ability, after)))
                    InboxMessageCategory.Development
                    false
            )
        else
            learnt

    /// The deeds behind an ability, newest first.
    let deedsOf (character: ManagerCharacter) (ability: ManagerAbility) : ManagerDeed list =
        character.Deeds |> List.filter (fun d -> ManagerDeed.ability d.Kind = ability)
