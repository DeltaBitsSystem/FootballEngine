namespace FootballEngine

/// Euros. A unit of measure, so money cannot be added to a ratio or a count by mistake and costs nothing at run time.
[<Measure>]
type eur

type Money = decimal<eur>

module Money =
    let zero: Money = 0m<eur>

    let ofDecimal (amount: decimal) : Money =
        LanguagePrimitives.DecimalWithMeasure amount

    let toDecimal (amount: Money) : decimal = decimal amount
    let toFloat (amount: Money) : float = float (decimal amount)
