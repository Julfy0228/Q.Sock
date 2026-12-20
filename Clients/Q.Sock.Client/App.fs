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
                if page<>"Чаты" then button "← Чаты" (fun () -> page <- "Чаты";views <- navigation;draw())
                yield! views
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

    let rec chat (session:Session) item send = task {
        let url = "/api/chats/"+str "id" item+"/messages"
        if send && not(String.IsNullOrWhiteSpace draft) then
            let! _ = session.Request(url, Some(body ["text",draft;"clientOperationId",Guid.NewGuid().ToString()]))
            draft <- ""
        let! messages = session.Request(url,None)
        page <- str "name" item
        views <- [
            button "Обновить" (fun () -> run (fun () -> chat session item false))
            for message in rows messages |> List.sortBy (str "sentAtUtc") do
                caption (str "senderName" message+"   "+str "text" message)
            TextBox.create [TextBox.watermark "Сообщение"; TextBox.text draft;TextBox.onTextChanged (fun s -> draft <- s)] :> IView
            button "Отправить" (fun () -> run (fun () -> chat session item true))
        ]
    }

    let rec modulePage (session:Session) id screen url = task {
        let url:string = url
        if not(url.StartsWith("/api/modules/"+id+"/",StringComparison.Ordinal)) || url.Contains("..") || url.Contains("\\") || url.Contains("%") then
            failwith "Неверный адрес модуля."
        let! result = session.Request(url,None)
        let data = match get "data" result with null -> result | d -> d
        page <- match str "title" data with "" -> str "title" screen | title -> title
        let dispatch (action:string) _ item =
            let actions = [item] @ rows (get "actions" data) @ rows (get "actions" screen)
            let target = actions |> List.tryFind (fun a -> "action."+str "id" a=action && str "method" a="GET")
            match target with
            | Some a ->
                let link = str "url" a
                match str "navigation" a with
                | "screen" | "" -> run (fun () -> modulePage session id screen link)
                | "chat" when fst(Guid.TryParse link) ->
                    let recipient = JsonObject()
                    recipient.["id"] <- JsonValue.Create link
                    recipient.["name"] <- JsonValue.Create (str "label" a)
                    draft <- ""
                    run (fun () -> chat session recipient false)
                | "url" when link.StartsWith("https://",StringComparison.OrdinalIgnoreCase) ->
                    run (fun () -> task {
                        let! opened = TopLevel.GetTopLevel(this).Launcher.LaunchUriAsync(Uri(link))
                        if not opened then failwith "Не удалось открыть ссылку."
                    })
                | _ -> error <- "Недоступный переход";draw()
            | None -> error <- "Действие пока недоступно: "+action;draw()
        let ui =
            if url=str "dataUrl" screen then get "ui" screen
            else JsonNode.Parse("""{"type":"Column","children":[{"type":"Items"},{"type":"Fields"},{"type":"Actions"}]}""")
        views <- [render data null dispatch ui]
    }

    do draw()

    member _.Login() =
        run (fun () -> task {
            let session = new Session(address)
            try
                do! session.Login(username,password)
                password <- ""
                let! chats = session.Request("/api/chats",None)
                let! modules = session.Request("/api/modules",None)
                navigation <- [
                    for m in rows modules do
                        for screen in rows (get "screens" m) do
                            if str "location" screen="sidebar" && not(isNull (get "ui" screen)) then
                                button (str "title" screen) (fun () -> run (fun () -> modulePage session (str "id" m) screen (str "dataUrl" screen)))
                    for item in rows chats do
                        button (str "name" item) (fun () -> draft <- "";run (fun () -> chat session item false))
                    button "Выйти" (fun () ->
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
