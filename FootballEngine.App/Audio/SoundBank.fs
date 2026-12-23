namespace FootballEngine.Client.Audio

open System
open Fenix.Platform

/// The sounds of a match, made from noise and vibrating modes when the first match opens. No recording is used.
type SoundBank =
    {
        Touch: AudioClip
        Strike: AudioClip
        Head: AudioClip
        Gloves: AudioClip
        Bounce: AudioClip
        Post: AudioClip
        Net: AudioClip
        WhistleShort: AudioClip
        WhistleLong: AudioClip
        /// A quiet crowd talking, without an end.
        Murmur: AudioClip
        /// The same crowd singing and shouting, laid over the murmur as the play heats up.
        Roar: AudioClip
        Goal: AudioClip
        Groan: AudioClip
        Applause: AudioClip
    }

module SoundBank =
    let private rate = 48000

    /// Voices of a crowd hold nothing above this rate's half that a distant listener would hear.
    let private crowdRate = 24000

    let private tau = 2.0 * Math.PI

    /// Second-order band-pass: rings at a frequency, narrower the higher its quality.
    [<Struct>]
    type private Resonator =
        { Gain: float
          B1: float
          B2: float
          mutable X1: float
          mutable X2: float
          mutable Y1: float
          mutable Y2: float }

    let private resonator sampleRate frequency quality =
        let w = tau * frequency / float sampleRate
        let alpha = sin w / (2.0 * quality)

        { Gain = alpha / (1.0 + alpha)
          B1 = -2.0 * cos w / (1.0 + alpha)
          B2 = (1.0 - alpha) / (1.0 + alpha)
          X1 = 0.0
          X2 = 0.0
          Y1 = 0.0
          Y2 = 0.0 }

    let private pass (filter: byref<Resonator>) input =
        let output =
            filter.Gain * (input - filter.X2)
            - filter.B1 * filter.Y1
            - filter.B2 * filter.Y2

        filter.X2 <- filter.X1
        filter.X1 <- input
        filter.Y2 <- filter.Y1
        filter.Y1 <- output
        output

    /// Loudest sample at `peak`.
    let private level peak sampleRate (samples: float[]) =
        let loudest = samples |> Array.fold (fun best value -> max best (abs value)) 1e-9

        { SampleRate = sampleRate
          Samples = samples |> Array.map (fun value -> float32 (value * peak / loudest)) }

    let private build seconds (sample: float -> float) =
        Array.init (int (seconds * float rate)) (fun index -> sample (float index / float rate))

    /// Noise through one band.
    let private noise (seed: int) frequency quality =
        let random = Random seed
        let band = [| resonator rate frequency quality |]
        fun () -> pass &band[0] (2.0 * random.NextDouble() - 1.0) * sqrt quality

    /// A body that drops in pitch as it gives: the thud of a ball.
    let private thud high low seconds =
        let phase = ref 0.0

        fun time ->
            phase.Value <-
                phase.Value
                + tau * (low + (high - low) * exp (-time / (0.3 * seconds))) / float rate

            sin phase.Value * exp (-time / seconds)

    let private mix (parts: (float * (float -> float)) list) time =
        parts |> List.sumBy (fun (gain, part) -> gain * part time)

    /// Noise that dies away, a contact between two surfaces.
    let private slap seed frequency quality seconds =
        let source = noise seed frequency quality
        fun time -> source () * exp (-time / seconds)

    let private impact seconds parts =
        build seconds (fun time ->
            // Half a millisecond of attack, and an end that reaches zero.
            min 1.0 (time / 0.0005) * min 1.0 ((seconds - time) / 0.01) * mix parts time)
        |> level 0.9 rate

    /// An aluminium tube has no harmonics: its bending modes stand at these ratios of the lowest.
    let private post () =
        let modes =
            [ 1.0, 0.55, 0.9
              2.76, 1.0, 0.7
              5.40, 0.7, 0.42
              8.93, 0.45, 0.24
              13.34, 0.25, 0.12 ]

        let blow = slap 41 1800.0 0.8 0.006

        impact
            1.6
            [ 1.0,
              fun time ->
                  modes
                  |> List.sumBy (fun (ratio, gain, seconds) ->
                      gain * sin (tau * 262.0 * ratio * time) * exp (-time / (0.5 * seconds)))
              1.4, blow ]

    let private net () =
        let air = noise 51 3200.0 0.7
        let cord = noise 52 900.0 1.2

        build 0.55 (fun time ->
            let swell = (time / 0.05) ** 1.3
            let shape = min swell (exp (-(time - 0.05) / 0.12))
            shape * (air () + 0.6 * cord ()))
        |> level 0.7 rate

    /// Two chambers a little apart in pitch beat against each other, and the pea makes the breath flutter.
    let private whistle seconds =
        let breath = noise 61 4200.0 2.0
        let first = ref 0.0
        let second = ref 0.0

        build seconds (fun time ->
            let flutter = sin (tau * 34.0 * time)
            let press = min 1.0 (time / 0.03) * min 1.0 ((seconds - time) / 0.05)
            let bend = 1.0 - 0.06 * exp (-time / 0.02)
            first.Value <- first.Value + tau * (3650.0 + 55.0 * flutter) * bend / float rate
            second.Value <- second.Value + tau * (3890.0 + 45.0 * flutter) * bend / float rate

            press
            * (0.75 + 0.25 * flutter)
            * (sin first.Value + 0.8 * sin second.Value + 0.35 * breath ()))
        |> level 0.6 rate

    /// Many people at once. Each has a pitch of his own, a throat that buzzes and a mouth that shapes a vowel.
    let private chorus
        seed
        people
        seconds
        (vowel: (float * float * float) list)
        (pitch: float -> float)
        (loudness: Random -> float -> float)
        =
        let count = int (seconds * float crowdRate)
        let parts = min 8 Environment.ProcessorCount

        // Summed in a fixed order, so the clip does not depend on how the work was shared.
        Array.init people id
        |> Array.splitInto parts
        |> Array.Parallel.map (fun members ->
            let sum = Array.zeroCreate<float> count

            for person in members do
                let random = Random(seed * 1000 + person)
                let own = 105.0 * 2.0 ** (random.NextDouble() * 1.35)
                let distance = 0.35 + 0.65 * random.NextDouble()
                let wander = tau * (0.3 + 0.8 * random.NextDouble())
                let shift = random.NextDouble() * tau
                let tract = 0.92 + 0.2 * random.NextDouble()

                let mouths =
                    vowel
                    |> List.map (fun (frequency, quality, _) -> resonator crowdRate (frequency * tract) quality)
                    |> Array.ofList

                let gains = vowel |> List.map (fun (_, _, gain) -> gain) |> Array.ofList
                let shape = loudness random
                let mutable phase = random.NextDouble()
                let mutable volume = 0.0

                for index = 0 to count - 1 do
                    let time = float index / float crowdRate

                    if index % 32 = 0 then
                        volume <- shape time * distance

                    let step =
                        own * pitch time * (1.0 + 0.03 * sin (wander * time + shift)) / float crowdRate

                    phase <- phase + step

                    if phase >= 1.0 then
                        phase <- phase - 1.0

                    let buzz = 1.0 - 2.0 * phase + 0.7 * (random.NextDouble() - 0.5)
                    let mutable voice = 0.0

                    for mouth = 0 to mouths.Length - 1 do
                        voice <- voice + gains[mouth] * pass &mouths[mouth] buzz

                    sum[index] <- sum[index] + voice * volume

            sum)
        |> Array.reduce (Array.map2 (+))

    let private openVowel = [ 720.0, 5.0, 1.0; 1220.0, 6.0, 0.7; 2550.0, 7.0, 0.28 ]
    let private closedVowel = [ 430.0, 5.0, 1.0; 820.0, 6.0, 0.6; 2400.0, 7.0, 0.1 ]
    let private mixedVowel = [ 560.0, 3.0, 1.0; 1450.0, 4.0, 0.5; 2500.0, 5.0, 0.2 ]

    /// People talk in bursts of syllables with pauses between.
    let private talk (random: Random) =
        let rhythm = 2.5 + 2.5 * random.NextDouble()
        let sentence = 0.12 + 0.25 * random.NextDouble()
        let first, second = random.NextDouble() * tau, random.NextDouble() * tau

        fun time ->
            let speaking = max 0.0 (0.25 + sin (tau * sentence * time + first))
            speaking * (0.35 + 0.65 * abs (sin (Math.PI * rhythm * time + second)))

    let private hold (random: Random) =
        let swell = 0.2 + 0.4 * random.NextDouble()
        let shift = random.NextDouble() * tau
        fun time -> 0.7 + 0.3 * sin (tau * swell * time + shift)

    /// The end runs into the beginning, so the loop has no seam.
    let private seamless overlap (samples: float[]) =
        let blend = int (overlap * float crowdRate)
        let kept = samples.Length - blend

        Array.init kept (fun index ->
            if index < blend then
                let share = float index / float blend
                samples[index] * sqrt share + samples[kept + index] * sqrt (1.0 - share)
            else
                samples[index])

    /// Everybody starts within the spread and lets go at his own pace.
    let private burst attack sustain release (random: Random) =
        let start = random.NextDouble() * attack
        let lasting = sustain * (0.6 + 0.8 * random.NextDouble())

        fun time ->
            let own = time - start

            if own <= 0.0 then
                0.0
            else
                min 1.0 (own / 0.12) * exp (-(max 0.0 (own - lasting)) / release)

    let private faded seconds (samples: float[]) =
        let tail = int (seconds * float crowdRate)

        samples
        |> Array.mapi (fun index value -> value * min 1.0 (float (samples.Length - 1 - index) / float tail))

    let private applause () =
        let seconds = 4.0
        let random = Random 91
        let samples = Array.zeroCreate<float> (int (seconds * float crowdRate))

        for _ in 1..1500 do
            let at = random.NextDouble() ** 1.5 * (seconds - 0.1)
            let mutable palm = resonator crowdRate (900.0 + 1300.0 * random.NextDouble()) 1.6
            let gain = (0.2 + 0.8 * random.NextDouble()) * exp (-at / 2.2)
            let start = int (at * float crowdRate)

            for index = 0 to 479 do
                let own = float index / float crowdRate

                samples[start + index] <-
                    samples[start + index]
                    + gain * pass &palm (2.0 * random.NextDouble() - 1.0) * exp (-own / 0.004)

        samples |> faded 0.5 |> level 0.7 crowdRate

    let private crowd peak = level peak crowdRate

    let create () : SoundBank =
        { Touch = impact 0.12 [ 1.0, thud 210.0 95.0 0.022; 0.5, slap 11 1500.0 0.9 0.006 ]
          Strike =
            impact
                0.25
                [ 1.0, thud 190.0 62.0 0.045
                  0.9, slap 12 1900.0 0.7 0.010
                  0.35, slap 13 420.0 1.0 0.030 ]
          Head = impact 0.14 [ 1.0, thud 260.0 150.0 0.022; 0.25, slap 14 700.0 1.0 0.010 ]
          Gloves = impact 0.18 [ 0.7, thud 150.0 80.0 0.030; 1.0, slap 15 1100.0 0.8 0.016 ]
          Bounce = impact 0.2 [ 1.0, thud 130.0 58.0 0.035; 0.35, slap 16 650.0 0.7 0.028 ]
          Post = post ()
          Net = net ()
          WhistleShort = whistle 0.32
          WhistleLong = whistle 0.95
          Murmur = chorus 1 90 14.0 mixedVowel (fun _ -> 1.0) talk |> seamless 2.0 |> crowd 0.8
          Roar = chorus 2 90 12.0 openVowel (fun _ -> 1.5) hold |> seamless 2.0 |> crowd 0.8
          Goal =
            chorus 3 130 6.5 openVowel (fun time -> 1.35 + 0.65 * (1.0 - exp (-time / 0.5))) (burst 0.45 2.2 1.1)
            |> faded 0.8
            |> crowd 0.9
          Groan =
            chorus 4 90 2.6 closedVowel (fun time -> 1.45 - 0.32 * time) (burst 0.3 0.45 0.45)
            |> faded 0.5
            |> crowd 0.8
          Applause = applause () }
