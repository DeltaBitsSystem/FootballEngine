namespace FootballEngine.Database

open System.Collections.Generic
open System.Security.Cryptography
open System.Text
open System.Text.Json.Nodes

/// The one save format this build reads and writes. A save of any other schema is refused and its file left alone.
module SaveFormat =

    /// Bump it whenever the stored shape changes.
    [<Literal>]
    let CurrentSchema = 36

    let private tryProperty (owner: JsonObject) (name: string) : JsonNode option =
        let mutable node: JsonNode = null

        if owner.TryGetPropertyValue(name, &node) then
            Some node
        else
            None

    /// The effective configuration hash: the first eight SHA-256 bytes, little-endian. Same derivation as
    /// EffectiveConfig, so a stored hash can be checked without deriving the configuration.
    let configHash (content: string) : uint64 =
        let bytes = SHA256.HashData(Encoding.UTF8.GetBytes content)
        let mutable result = 0UL

        for i in 0..7 do
            result <- result ||| (uint64 bytes[i] <<< (i * 8))

        result

    /// Dotted paths of the leaves that differ, in key order. Arrays use [index]; a key present on one side only counts.
    /// Capped at 20 so a whole-file change stays readable.
    let changedPaths (saved: JsonNode) (current: JsonNode) : string list =
        let rec diff (path: string) (left: JsonNode) (right: JsonNode) : string list =
            match left, right with
            | (:? JsonObject as l), (:? JsonObject as r) ->
                let keysOf (node: JsonObject) =
                    node |> Seq.map (fun (entry: KeyValuePair<string, JsonNode>) -> entry.Key)

                let keys =
                    Seq.append (keysOf l) (keysOf r) |> Seq.distinct |> Seq.sort |> List.ofSeq

                [ for key in keys do
                      let childPath = if path = "" then key else path + "." + key

                      match tryProperty l key, tryProperty r key with
                      | Some a, Some b -> yield! diff childPath a b
                      | _ -> yield childPath ]
            | (:? JsonArray as l), (:? JsonArray as r) ->
                [ for i in 0 .. (max l.Count r.Count) - 1 do
                      if i >= l.Count || i >= r.Count then
                          yield $"{path}[{i}]"
                      else
                          yield! diff $"{path}[{i}]" (l[i]) (r[i]) ]
            | _ -> if JsonNode.DeepEquals(left, right) then [] else [ path ]

        diff "" saved current |> List.truncate 20
