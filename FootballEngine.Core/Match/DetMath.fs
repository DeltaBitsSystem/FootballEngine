namespace FootballEngine.Core.Match

open System

/// The transcendental functions a match uses, written with only the operations IEEE 754 rounds the same on every
/// machine (+, -, *, /, sqrt) and no fused multiply-add. The runtime's own `exp`, `sin` and the rest call the
/// platform's C library, which differs between Linux, Windows and macOS in the last bits, and a match amplifies the
/// last bits into a different game. Auto-opened in the match namespace, so these shadow FSharp.Core's.
///
/// Accuracy is a few units in the last place over the ranges a match uses; reproducibility, not the last bit, is the
/// point.
[<AutoOpen>]
module DetMath =

    let private ln2Hi = 6.93147180369123816490e-01
    let private ln2Lo = 1.90821492927058770002e-10
    let private invLn2 = 1.44269504088896338700e+00
    let private halfPi = 1.57079632679489655800e+00
    let private pi = 3.14159265358979311600e+00

    // pi / 2 split in three so that k * part is exact for |k| < 2^20.
    let private pio2a = 1.57079632673412561417e+00
    let private pio2b = 6.07710050650619224932e-11
    let private pio2c = 2.02226624879595063154e-21

    // 2^(j/64) and, for c = 1 + (i + 1/2) / 64, 1/c rounded and -log of that rounded value: computed in decimal and
    // written out, so the tables are the same bits on every machine.
    let private expTable =
        [| 1.0
           1.0108892860517005
           1.0218971486541166
           1.0330248790212284
           1.0442737824274138
           1.0556451783605572
           1.0671404006768237
           1.0787607977571199
           1.0905077326652577
           1.102382583307841
           1.1143867425958924
           1.1265216186082418
           1.1387886347566916
           1.1511892299529827
           1.1637248587775775
           1.1763969916502812
           1.189207115002721
           1.202156731452703
           1.215247359980469
           1.22848053610687
           1.241857812073484
           1.255380757024691
           1.2690509571917332
           1.2828700160787783
           1.2968395546510096
           1.3109612115247644
           1.3252366431597413
           1.339667524053303
           1.3542555469368927
           1.3690024229745905
           1.383909881963832
           1.3989796725383112
           1.4142135623730951
           1.42961333839197
           1.4451808069770467
           1.460917794180647
           1.4768261459394993
           1.4929077282912648
           1.5091644275934228
           1.5255981507445384
           1.5422108254079407
           1.559004400237837
           1.5759808451078865
           1.593142151342267
           1.6104903319492543
           1.6280274218573478
           1.645755478153965
           1.6636765803267364
           1.681792830507429
           1.7001063537185235
           1.718619298122478
           1.7373338352737062
           1.7562521603732995
           1.7753764925265212
           1.7947090750031072
           1.8142521755003989
           1.8340080864093424
           1.8539791250833855
           1.8741676341103
           1.8945759815869656
           1.9152065613971474
           1.9360617934922943
           1.9571441241754002
           1.978456026387951 |]

    let private logInverse =
        [| 0.9922480620155039
           0.9770992366412213
           0.9624060150375939
           0.9481481481481482
           0.9343065693430657
           0.920863309352518
           0.9078014184397163
           0.8951048951048951
           0.8827586206896552
           0.8707482993197279
           0.8590604026845637
           0.847682119205298
           0.8366013071895425
           0.8258064516129032
           0.8152866242038217
           0.8050314465408805
           0.7950310559006211
           0.7852760736196319
           0.7757575757575758
           0.7664670658682635
           0.757396449704142
           0.7485380116959064
           0.7398843930635838
           0.7314285714285714
           0.7231638418079096
           0.7150837988826816
           0.7071823204419889
           0.6994535519125683
           0.6918918918918919
           0.6844919786096256
           0.6772486772486772
           0.6701570680628273
           0.6632124352331606
           0.6564102564102564
           0.649746192893401
           0.6432160804020101
           0.6368159203980099
           0.6305418719211823
           0.624390243902439
           0.6183574879227053
           0.6124401913875598
           0.6066350710900474
           0.6009389671361502
           0.5953488372093023
           0.5898617511520737
           0.5844748858447488
           0.579185520361991
           0.5739910313901345
           0.5688888888888889
           0.5638766519823789
           0.5589519650655022
           0.5541125541125541
           0.5493562231759657
           0.5446808510638298
           0.540084388185654
           0.5355648535564853
           0.5311203319502075
           0.5267489711934157
           0.5224489795918368
           0.5182186234817814
           0.5140562248995983
           0.5099601593625498
           0.5059288537549407
           0.5019607843137255 |]

    let private logTable =
        [| 0.007782140442054963
           0.023167059281534418
           0.03831886430213666
           0.05324451451881224
           0.06795066190850778
           0.08244366921107454
           0.09672962645855114
           0.11081436634029011
           0.12470347850095725
           0.1384023228591192
           0.151916042025842
           0.16524957289530717
           0.17840765747281825
           0.19139485299962947
           0.20421554142869083
           0.2168739383006143
           0.2293741010648459
           0.24171993688714513
           0.25391520998096345
           0.2659635484971379
           0.2778684510034563
           0.2896332925830427
           0.30126133057816185
           0.3127557100038969
           0.324119468654212
           0.3353555419211378
           0.3464667673462086
           0.3574558889218038
           0.36832556115870757
           0.3790783529349695
           0.38971675114002524
           0.40024316412701266
           0.4106599249852683
           0.42096929464412963
           0.43117346481837143
           0.4412745608048752
           0.4512746441394586
           0.46117571512217015
           0.470979715218791
           0.48068852934575196
           0.4903039880451939
           0.49982786955644926
           0.5092619017898079
           0.5186077642080457
           0.5278670896208424
           0.5370414658968837
           0.5461324375981356
           0.5551415075405016
           0.564070138284803
           0.5729197535617854
           0.5816917396346225
           0.5903874466021763
           0.5990081896460834
           0.6075552502245418
           0.616029877215514
           0.6244332880118936
           0.6327666695710378
           0.6410311794209312
           0.6492279466251097
           0.65735807270836
           0.6654226325450905
           0.6734226752121667
           0.6813592248079031
           0.689233281238809 |]

    let private ln2Over64Hi = 0.010830417275428772
    let private ln2Over64Lo = 7.420820373486988e-09
    let private sixtyFourOverLn2 = 92.33248261689366

    let inline private scaleByPowerOfTwo (x: float) (k: int) =
        // 2^k built from its bits; two steps keep both factors normal across the whole exponent range of exp.
        let half = k / 2
        let a = BitConverter.Int64BitsToDouble(int64 (half + 1023) <<< 52)
        let b = BitConverter.Int64BitsToDouble(int64 (k - half + 1023) <<< 52)
        x * a * b

    /// e^x: x = (64k + j) ln2 / 64 + r with |r| <= ln2 / 128, so e^x = 2^k 2^(j/64) e^r and a fifth-degree
    /// polynomial in r is exact to well under 1e-16.
    let exp (x: float) : float =
        if Double.IsNaN x then
            x
        elif x > 709.0 then
            Double.PositiveInfinity
        elif x < -745.0 then
            0.0
        else
            let n = int (Math.Floor(x * sixtyFourOverLn2 + 0.5))
            let fn = float n
            let r = (x - fn * ln2Over64Hi) - fn * ln2Over64Lo
            let j = n &&& 63
            let k = (n - j) / 64

            let p =
                r * (1.0 + r * (0.5 + r * (1.0 / 6.0 + r * (1.0 / 24.0 + r * (1.0 / 120.0)))))

            let t = expTable[j]
            let v = t + t * p

            if k >= -1021 then
                v * BitConverter.Int64BitsToDouble(int64 (k + 1023) <<< 52)
            else
                scaleByPowerOfTwo v k

    /// Natural logarithm.
    let log (x: float) : float =
        if Double.IsNaN x || x < 0.0 then
            Double.NaN
        elif x = 0.0 then
            Double.NegativeInfinity
        elif Double.IsPositiveInfinity x then
            x
        else
            let mutable bits = BitConverter.DoubleToInt64Bits x
            let mutable e = 0

            // Subnormals: bring them into the normal range first.
            if (bits >>> 52) &&& 0x7FFL = 0L then
                bits <- BitConverter.DoubleToInt64Bits(x * 18014398509481984.0)
                e <- -54

            e <- e + int ((bits >>> 52) &&& 0x7FFL) - 1023

            let m =
                BitConverter.Int64BitsToDouble((bits &&& 0x000FFFFFFFFFFFFFL) ||| 0x3FF0000000000000L)

            // m in [1, 2): its top six mantissa bits pick c near it; log m = log c + log (m / c), |m / c - 1| < 1/128.
            let index = int ((bits >>> 46) &&& 63L)
            let r = m * logInverse[index] - 1.0

            let tail =
                r
                * (1.0
                   + r
                     * (-0.5
                        + r * (1.0 / 3.0 + r * (-0.25 + r * (0.2 + r * (-1.0 / 6.0 + r * (1.0 / 7.0)))))))

            let fe = float e
            fe * ln2Hi + (fe * ln2Lo + logTable[index] + tail)

    let inline private sinKernel (r: float) =
        let z = r * r

        r
        * (1.0
           + z
             * (-0.16666666666666666
                + z
                  * (0.0083333333333333332
                     + z
                       * (-0.00019841269841269841
                          + z
                            * (2.7557319223985893e-06
                               + z
                                 * (-2.505210838544172e-08
                                    + z * (1.6059043836821613e-10 + z * (-7.6471637318198164e-13))))))))

    let inline private cosKernel (r: float) =
        let z = r * r

        1.0
        + z
          * (-0.5
             + z
               * (0.041666666666666664
                  + z
                    * (-0.0013888888888888889
                       + z
                         * (2.4801587301587302e-05
                            + z
                              * (-2.7557319223985888e-07
                                 + z
                                   * (2.08767569878681e-09
                                      + z * (-1.1470745597729725e-11 + z * (4.7794773323873853e-14))))))))

    /// x reduced by the nearest multiple of pi / 2: the remainder in [-pi/4, pi/4] and the quadrant.
    let inline private reduce (x: float) : struct (float * int) =
        let k = Math.Floor(x * (2.0 / pi) + 0.5)
        let r = ((x - k * pio2a) - k * pio2b) - k * pio2c
        struct (r, int (int64 k &&& 3L))

    /// Sine and cosine of the same angle.
    let sinCos (x: float) : struct (float * float) =
        if Double.IsNaN x || Double.IsInfinity x then
            struct (Double.NaN, Double.NaN)
        else
            let struct (r, q) = reduce x
            let s = sinKernel r
            let c = cosKernel r

            match q with
            | 0 -> struct (s, c)
            | 1 -> struct (c, -s)
            | 2 -> struct (-s, -c)
            | _ -> struct (-c, s)

    let sin (x: float) : float =
        let struct (s, _) = sinCos x
        s

    let cos (x: float) : float =
        let struct (_, c) = sinCos x
        c

    let tan (x: float) : float =
        let struct (s, c) = sinCos x
        s / c

    // tan(pi / 12) and the atan of 1 / sqrt 3.
    let private tanPi12 = 0.26794919243112270
    let private invSqrt3 = 0.57735026918962576
    let private piOver6 = 0.52359877559829887

    let inline private atanSeries (t: float) =
        let z = t * t

        t
        * (1.0
           + z
             * (-0.33333333333333331
                + z
                  * (0.20000000000000001
                     + z
                       * (-0.14285714285714285
                          + z
                            * (0.1111111111111111
                               + z
                                 * (-0.090909090909090912
                                    + z
                                      * (0.076923076923076927
                                         + z
                                           * (-0.066666666666666666
                                              + z
                                                * (0.058823529411764705
                                                   + z
                                                     * (-0.052631578947368418
                                                        + z
                                                          * (0.047619047619047616
                                                             + z * (-0.043478260869565216 + z * (0.040000000000000001)))))))))))))

    /// Arctangent of a non-negative finite value.
    let private atanPositive (t: float) =
        let inverted = t > 1.0
        let t = if inverted then 1.0 / t else t
        let shifted = t > tanPi12

        let t = if shifted then (t - invSqrt3) / (1.0 + t * invSqrt3) else t

        let a = atanSeries t
        let a = if shifted then piOver6 + a else a
        if inverted then halfPi - a else a

    let atan (x: float) : float =
        if Double.IsNaN x then x
        elif Double.IsPositiveInfinity x then halfPi
        elif Double.IsNegativeInfinity x then -halfPi
        elif x < 0.0 then -(atanPositive -x)
        else atanPositive x

    let atan2 (y: float) (x: float) : float =
        if Double.IsNaN x || Double.IsNaN y then
            Double.NaN
        elif x = 0.0 && y = 0.0 then
            if BitConverter.DoubleToInt64Bits x < 0L then
                (if BitConverter.DoubleToInt64Bits y < 0L then -pi else pi)
            else
                y
        else
            let ax = abs x
            let ay = abs y

            let a =
                if Double.IsInfinity ax || Double.IsInfinity ay then
                    if Double.IsInfinity ax && Double.IsInfinity ay then
                        pi / 4.0
                    elif Double.IsInfinity ay then
                        halfPi
                    else
                        0.0
                elif ay <= ax then
                    atanPositive (ay / ax)
                else
                    halfPi - atanPositive (ax / ay)

            let a = if x < 0.0 then pi - a else a
            if y < 0.0 then -a else a

    let asin (x: float) : float =
        if x > 1.0 || x < -1.0 then
            Double.NaN
        else
            atan2 x (sqrt ((1.0 - x) * (1.0 + x)))

    let acos (x: float) : float =
        if x > 1.0 || x < -1.0 then
            Double.NaN
        else
            atan2 (sqrt ((1.0 - x) * (1.0 + x))) x

    let tanh (x: float) : float =
        if x > 20.0 then
            1.0
        elif x < -20.0 then
            -1.0
        else
            let e = exp (2.0 * x)
            (e - 1.0) / (e + 1.0)

    /// a raised to b. Small whole powers multiply out exactly; the rest go through exp and log.
    let pow (a: float) (b: float) : float =
        if b = 2.0 then
            a * a
        elif b = 1.0 then
            a
        elif b = 0.0 then
            1.0
        elif b = 0.5 then
            sqrt a
        elif b = 3.0 then
            a * a * a
        elif b = -1.0 then
            1.0 / a
        elif a > 0.0 then
            exp (b * log a)
        elif a = 0.0 then
            (if b > 0.0 then 0.0 else Double.PositiveInfinity)
        elif Math.Floor b = b && abs b < 9007199254740992.0 then
            let magnitude = exp (b * log -a)
            if (int64 b &&& 1L) = 1L then -magnitude else magnitude
        else
            Double.NaN

    /// Shadows FSharp.Core's `**` for floats, so every power in a match goes through `pow`.
    let inline ( ** ) (a: float) (b: float) : float = pow a b
