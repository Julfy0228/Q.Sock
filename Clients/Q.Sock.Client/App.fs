namespace Q.Sock.Client

open System
open System.Text.Json.Nodes
open Avalonia
open Avalonia.Controls
open Avalonia.Controls.ApplicationLifetimes
open Avalonia.FuncUI
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types
open Avalonia.Themes.Fluent
open Json
open Renderer

type Workspace() as this =
    inherit Hosts.HostControl()
    let mutable address = "https://qsock.top"
    let mutable username = ""
    let mutable password = ""
    let mutable client: Session option = None
    let mutable busy = false
    let mutable error = ""
    let mutable draft = ""
    let mutable page = "Вход"
    let mutable views : IView list = []
    let mutable navigation : IView list = []

    let mutable live = fun () -> List.empty<IView>
    let mutable current : JsonNode = null
    let mutable onLibrary=false
    let mutable footer : JsonNode = null
    let mutable returnTo : unit -> unit = ignore
    let mutable queue : JsonNode list = []
    let mutable trackIndex=0
    let mutable localFile=""
    let mutable request : Threading.CancellationTokenSource option=None
    let mutable playingRoot=""
    let mutable volume=0.65
    let mutable repeat=false
    let mutable shuffle=false
    let mutable redraw : unit -> unit = ignore
    let mutable updateStatus : unit -> unit = ignore
    let timer=Avalonia.Threading.DispatcherTimer(Interval=TimeSpan.FromSeconds 1.)
    let release () =
        timer.Stop()
        request |> Option.iter(fun c->c.Cancel())
        request <- None
        Audio.player |> Option.iter(fun p->p.Stop())
        if localFile<>"" then
            try IO.File.Delete localFile with _ -> ()
        localFile <- ""
        current <- null
    let playerState () =
        let o=JsonObject()
        if not(isNull current) then
            let p=Audio.player.Value
            let loading=request.IsSome
            let clock (t:float)=sprintf "%d:%02d" (int t/60) (int t%60)
            let subtitle=if loading then "Загрузка…" else str "artist" current
            o.["current"] <- clone current
            o.["subtitle"] <- JsonValue.Create subtitle
            o.["info"] <- JsonValue.Create(subtitle+" · "+clock p.Position+" / "+clock p.Duration)
            o.["playLabel"] <- JsonValue.Create(if loading then "Отменить" elif p.Playing then "Пауза" else "Играть")
            for key,v in ["duration",p.Duration;"progress",p.Position;"volume",volume] do
                o.[key] <- JsonValue.Create v
            o.["shuffle"] <- JsonValue.Create shuffle
            o.["repeat"] <- JsonValue.Create repeat
        o :> JsonNode
    let play index =
        release()
        if queue.Length>0 && client.IsSome && Audio.player.IsSome then
            trackIndex <- (index+queue.Length)%queue.Length
            let row=queue.[trackIndex]
            current <- row
            let session=client.Value
            let remote=str "importKey" row
            let path=if remote="" then "/tracks/"+Uri.EscapeDataString(str "id" row) else "/preview/"+Uri.EscapeDataString remote
            let cancel=new Threading.CancellationTokenSource(TimeSpan.FromMinutes 3.)
            request <- Some cancel
            error <- ""
            redraw()
            task {
                use operation=cancel
                try
                    let! file=session.Download(playingRoot+path,cancel.Token)
                    if cancel.IsCancellationRequested then
                        IO.File.Delete file
                        cancel.Token.ThrowIfCancellationRequested()
                    localFile <- file
                    request <- None
                    let p=Audio.player.Value
                    p.Open file
                    p.Volume <- volume
                    if not(isNull current) then timer.Start()
                with ex ->
                    if request=Some cancel || (request.IsNone && not cancel.IsCancellationRequested) then
                        error <- ex.Message
                        release()
                redraw()
            } |> ignore
    let next () =
        if shuffle && queue.Length>1 then play(trackIndex+Random.Shared.Next(1,queue.Length))
        else play(trackIndex+1)
    let control (action:string) (value:string) (_:JsonNode) =
        if Audio.player.IsSome && not(isNull current) then
            let p=Audio.player.Value
            let number ()=Double.Parse(value,Globalization.CultureInfo.InvariantCulture)
            try
                match action with
                | "screen.open" -> returnTo()
                | "player.toggle" when request.IsSome -> release()
                | "player.toggle" -> if p.Playing then p.Pause() else p.Play()
                | "player.previous" -> play(trackIndex-1)
                | "player.next" -> next()
                | "player.close" -> release()
                | "player.shuffle" -> shuffle <- not shuffle
                | "player.repeat" -> repeat <- not repeat
                | "player.status" -> updateStatus()
                | "player.seek" when request.IsNone -> p.Seek(number())
                | "player.volume" ->
                    volume <- Math.Clamp(number(),0.,1.)
                    p.Volume <- volume
                | _ -> ()
            with ex -> error <- ex.Message
            if action<>"player.seek" && action<>"player.volume" then redraw()

    let rec draw () =
        let input hint value secret change =
            TextBox.create [
                TextBox.watermark hint
                TextBox.text value
                if secret then TextBox.passwordChar '●'
                TextBox.onTextChanged change
            ] :> IView
        let content = stack [
            TextBlock.create [TextBlock.text ("Q.Sock   /   "+page);TextBlock.fontSize 22.] :> IView
            if error<>"" then caption error
            if busy then caption "Загрузка…"
            if client.IsNone then
                input "Сервер" address false (fun s -> address <- s)
                input "Логин" username false (fun s -> username <- s)
                input "Пароль" password true (fun s -> password <- s)
                button "Войти" (fun () -> this.Login())
            else
                if page<>"Чаты" then button "← Чаты" (fun () -> onLibrary <- false;live <- (fun ()->[]);page <- "Чаты";views <- navigation;draw())
                if not onLibrary && not(isNull current) && not(isNull footer) then
                    render null (playerState()) control footer
                yield! views
                yield! live()
        ]
        this.Content <- ScrollViewer.create [ScrollViewer.padding 18.;ScrollViewer.content content]


    let run work =
        if not busy then
            busy <- true
            error <- ""
            draw()
            task {
                try do! work()
                with ex -> error <- ex.Message
                busy <- false
                draw()
            } |> ignore

    let mutable modules : JsonNode list=[]
    let screens (session:Session) locations (context:JsonNode) = task {
        let resolve (v:string) = v.Replace("{spaceId}",str "spaceId" context).Replace("{chatId}",str "id" context)
        let tasks = [
            for m in modules do
                let id=str "id" m
                for screen in rows(get "screens" m) do
                    let path=str "dataUrl" screen
                    if List.contains (str "location" screen) locations && not(isNull(get "ui" screen)) &&
                       (not(path.Contains("{spaceId}")) || str "spaceId" context<>"") then
                        task {
                            try
                                let test=str "availabilityUrl" screen
                                let! result=if test="" then System.Threading.Tasks.Task.FromResult<JsonNode>(JsonValue.Create true) else session.Request(modulePath id (resolve test),None)
                                if truth(string result) || truth(str "allowed" result) then
                                    let local=clone screen
                                    local.["dataUrl"] <- JsonValue.Create(resolve path)
                                    return Some(id,local)
                                else return None
                            with _ -> return None
                        }
        ]
        let! ready=System.Threading.Tasks.Task.WhenAll tasks
        return Array.choose id ready
    }

    let rec chat (session:Session) item send : System.Threading.Tasks.Task<unit> = task {
        let url = "/api/chats/"+str "id" item+"/messages"
        if send && not(String.IsNullOrWhiteSpace draft) then
            let! _ = session.Request(url, Some(body ["text",draft;"clientOperationId",Guid.NewGuid().ToString()]))
            draft <- ""
        let! messages = session.Request(url,None)
        let! entries=screens session ["chat";"space";"call-audience"] item
        live <- fun ()->[]
        onLibrary <- false
        page <- str "name" item
        views <- [
            button "Обновить" (fun () -> run (fun () -> chat session item false))
            for id,screen in entries |> Array.distinctBy(fun (_,s)->str "dataUrl" s) do
                button (str "title" screen) (fun ()->run(fun ()->modulePage session id screen (str "dataUrl" screen)))
            for message in rows messages |> List.sortBy (str "sentAtUtc") do
                caption (str "senderName" message+"   "+str "text" message)
            TextBox.create [TextBox.watermark "Сообщение"; TextBox.text draft;TextBox.onTextChanged (fun s -> draft <- s)] :> IView
            button "Отправить" (fun () -> run (fun () -> chat session item true))
        ]
    }

    and modulePage (session:Session) (id:string) (screen:JsonNode) (url:string) : System.Threading.Tasks.Task<unit> = task {
        let root="/api/modules/"+id
        let check=modulePath id
        let! result = session.Request(check url,None)
        let data = match get "data" result with null -> result | d -> d
        if not(data :? JsonObject) then failwith "Модуль вернул неподдерживаемую страницу."
        let title=match str "title" data with "" -> str "title" screen | t -> t
        let values=JsonObject()
        match get "values" data with
        | :? JsonObject as original -> for pair in original do values.[pair.Key] <- clone pair.Value
        | _ -> ()
        for field in rows(get "fields" data) do
            let key=str "id" field
            if isNull values.[key] then
                match str "kind" field with
                | "timezone" ->
                    let tz=TimeZoneInfo.Local.Id
                    let ok,iana=TimeZoneInfo.TryConvertWindowsIdToIanaId tz
                    values.[key] <- JsonValue.Create(if ok then iana else tz)
                | "checkbox" -> values.[key] <- JsonValue.Create false
                | "links" | "multiselect" -> values.[key] <- JsonArray()
                | _ -> values.[key] <- JsonValue.Create ""
        data.["values"] <- values
        let ui =
            if not(isNull(get "ui" data)) then get "ui" data
            elif url.Split('?').[0]=str "dataUrl" screen then get "ui" screen
            else
                let kind=match str "kind" data with "" -> "list" | v -> v
                match get ("page."+kind) (get "regions" screen) with
                | null -> JsonNode.Parse("""{"type":"Column","children":[{"type":"Items"},{"type":"Fields"},{"type":"Actions"}]}""")
                | node -> node
        let library=str "style" ui="workspace"
        let mutable listId=if url.Contains("?list=") then Uri.UnescapeDataString(url.Split("?list=").[1]) else "library"
        let mutable offset=rows(get "tracks" data) |> List.length
        let mutable applied=""
        let mutable query=""
        let mutable show : unit->unit = ignore
        let openList (name:string) =
            run(fun ()->modulePage session id screen (str "dataUrl" screen+"?list="+Uri.EscapeDataString name))
        let toggle key value =
            let prev=rows(get key values) |> List.map string
            let updated=if List.contains value prev then List.filter ((<>)value) prev else value::prev
            values.[key] <- Json.array updated
            draw()
        let change field (v:string) =
            let key=str "id" field
            match str "kind" field with
            | "multiselect" -> toggle key v
            | "links" -> values.[key] <- Json.array(v.Split('\n',StringSplitOptions.TrimEntries ||| StringSplitOptions.RemoveEmptyEntries))
            | "select" | "checkbox" as kind ->
                if kind="checkbox" then values.[key] <- JsonValue.Create(truth v)
                else values.[key] <- JsonValue.Create v
                draw()
            | _ -> values.[key] <- JsonValue.Create v
        let payload () =
            let obj=JsonObject()
            for f in rows(get "fields" data) |> List.filter(visibleField data) do
                let key=str "id" f
                let v=values.[key]
                if truth(str "required" f) && (String.IsNullOrWhiteSpace(string v) || (v :? JsonArray && (rows v).IsEmpty)) then
                    failwith ("Заполните поле «"+str "label" f+"»")
                if str "kind" f="number" && string v<>"" then
                    obj.[key] <- JsonValue.Create(Decimal.Parse(string v,Globalization.CultureInfo.InvariantCulture))
                else obj.[key] <- clone v
            if not(isNull(get "groups" data)) then
                let groups=rows(get "groups" values) |> List.map string
                let excluded=rows(get "excludedUserIds" values) |> List.map string
                let recipients=rows(get "groups" data) |> List.filter(fun g->List.contains (str "id" g) groups) |> List.collect(fun g->rows(get "members" g))
                if not groups.IsEmpty && recipients |> List.forall(fun m->List.contains (str "userId" m) excluded) then failwith "Выберите участников"
                if isNull values.["groups"] then values.["groups"] <- JsonArray()
                if isNull values.["excludedUserIds"] then values.["excludedUserIds"] <- JsonArray()
                values.ToJsonString()
            else obj.ToJsonString()
        let search () = task {
            let q=Uri.EscapeDataString(query.Trim())
            let! local=session.Request(check(str "dataUrl" screen+"?list=library&q="+q+"&split=1"),None)
            let tracks=JsonArray()
            for track in rows(get "tracks" (get "data" local)) do tracks.Add(clone track)
            let! found=
                rows(get "providers" local)
                |> List.truncate 9
                |> List.mapi(fun i provider -> task {
                    try
                        if query.Trim().Length<2 then return [],""
                        else
                            let! response=session.Request(check(root+"/search/"+string i+"?q="+q),None)
                            return rows response,""
                    with _ -> return [],str "name" provider
                }) |> System.Threading.Tasks.Task.WhenAll
            for items,_ in found do
                for item in items do tracks.Add(clone item)
            let failed=found |> Array.map snd |> Array.filter ((<>)"")
            if failed.Length>0 then error <- "Не ответили "+String.concat ", " failed
            data.["tracks"] <- tracks
            listId <- "library"
            applied <- q
            offset <- rows(get "tracks" (get "data" local)) |> List.length
            data.["more"] <- clone(get "more" (get "data" local))
        }
        let save (row:JsonNode) = task {
            let key=str "importKey" row
            let saved=truth(str "saved" row)
            if key<>"" then
                let! stored=session.Send(check(root+"/imports/"+Uri.EscapeDataString key),"POST",None)
                row.["id"] <- clone(get "id" stored)
                row.["importKey"] <- null
            else
                let change=JsonObject()
                change.["add"] <- JsonValue.Create(not saved)
                let! _=session.Send(check(root+"/lists/saved/"+Uri.EscapeDataString(str "id" row)),"PUT",Some(change.ToJsonString()))
                ()
            row.["saved"] <- JsonValue.Create(not saved)
        }
        let dispatch (action:string) (value:string) (item:JsonNode) =
            match action with
            | "field" -> change item value
            | "group" ->
                values.["excludedUserIds"] <- JsonArray()
                toggle "groups" (str "id" item)
            | "exclude" -> toggle "excludedUserIds" (str "userId" item)
            | "list" when library -> openList value
            | "more" when library ->
                run(fun ()->task {
                    let path=str "dataUrl" screen+"?list="+Uri.EscapeDataString listId+"&offset="+string offset+"&q="+applied
                    let! extra=session.Request(check path,None)
                    let nextData=get "data" extra
                    for row in rows(get "tracks" nextData) do
                        (get "tracks" data).AsArray().Add(clone row)
                        offset <- offset+1
                    data.["more"] <- clone(get "more" nextData)
                })
            | "newTitle" when library -> data.["newTitle"] <- JsonValue.Create value
            | "createList" when library ->
                run(fun ()->task {
                    let name=(str "newTitle" data).Trim()
                    if name.Length<1 || name.Length>64 then failwith "Название должно содержать от 1 до 64 символов"
                    let form=JsonObject()
                    form.["title"] <- JsonValue.Create name
                    form.["public"] <- JsonValue.Create false
                    let! created=session.Send(check(root+"/lists"),"POST",Some(form.ToJsonString()))
                    do! modulePage session id screen (str "dataUrl" screen+"?list="+Uri.EscapeDataString(str "id" created))
                })
            | "pickList" when library ->
                data.["picker"] <- JsonValue.Create(if str "picker" data=value then "" else value)
                draw()
            | "addToList" when library ->
                run(fun ()->task {
                    let target=Uri.EscapeDataString value
                    let path=check(root+"/lists/"+target+"/"+Uri.EscapeDataString(str "id" item))
                    let add=JsonObject()
                    add.["add"] <- JsonValue.Create((value<>listId))
                    let! _=session.Send(path,"PUT",Some(add.ToJsonString()))
                    data.["picker"] <- null
                    if value=listId then do! modulePage session id screen url
                })
            | "query" when library ->
                query <- value
                data.["query"] <- JsonValue.Create value
            | "search" when library -> run search
            | "save" when library -> run(fun ()->save item)
            | "play" when library ->
                onLibrary <- true
                playingRoot <- root
                footer <- get "navigation.footer" (get "regions" screen)
                returnTo <- show
                queue <- rows(get "tracks" data)
                play (List.findIndex(fun x -> Object.ReferenceEquals(x,item)) queue)
            | name when library && name.StartsWith("player.") -> control name value item
            | _ ->
                let actions = [item] @ rows (get "actions" data) @ rows (get "actions" screen)
                match actions |> List.tryFind(fun a -> "action."+str "id" a=action) with
                | Some a ->
                    let link=str "url" a
                    let meth=str "method" a
                    match str "navigation" a,meth with
                    | ("screen"|""),"GET" -> run(fun ()->modulePage session id screen link)
                    | "chat","GET" when fst(Guid.TryParse link) ->
                        let recipient=JsonNode.Parse(body ["id",link;"name",str "label" a])
                        draft <- ""
                        run(fun ()->chat session recipient false)
                    | "url","GET" when link.StartsWith("https://",StringComparison.OrdinalIgnoreCase) ->
                        run (fun () -> task {
                            let! opened = TopLevel.GetTopLevel(this).Launcher.LaunchUriAsync(Uri(link))
                            if not opened then failwith "Не удалось открыть ссылку."
                        })
                    | "",("POST"|"PUT"|"PATCH"|"DELETE") ->
                        run(fun ()->task {
                            let! saved=session.Send(check link,meth,Some(payload()))
                            if fst(Guid.TryParse(str "chatId" saved)) then
                                draft <- ""
                                do! chat session (JsonNode.Parse(body ["id",str "chatId" saved;"name",title])) false
                            else
                                do! modulePage session id screen (str "dataUrl" screen)
                                error <- str "message" saved
                        })
                    | _ -> error <- "Недоступный переход";draw()
                | None -> ()
        show <- fun () ->
            onLibrary <- library && (playingRoot="" || playingRoot=root)
            page <- title
            views <- []
            live <- fun ()->
                data.["listId"] <- JsonValue.Create listId
                [if url<>str "dataUrl" screen then button "Назад" (fun ()->run(fun ()->modulePage session id screen (str "dataUrl" screen)))
                 render data (if library && playingRoot=root then playerState() else null) dispatch ui]
        show()
    }

    do
        redraw <- draw
        timer.Tick.Add(fun _-> if not busy then draw())
        Audio.player |> Option.iter(fun p->
            p.Ended.Add(fun ()->if repeat then play trackIndex else next())
            p.Failed.Add(fun reason->release(); error <- reason; draw()))
        updateStatus <- fun ()->
            run(fun ()->task {
                let session=client.Value
                let text="🎵 "+str "artist" current+" — "+str "title" current
                let! me=session.Request("/api/me",None)
                let! _=session.Send("/api/me","PATCH",Some(body ["userName",str "userName" me;"displayName",str "displayName" me;"customStatus",text.Substring(0,min 60 text.Length)]))
                ()
            })
        this.DetachedFromVisualTree.Add(fun _->release())
        draw()


    member _.Login() =
        run (fun () -> task {
            let session = new Session(address)
            try
                do! session.Login(username,password)
                password <- ""
                let! chats = session.Request("/api/chats",None)
                let! catalog = session.Request("/api/modules",None)
                modules <- rows catalog
                let! entries=screens session ["sidebar";"settings"] null
                navigation <- [
                    for id,screen in entries do
                        button (str "title" screen) (fun () -> run (fun () -> modulePage session id screen (str "dataUrl" screen)))
                    for item in rows chats do
                        button (str "name" item) (fun () -> draft <- "";run (fun () -> chat session item false))
                    button "Выйти" (fun () ->
                        release()
                        footer <- null
                        queue <- []
                        modules <- []
                        returnTo <- ignore
                        live <- fun ()->[]
                        (session :> IDisposable).Dispose()
                        navigation <- []
                        views <- []
                        client <- None
                        draft <- ""
                        page <- "Вход"
                        error <- ""
                        draw())
                ]
                client <- Some session
                page <- "Чаты"
                views <- navigation
            with ex ->
                (session :> IDisposable).Dispose()
                raise ex
        })

type App() =
    inherit Application()
    override this.Initialize() =
        this.Styles.Add(FluentTheme())
        this.RequestedThemeVariant <- Styling.ThemeVariant.Dark
    override this.OnFrameworkInitializationCompleted() =
        match this.ApplicationLifetime with
        | :? IClassicDesktopStyleApplicationLifetime as desktop ->
            desktop.MainWindow <- Window(Title="Q.Sock",Width=960.,Height=680.,Content=Workspace())
        | :? ISingleViewApplicationLifetime as mobile -> mobile.MainView <- Workspace()
        | _ -> ()
        base.OnFrameworkInitializationCompleted()
