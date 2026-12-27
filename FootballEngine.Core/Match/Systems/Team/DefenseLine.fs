namespace FootballEngine.Core.Match

module DefenseLine =
    /// The defensive line is anchored on the second-deepest outfielder, not
    /// the deepest: one recovering player would drag the whole line toward
    /// his own goal.
    let secondDeepest (world: World) (side: ClubSide) : float<meter> =
        let frame = (MatchWorld.team world side).Frame
        let own = float (MatchMath.ownGoalX side)
        let posX = frame.PosX
        let posY = frame.PosY

        let mutable first = -1
        let mutable second = -1
        let mutable firstDistSq = System.Double.PositiveInfinity
        let mutable secondDistSq = System.Double.PositiveInfinity

        for slot in MatchWorld.activeSlots frame do
            if slot <> 0 then
                let dx = float posX.[slot] - own
                let dy = float posY.[slot]
                let distSq = dx * dx + dy * dy

                if distSq < firstDistSq then
                    second <- first
                    secondDistSq <- firstDistSq
                    first <- slot
                    firstDistSq <- distSq
                elif distSq < secondDistSq then
                    second <- slot
                    secondDistSq <- distSq

        if second < 0 then
            MatchMath.ownGoalX side
        else
            MatchWorld.posX frame second
