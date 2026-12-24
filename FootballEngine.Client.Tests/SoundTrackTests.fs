module FootballEngine.Client.Tests.SoundTrackTests

open System
open System.IO
open Expecto
open Fenix.Platform
open FootballEngine

let private tone: AudioClip =
    { SampleRate = 48000
      Samples = Array.init 4800 (fun i -> 0.5f * sin (float32 i * 0.1f)) }

let private saved (track: SoundTrack) =
    let path = Path.Combine(Path.GetTempPath(), $"fe-track-{Guid.NewGuid():N}.wav")

    try
        track.Save path
        File.ReadAllBytes path
    finally
        File.Delete path

let tests =
    testList
        "SoundTrack"
        [ test "a take lasts as long as its frames, whatever the rate of the film" {
              for fps in [ 60; 24; 7 ] do
                  use track = new SoundTrack()
                  track.Start()

                  for _ in 1 .. 3 * fps do
                      track.Advance(1.0 / float fps)

                  // Forty-four bytes of header, then four for each of 48000 samples a second.
                  Expect.equal (saved track).Length (44 + 3 * 48000 * 4) $"{fps} frames a second"
          }

          test "a sound starts at the frame that shows it, and a new take forgets the last" {
              use track = new SoundTrack()
              track.Start()
              track.Advance 0.5
              (track :> IAudioOutput).Mixer.Play(tone, PlayOptions.Default) |> ignore
              track.Advance 0.5
              let bytes = saved track
              let sample i = BitConverter.ToInt16(bytes, 44 + 4 * i)
              Expect.isTrue (Seq.forall (fun i -> sample i = 0s) (seq { 0..23999 })) "silence before the frame"

              Expect.isTrue
                  (Seq.exists (fun i -> abs (int (sample i)) > 3000) (seq { 24000..24480 }))
                  "sound from it on"

              track.Start()
              Expect.equal (saved track).Length 44 "an empty take"
          } ]
