namespace FootballEngine.Domain

open FootballEngine

open System

module Career =

    let dismiss (date: DateTime) (reason: string) (staffId: StaffId) (gs: GameState) : GameState =
        match gs.Staff |> Map.tryFind staffId, GameState.userManager gs with
        | Some staff, Some current when current.Id = staffId ->
            let clubId = staff.Contract |> Option.map _.ClubId

            { gs with
                Staff =
                    gs.Staff
                    |> Map.add
                        staffId
                        { staff with
                            Contract = None
                            Status = Unemployed }
                CareerHistory =
                    match clubId with
                    | Some id -> ManagerDismissed(date, id, reason) :: gs.CareerHistory
                    | None -> gs.CareerHistory }
        | _ -> gs

    let resign (date: DateTime) (staffId: StaffId) (gs: GameState) : GameState =
        match gs.Staff |> Map.tryFind staffId with
        | Some staff ->
            match staff.Contract with
            | Some contract ->
                { gs with
                    Staff =
                        gs.Staff
                        |> Map.add
                            staffId
                            { staff with
                                Contract = None
                                Status = Unemployed }
                    CareerHistory = ManagerResigned(date, contract.ClubId) :: gs.CareerHistory }
            | None -> gs
        | None -> gs

    let hire
        (date: DateTime)
        (staffId: StaffId)
        (clubId: ClubId)
        (salary: Money)
        (expiryYear: int)
        (gs: GameState)
        : Result<GameState, string> =
        match gs.Staff |> Map.tryFind staffId, gs.Clubs |> Map.tryFind clubId with
        | Some staff, Some _ when staff.Contract.IsNone ->
            Ok
                { gs with
                    Staff =
                        gs.Staff
                        |> Map.add
                            staffId
                            { staff with
                                Contract =
                                    Some
                                        { ClubId = clubId
                                          Salary = salary
                                          ExpiryYear = expiryYear }
                                Status = Active }
                    CareerHistory = ManagerHired(date, clubId) :: gs.CareerHistory }
        | Some _, Some _ -> Error "Manager is already employed"
        | None, _ -> Error "Manager does not exist"
        | _, None -> Error "Club does not exist"
