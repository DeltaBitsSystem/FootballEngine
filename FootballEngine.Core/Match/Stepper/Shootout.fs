namespace FootballEngine.Core.Match

/// The law of kicks from the penalty mark (Law 10.3) over the shootout book: who kicks next and when it is over.
/// The kicks themselves are penalty restarts played by the players.
module Shootout =

    /// The side that has kicked fewer goes next; at equal kicks the home side opens the round.
    let nextSide (book: ShootoutBook) : ClubSide =
        if book.HomeKicks <= book.AwayKicks then
            ClubSide.Home
        else
            ClubSide.Away

    /// Over when one side cannot be caught with the kicks it has left in the first rounds, or, once those are
    /// taken, when a sudden-death round ends with the sides apart.
    let decided (rounds: int) (book: ShootoutBook) : bool =
        if book.HomeKicks < rounds || book.AwayKicks < rounds then
            let homeLeft = rounds - book.HomeKicks
            let awayLeft = rounds - book.AwayKicks

            book.HomeGoals + homeLeft < book.AwayGoals
            || book.AwayGoals + awayLeft < book.HomeGoals
        else
            book.HomeKicks = book.AwayKicks && book.HomeGoals <> book.AwayGoals
