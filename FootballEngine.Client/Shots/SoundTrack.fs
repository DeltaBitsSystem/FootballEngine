namespace FootballEngine

open System
open System.IO
open Fenix.Platform

/// The speakers of a filmed match: instead of playing, it keeps what they would have played, one filmed frame at a
/// time, so the sound stays with the picture however slowly the picture is made.
[<Sealed>]
type SoundTrack() =
    let rate = 48000
    let mixer = AudioMixer rate
    let kept = ResizeArray<float32>()
    let mutable heard = 0L
    let mutable passed = 0.0

    let render keep frames =
        let samples = Array.zeroCreate<float32> (2 * frames)
        mixer.Render(Span samples)

        if keep then
            kept.AddRange samples

    /// Seconds played since the track was made.
    member _.Seconds = passed

    member _.Audible = mixer.ActiveVoices > 0

    /// Begins a new take.
    member _.Start() =
        // The crowd fades in over a second and a half; a clip opens with it already there.
        let settling = 2.0
        render false (int (settling * float rate))
        passed <- passed + settling
        kept.Clear()
        heard <- 0L

    /// Plays on for one filmed frame.
    member _.Advance(seconds: float) =
        passed <- passed + seconds
        // Counted from the start of the take, or a frame that is no whole number of samples would drift.
        let before = kept.Count / 2
        heard <- heard + 1L
        let until = int (Math.Round(float heard * seconds * float rate))
        render true (until - before)

    /// Writes the take as a sixteen-bit stereo WAV.
    member _.Save(path: string) =
        use file = new BinaryWriter(File.Create path)
        let bytes = 2 * kept.Count
        file.Write "RIFF"B
        file.Write(36 + bytes)
        file.Write "WAVEfmt "B
        file.Write 16
        file.Write 1s
        file.Write 2s
        file.Write rate
        file.Write(4 * rate)
        file.Write 4s
        file.Write 16s
        file.Write "data"B
        file.Write bytes

        for sample in kept do
            file.Write(int16 (Math.Clamp(sample, -1f, 1f) * 32767f))

    interface IAudioOutput with
        member _.Mixer = mixer
        member _.Dispose() = ()
