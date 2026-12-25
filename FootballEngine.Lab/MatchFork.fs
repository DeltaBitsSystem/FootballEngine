namespace FootballEngine.Lab

open System
open System.Collections.Generic
open System.Reflection
open System.Runtime.CompilerServices
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Copies a running match, so the same moment can be played on more than once. The copy is made by walking the object
/// graph instead of naming its parts: a field added to the world tomorrow is copied without anyone remembering to, and
/// `verify` shows it by playing a copy to the end beside its original.
module MatchFork =

    /// Never written during a match, so a copy reads the original's: the inputs, the schedule and the events already
    /// applied. Copying them would only cost time.
    let private shared =
        HashSet<Type>(
            [ typeof<MatchContext>
              typeof<MatchInput>
              typeof<BalanceConfig>
              typeof<CompiledSchedule>
              typeof<CompiledSystem>
              typeof<PlayerProfile>
              typeof<MatchEvent>
              typeof<ObservationEntry>
              typeof<string> ]
        )

    let private isShared (t: Type) =
        shared.Contains t
        || typeof<MemberInfo>.IsAssignableFrom t
        || typeof<Delegate>.IsAssignableFrom t

    type private Layout = { Fields: FieldInfo[]; Plain: bool }

    let private layouts =
        System.Collections.Concurrent.ConcurrentDictionary<Type, Layout>()

    let rec private layoutOf (t: Type) : Layout =
        match layouts.TryGetValue t with
        | true, known -> known
        | _ ->
            let flags =
                BindingFlags.Instance
                ||| BindingFlags.Public
                ||| BindingFlags.NonPublic
                ||| BindingFlags.DeclaredOnly

            let rec own (t: Type) =
                [| if not (isNull t) && t <> typeof<obj> then
                       yield! t.GetFields flags
                       yield! own t.BaseType |]

            // Only what can reach an object is worth visiting; numbers travel with the shallow copy.
            let fields = own t |> Array.filter (fun f -> reaches f.FieldType)

            let layout =
                { Fields = fields
                  Plain = fields.Length = 0 }

            layouts[t] <- layout
            layout

    and private reaches (t: Type) =
        if t.IsPrimitive || t.IsEnum || t.IsPointer then false
        elif t.IsValueType then not (layoutOf t).Plain
        else not (isShared t)

    let private shallow =
        typeof<obj>.GetMethod("MemberwiseClone", BindingFlags.Instance ||| BindingFlags.NonPublic)
        |> fun m -> m.CreateDelegate(typeof<Func<obj, obj>>) :?> Func<obj, obj>

    let private byReference =
        { new IEqualityComparer<obj> with
            member _.Equals(a, b) = Object.ReferenceEquals(a, b)
            member _.GetHashCode a = RuntimeHelpers.GetHashCode a }

    let private copyGraph (root: obj) : obj =
        let copies = Dictionary<obj, obj>(4096, byReference)
        let pending = Stack<obj>()

        let copyOf (original: obj) : obj =
            if isNull original || isShared (original.GetType()) then
                original
            else
                match copies.TryGetValue original with
                | true, copy -> copy
                | _ ->
                    let copy = shallow.Invoke original
                    copies[original] <- copy
                    pending.Push copy
                    copy

        let rec redirect (holder: obj) (layout: Layout) =
            for field in layout.Fields do
                let value = field.GetValue holder

                if field.FieldType.IsValueType then
                    redirect value (layoutOf field.FieldType)
                    field.SetValue(holder, value)
                elif not (isNull value) then
                    field.SetValue(holder, copyOf value)

        let result = copyOf root

        while pending.Count > 0 do
            let copy = pending.Pop()
            let t = copy.GetType()

            if t.IsArray then
                let element = t.GetElementType()

                if reaches element then
                    let items = copy :?> Array

                    for i in 0 .. items.Length - 1 do
                        let value = items.GetValue i

                        if element.IsValueType then
                            redirect value (layoutOf element)
                            items.SetValue(value, i)
                        elif not (isNull value) then
                            items.SetValue(copyOf value, i)
            else
                redirect copy (layoutOf t)

        result

    /// The match as it stands, free to go another way. It runs on the calling thread, whatever the original runs on.
    let copy (session: MatchSession) : MatchSession =
        if session.World.Cognition.Runner.IsSome || session.World.Cognition.Planner.IsSome then
            invalidOp "a match whose cognition runs on its own thread cannot be copied"

        copyGraph (box session) :?> MatchSession

    /// Copies one match at several moments and plays every copy to the end: each must finish event for event as the
    /// original did. Returns the ticks whose copy did not.
    let verify (cfg: BalanceConfig) (seed: uint64) (copies: int) : int list =
        let session = SimulatorRunner.openSession cfg seed
        let taken = ResizeArray<struct (int * MatchSession)>()
        let every = 250000 / copies

        while session.World.State.Flow <> MatchFlow.MatchEnded do
            taken.Add(struct (int session.World.State.Tick, copy session))

            match MatchSession.advanceSilentlyTo (session.World.State.Tick + every * 1<subtick>) session with
            | Ok _ -> ()
            | Error error -> failwithf "match did not advance: %A" error

        let hashOf session =
            match MatchSession.finish session with
            | Ok outcome -> outcome.EventsHash
            | Error error -> failwithf "match did not finish: %A" error

        let expected = hashOf session

        taken.ToArray()
        |> Array.Parallel.choose (fun struct (tick, fork) -> if hashOf fork = expected then None else Some tick)
        |> List.ofArray
