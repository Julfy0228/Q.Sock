namespace Q.Sock.Client.Android

open System
open System.IO
open Android.Media
open Q.Sock.Client

type AndroidAudio() =
    let ended = Event<unit>()
    let failed = Event<string>()
    let mutable active : MediaPlayer option = None
    let mutable prepared = false
    let mutable autoPlay = false
    let mutable volume = 1.f
    let current p = active |> Option.exists(fun a -> obj.ReferenceEquals(a,p))
    let stop () =
        let old = active
        active <- None
        prepared <- false
        autoPlay <- false
        old |> Option.iter(fun p ->
            try p.Release() finally p.Dispose())
    let fail () =
        stop()
        failed.Trigger "Не удалось воспроизвести запись. Проверьте формат и устройство вывода."
    let apply action =
        if prepared then
            try active |> Option.iter action with _ -> fail()
    let read getter fallback =
        if prepared then
            try active |> Option.map getter |> Option.defaultValue fallback with _ -> fallback
        else fallback

    interface IAudioPlayer with
        member _.Open path =
            stop()
            try
                if not(Path.IsPathFullyQualified path && File.Exists path) then invalidArg "path" "Требуется локальный файл"
                let p = new MediaPlayer()
                autoPlay <- true
                active <- Some p
                p.Error.Add(fun e ->
                    e.Handled <- true
                    if current p then fail())
                p.Completion.Add(fun _ ->
                    if current p then
                        stop()
                        ended.Trigger())
                p.Prepared.Add(fun _ ->
                    if current p then
                        prepared <- true
                        apply (fun player ->
                            player.SetVolume(volume,volume)
                            if autoPlay then player.Start()))
                use stream = new Java.IO.FileInputStream(path)
                p.SetDataSource(stream.FD)
                p.PrepareAsync()
            with _ -> fail()
        member _.Play() =
            autoPlay <- true
            apply (fun p -> p.Start())
        member _.Pause() =
            autoPlay <- false
            apply (fun p -> if p.IsPlaying then p.Pause())
        member _.Stop() = stop()
        member _.Seek seconds =
            apply (fun p -> p.SeekTo(int (Math.Clamp(seconds*1000.,0.,float (max 0 p.Duration)))))
        member _.Volume with set value =
            volume <- float32 (Math.Clamp(value,0.,1.))
            apply (fun p -> p.SetVolume(volume,volume))
        member _.Position = read (fun p -> float p.CurrentPosition/1000.) 0.
        member _.Duration = read (fun p -> float (max p.Duration 0)/1000.) 0.
        member _.Playing = read (fun p -> p.IsPlaying) false
        member _.Ended = ended.Publish
        member _.Failed = failed.Publish
