namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.IO
open System.Security.Cryptography
open FSharp.Reflection
open Fenix.Engine.Core
open FootballEngine.Core.Match

module MotionIdentity =
    let plannerVersion = 11

    let rigHash (rigPath: string) =
        let manifestPath = Path.ChangeExtension(rigPath, null) + "-motion.json"

        AssetFile.read rigPath
        |> Result.mapError AssetError.describe
        |> Result.map (fun rig ->
            use hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256)
            hash.AppendData rig
            hash.AppendData(File.ReadAllBytes manifestPath)
            hash.GetHashAndReset() |> Convert.ToHexString)

    /// Every field of the configuration, whatever it comes to hold: a list kept by hand forgets the new ones, and a
    /// checkpoint made with other values would then pass for this one's.
    let configHash (config: AnimationConfig) =
        use stream = new MemoryStream()
        use writer = new BinaryWriter(stream)

        let rec write (value: obj) =
            match value with
            | :? int as number -> writer.Write number
            | :? float32 as number -> writer.Write number
            | record -> FSharpValue.GetRecordFields record |> Array.iter write

        write config
        writer.Flush()
        SHA256.HashData(stream.ToArray()) |> Convert.ToHexString

    let profileHash (profiles: PlayerProfile[]) =
        use stream = new MemoryStream()
        use writer = new BinaryWriter(stream)
        writer.Write profiles.Length

        for profile in profiles do
            let (PlayerId actor) = profile.Id
            let morphology = profile.Morphology
            writer.Write actor
            writer.Write morphology.Height
            writer.Write morphology.Mass
            writer.Write morphology.ThighLength
            writer.Write morphology.ShinLength
            writer.Write morphology.FootLength
            writer.Write morphology.ShoulderWidth

            writer.Write(
                if morphology.PreferredFoot = ContactFoot.Left then
                    0uy
                else
                    1uy
            )

            writer.Write profile.Agility
            writer.Write profile.Flair
            writer.Write profile.Personality.Composure
            writer.Write profile.Personality.Aggression
            writer.Write profile.Personality.RiskTaking
            writer.Write profile.Personality.Flair
            writer.Write profile.Personality.Consistency

        writer.Flush()
        SHA256.HashData(stream.ToArray()) |> Convert.ToHexString

    let forMatch config rigPath (input: MatchInput) =
        try
            rigHash rigPath
            |> Result.map (fun rigHash ->
                { PlannerVersion = plannerVersion
                  ConfigHash = configHash config
                  RigHash = rigHash
                  ProfileHash =
                    profileHash (Array.append input.Context.HomeLineup.Profiles input.Context.AwayLineup.Profiles)
                  TrackId = MatchJob.inputHash input })
        with :? IOException as error ->
            Error error.Message
