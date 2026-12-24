namespace FootballEngine.Client.Audio

open System
open System.Diagnostics
open System.Numerics
open System.Threading.Tasks
open Fenix.Platform
open FootballEngine.Client.Views.Components

/// Where the picture is taken from: pitch metres with height last, and the direction to its right on the ground.
[<Struct>]
type SoundPlace =
    { Eye: Vector3
      Right: System.Numerics.Vector2 }

/// Plays a match through a mixer. Everything it plays comes from the frames it is shown. `clock` tells the seconds that
/// pass for whoever listens: those of the wall unless a recording says otherwise.
[<Sealed>]
type MatchSound(output: IAudioOutput, ?clock: unit -> float) =
    let clock =
        defaultArg clock (fun () -> float (Stopwatch.GetTimestamp()) / float Stopwatch.Frequency)

    let mixer = output.Mixer
    let listener = MatchListener()
    let random = Random 7

    // The voices of a full ground take a moment to make, so they are ready some time into the first match.
    let bank = lazy (Task.Run SoundBank.create)

    let mutable murmur: AudioVoice voption = ValueNone
    let mutable roar: AudioVoice voption = ValueNone
    let mutable crowdMovedAt = 0.0
    let mutable frameAt = 0.0
    let mutable frameTime = 0.0
    let mutable pace = 1.0
    let mutable volume = 1f
    let mutable crowdVolume = 1f

    /// Distances from a television gantry are long: a kick is quieter from there, not inaudible.
    let hearingDistance = 45f

    let playAt (place: SoundPlace) (clip: AudioClip) gain (point: Vector3) pitch =
        let away = point - place.Eye
        let distance = away.Length()

        let side =
            System.Numerics.Vector2.Dot(System.Numerics.Vector2(away.X, away.Y), place.Right)
            / max 1f distance

        mixer.Play(
            clip,
            { PlayOptions.Default with
                Gain = gain * volume * hearingDistance / (hearingDistance + distance)
                Pan = 0.7f * side
                Pitch = pitch * (0.96f + 0.08f * random.NextSingle()) }
        )
        |> ignore

    let shout clip gain =
        mixer.Play(
            clip,
            { PlayOptions.Default with
                Gain = gain * crowdVolume
                Pitch = 0.97f + 0.06f * random.NextSingle() }
        )
        |> ignore

    let play (sounds: SoundBank) (place: SoundPlace) (heard: SoundedCue) =
        let strength = heard.Strength

        match heard.Cue with
        | MatchCue.Touch -> playAt place sounds.Touch (0.35f + 0.6f * strength) heard.Point 1f
        | MatchCue.Strike -> playAt place sounds.Strike (0.35f + 1.1f * strength) heard.Point (1.12f - 0.2f * strength)
        | MatchCue.Head -> playAt place sounds.Head (0.4f + 0.6f * strength) heard.Point 1f
        | MatchCue.Gloves -> playAt place sounds.Gloves (0.4f + 0.7f * strength) heard.Point 1f
        | MatchCue.Bounce -> playAt place sounds.Bounce (0.15f + 0.9f * strength) heard.Point 1f
        | MatchCue.Post -> playAt place sounds.Post (0.5f + 0.9f * strength) heard.Point 1f
        | MatchCue.Net -> playAt place sounds.Net (0.3f + 0.8f * strength) heard.Point 1f
        | MatchCue.Whistle -> playAt place sounds.WhistleShort (0.45f * strength) heard.Point 1f
        | MatchCue.HalfTime
        | MatchCue.FullTime ->
            playAt place sounds.WhistleLong 0.5f heard.Point 1f
            shout sounds.Applause 0.5f
        | MatchCue.HomeGoal -> shout sounds.Goal 1f
        // Only the corner of the visitors sings.
        | MatchCue.AwayGoal ->
            shout sounds.Goal 0.22f
            shout sounds.Groan 0.6f
        | MatchCue.NearMiss ->
            shout sounds.Groan (0.35f + 0.5f * strength)

            if strength > 0.7f then
                shout sounds.Applause 0.35f
        | MatchCue.Applause -> shout sounds.Applause (0.5f * strength)

    let beds (sounds: SoundBank) now =
        let heat = listener.Heat
        let quiet = crowdVolume * (0.2f + 0.16f * heat)
        let loud = crowdVolume * 0.55f * heat * heat

        match murmur, roar with
        | ValueSome low, ValueSome high ->
            // Four times a second is finer than a crowd changes.
            if now - crowdMovedAt > 0.25 then
                mixer.Set(low, quiet, 0f, 0.4f)
                mixer.Set(high, loud, 0f, 0.4f)
                crowdMovedAt <- now
        | _ ->
            let start clip gain =
                mixer.Play(
                    clip,
                    { PlayOptions.Default with
                        Gain = gain
                        Loop = true
                        FadeIn = 1.5f }
                )

            murmur <- ValueSome(start sounds.Murmur quiet)
            roar <- ValueSome(start sounds.Roar loud)
            crowdMovedAt <- now

    let hush over =
        murmur |> ValueOption.iter (fun voice -> mixer.Stop(voice, over))
        roar |> ValueOption.iter (fun voice -> mixer.Stop(voice, over))
        murmur <- ValueNone
        roar <- ValueNone

    /// Master, and the share of the crowd in it, 0 to 1 each.
    member _.SetVolume(master: float, crowd: float) =
        mixer.Master <- float32 (Math.Clamp(master, 0.0, 1.0))
        crowdVolume <- float32 (Math.Clamp(crowd, 0.0, 1.0))

    /// Begins making the sounds, so they are there when play starts.
    member _.Prepare() = bank.Force() |> ignore

    /// Called with every frame the viewer shows.
    member _.Show(frame: RenderFrame, place: SoundPlace) =
        let now = clock ()
        let wall = now - frameAt
        let played = frame.TimeSeconds - frameTime
        frameAt <- now
        frameTime <- frame.TimeSeconds

        if wall > 0.0 && wall < 0.5 && played >= 0.0 && played < 1.0 then
            pace <- pace + (played / wall - pace) * min 1.0 (wall / 0.3)

        let heard = listener.Hear frame

        if bank.Value.IsCompletedSuccessfully then
            let sounds = bank.Value.Result
            beds sounds now

            // Played much faster than life every touch would be a rattle; the crowd and the whistle still tell the story.
            for cue in heard do
                match cue.Cue with
                | MatchCue.Touch
                | MatchCue.Strike
                | MatchCue.Head
                | MatchCue.Gloves
                | MatchCue.Bounce when pace > 2.5 -> ()
                | _ -> play sounds place cue

    /// The match left the screen.
    member _.Rest() =
        if murmur.IsSome || roar.IsSome then
            hush 0.8f

        listener.Forget()

    interface IDisposable with
        member _.Dispose() = output.Dispose()
