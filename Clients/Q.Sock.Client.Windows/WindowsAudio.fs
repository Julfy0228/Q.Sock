namespace Q.Sock.Client.Windows

open System
open System.IO
open Avalonia.Threading
open NAudio.Wave
open Q.Sock.Client

type WindowsAudio() =
    let ended = Event<unit>()
    let failed = Event<string>()
    let mutable active : (MediaFoundationReader * WaveOutEvent) option = None
    let mutable volume = 1.f
    let stop () =
        let old = active
        active <- None
        old |> Option.iter (fun (reader,output) ->
            try output.Dispose() finally reader.Dispose())
    let fail () =
        stop()
        failed.Trigger "Не удалось воспроизвести запись. Проверьте формат и устройство вывода."
    let apply action =
        try active |> Option.iter action with _ -> fail()
    interface IAudioPlayer with
        member _.Open path =
            stop()
            try
                if not(Path.IsPathFullyQualified path && File.Exists path) then invalidArg "path" "Требуется локальный файл"
                let reader = new MediaFoundationReader(path)
                let output =
                    try new WaveOutEvent()
                    with _ -> reader.Dispose(); reraise()
                active <- Some(reader,output)
                output.PlaybackStopped.Add(fun e ->
                    Dispatcher.UIThread.Post(fun () ->
                        match active with
                        | Some(_,current) when obj.ReferenceEquals(current,output) ->
                            if isNull e.Exception then
                                stop()
                                ended.Trigger()
                            else fail()
                        | _ -> ()))
                output.Init(reader)
                output.Volume <- volume
                output.Play()
            with _ -> fail()
        member _.Play() = apply (fun (_,output) -> output.Play())
        member _.Pause() = apply (fun (_,output) -> output.Pause())
        member _.Stop() = stop()
        member _.Seek seconds =
            apply (fun (reader,_) ->
                reader.CurrentTime <- TimeSpan.FromSeconds(Math.Clamp(seconds,0.,reader.TotalTime.TotalSeconds)))
        member _.Volume with set value =
            volume <- float32 (Math.Clamp(value,0.,1.))
            apply (fun (_,output) -> output.Volume <- volume)
        member _.Position = active |> Option.map(fun (r,_) -> r.CurrentTime.TotalSeconds) |> Option.defaultValue 0.
        member _.Duration = active |> Option.map(fun (r,_) -> r.TotalTime.TotalSeconds) |> Option.defaultValue 0.
        member _.Playing = active |> Option.exists(fun (_,output) -> output.PlaybackState=PlaybackState.Playing)
        member _.Ended = ended.Publish
        member _.Failed = failed.Publish
