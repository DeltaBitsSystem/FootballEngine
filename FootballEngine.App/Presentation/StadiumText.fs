namespace FootballEngine

open FootballEngine.Domain

/// The words for building on a club's ground.
module StadiumText =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let seats (count: int) =
        let digits = count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)

        if Localization.active () = Locale.Es then
            digits.Replace(',', '.')
        else
            digits

    let side (value: StandSide) =
        match value with
        | MainStand -> es' "platea principal" "main stand"
        | OppositeStand -> es' "platea opuesta" "opposite stand"
        | LeftEnd -> es' "cabecera izquierda" "left end"
        | RightEnd -> es' "cabecera derecha" "right end"

    let work (value: StadiumWork) =
        match value with
        | ExtendStand stand -> es' $"Ampliar la {side stand}" $"Extend the {side stand}"
        | RoofStand stand -> es' $"Techar la {side stand}" $"Roof the {side stand}"
        | CloseCorners -> es' "Cerrar las esquinas" "Close the corners"
        | MoveTo _ -> es' "Estadio nuevo" "New stadium"

    let days (count: int) =
        if count < 60 then
            es' $"{count} días" $"{count} days"
        else
            let months = int (System.Math.Round(float count / 30.4))
            es' $"{months} meses" $"{months} months"

    let refusal (value: StadiumRefusal) =
        match value with
        | StadiumRefusal.WorksUnderWay -> es' "Ya hay una obra en marcha" "Works are already under way"
        | StadiumRefusal.NotOnOffer -> es' "Esa obra ya no está disponible" "That work is no longer on offer"
        | StadiumRefusal.ShortOf missing -> es' $"Faltan {Formatters.money missing}" $"{Formatters.money missing} short"
        | StadiumRefusal.Embargoed -> es' "Las finanzas del club están intervenidas" "The club is under an embargo"

    /// Subject and body of the message sent the day a work opens.
    let opened (club: string) (value: StadiumWork) (capacity: int) =
        match value with
        | MoveTo _ ->
            es' $"{club} estrena estadio" $"{club} move into a new home",
            es'
                $"Se abrieron las puertas del estadio nuevo: {seats capacity} lugares. El próximo partido de local ya se juega ahí."
                $"The new stadium has opened its gates: {seats capacity} seats. The next home match is played there."
        | _ ->
            es' "Terminó la obra del estadio" "The stadium works are finished",
            es'
                $"{work value}: listo. El estadio queda con {seats capacity} lugares desde el próximo partido de local."
                $"{work value}: done. The ground holds {seats capacity} from the next home match."
