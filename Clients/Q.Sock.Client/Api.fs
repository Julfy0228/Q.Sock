namespace Q.Sock.Client

open System
open System.Net.Http
open System.Net.Http.Headers
open System.Text.Json.Nodes
open System.Text

module Json =
    let get key (node: JsonNode) =
        match node with
        | :? JsonObject as o -> o.[(key:string)]
        | _ -> null
    let str key n = match get key n with null -> "" | x -> x.ToString()
    let rows (n: JsonNode) = match n with :? JsonArray as a -> Seq.toList a | _ -> []
    let body values =
        let o = JsonObject()
        for key,value in values do o.[(key:string)] <- JsonValue.Create(value:string)
        o.ToJsonString()

type Session(server:string) =
    let origin = Uri(server.Trim(),UriKind.Absolute)
    do if (origin.Scheme <> "https" && not(origin.IsLoopback && origin.Scheme="http")) || origin.UserInfo<>"" then invalidArg "server" "Укажите HTTPS-адрес сервера."
    let http = new HttpClient(new HttpClientHandler(AllowAutoRedirect=false, UseCookies=false), Timeout=TimeSpan.FromSeconds(25.))
    let mutable token = ""
    member _.Request(path:string, payload:string option) = task {
        let uri = Uri(origin,path)
        if uri.GetLeftPart(UriPartial.Authority) <> origin.GetLeftPart(UriPartial.Authority) || not(uri.AbsolutePath.StartsWith("/api/")) then
            invalidArg "path" "Недопустимый путь API"
        use req = new HttpRequestMessage((if payload.IsSome then HttpMethod.Post else HttpMethod.Get), uri)
        if token<>"" then req.Headers.Authorization <- AuthenticationHeaderValue("Bearer",token)
        payload |> Option.iter(fun s -> req.Content <- new StringContent(s,Encoding.UTF8,"application/json"))
        use! response = http.SendAsync req
        response.EnsureSuccessStatusCode() |> ignore
        let! text = response.Content.ReadAsStringAsync()
        return if String.IsNullOrWhiteSpace text then null else JsonNode.Parse text
    }
    member this.Login(name,password) = task {
        let data = Json.body ["userName",name; "password",password;"deviceId",Guid.NewGuid().ToString("N");"deviceName","Q.Sock Avalonia"]
        let! result = this.Request("/api/auth/login", Some data)
        token <- Json.str "accessToken" result
        if token="" then failwith "Сервер не выдал ключ доступа."
    }
    interface IDisposable with member _.Dispose() = http.Dispose()
