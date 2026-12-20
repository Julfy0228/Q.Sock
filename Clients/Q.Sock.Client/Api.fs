namespace Q.Sock.Client

open System
open System.Net.Http
open System.Net.Http.Headers
open System.Text.Json.Nodes
open System.Text
open System.IO
open System.Threading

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

    let truth v = v="true" || v="True" || v="1"
    let clone (node:JsonNode) = if isNull node then null else node.DeepClone()
    let array (values:seq<string>) =
        let result = JsonArray()
        for value in values do result.Add(JsonValue.Create value)
        result :> JsonNode
    let modulePath (id:string) (path:string) =
        let prefix = "/api/modules/"+id+"/"
        let resource = path.Split('?').[0]
        if not(Text.RegularExpressions.Regex.IsMatch(id,"^[a-z][a-z0-9-]{0,62}$")) ||
           not(resource.StartsWith(prefix,StringComparison.Ordinal)) ||
           resource.Contains("..") || resource.Contains("\\") || resource.Contains("%") ||
           path.Contains("#") || path |> Seq.exists Char.IsControl then
            invalidArg "path" "Неверный адрес модуля."
        path

type Session(server:string) =
    let origin = Uri(server.Trim(),UriKind.Absolute)
    do if (origin.Scheme <> "https" && not(origin.IsLoopback && origin.Scheme="http")) || origin.UserInfo<>"" then invalidArg "server" "Укажите HTTPS-адрес сервера."
    let http = new HttpClient(new HttpClientHandler(AllowAutoRedirect=false, UseCookies=false), Timeout=TimeSpan.FromSeconds(25.))
    let mutable token = ""
    let request path (verb:string) =
        let path:string = path
        let uri = Uri(origin,path)
        if uri.GetLeftPart(UriPartial.Authority) <> origin.GetLeftPart(UriPartial.Authority) || not(uri.AbsolutePath.StartsWith("/api/")) then
            invalidArg "path" "Недопустимый путь API"
        let req = new HttpRequestMessage(HttpMethod verb, uri)
        if token<>"" then req.Headers.Authorization <- AuthenticationHeaderValue("Bearer",token)
        req
    let mutable refresh=""
    let mutable expires=DateTimeOffset.MaxValue
    let gate=new SemaphoreSlim(1,1)
    let remember data =
        let access=Json.str "accessToken" data
        if access="" then failwith "Сервер не выдал ключ доступа."
        refresh <- Json.body ["sessionId",Json.str "sessionId" data;"refreshToken",Json.str "refreshToken" data]
        expires <- DateTimeOffset.Parse(Json.str "expiresAtUtc" data,Globalization.CultureInfo.InvariantCulture)
        token <- access
    let renew (ct:CancellationToken) = task {
        if token<>"" && DateTimeOffset.UtcNow.AddSeconds(20.)>=expires then
            do! gate.WaitAsync(ct)
            try
                if DateTimeOffset.UtcNow.AddSeconds(20.)>=expires then
                    use req=request "/api/auth/refresh" "POST"
                    req.Headers.Authorization <- null
                    req.Content <- new StringContent(refresh,Encoding.UTF8,"application/json")
                    use! response=http.SendAsync(req,ct)
                    if not response.IsSuccessStatusCode then failwith "Не удалось обновить сессию. Войдите снова."
                    let! json=response.Content.ReadAsStringAsync(ct)
                    remember(JsonNode.Parse json)
            finally gate.Release() |> ignore
    }
    member _.Send(path:string,verb:string,payload:string option) = task {
        do! renew CancellationToken.None
        use req = request path verb
        payload |> Option.iter(fun s -> req.Content <- new StringContent(s,Encoding.UTF8,"application/json"))
        use! response = http.SendAsync req
        response.EnsureSuccessStatusCode() |> ignore
        let! text = response.Content.ReadAsStringAsync()
        return if String.IsNullOrWhiteSpace text then null else JsonNode.Parse text
    }
    member this.Request(path:string,payload:string option) =
        this.Send(path,(if payload.IsSome then "POST" else "GET"),payload)

    member _.Download(path:string,ct:CancellationToken) = task {
        do! renew ct
        use req = request path "GET"
        use! response = http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct)
        response.EnsureSuccessStatusCode() |> ignore
        let extension =
            match response.Content.Headers.ContentType with
            | null -> failwith "Не указан тип записи"
            | mime ->
                match mime.MediaType with
                | "audio/mpeg" -> ".mp3"
                | "audio/mp4" -> ".m4a"
                | "audio/ogg" -> ".ogg"
                | "audio/aac" -> ".aac"
                | "audio/flac" -> ".flac"
                | "audio/webm" -> ".webm"
                | "audio/wav" -> ".wav"
                | _ -> failwith "Неизвестный формат записи"
        let file = Path.Combine(Path.GetTempPath(),"qsock-"+Guid.NewGuid().ToString("N")+extension)
        try
            use! src = response.Content.ReadAsStreamAsync(ct)
            use dst = new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)
            let buffer=Array.zeroCreate<byte> 65536
            let mutable more=true
            while more do
                let! count=src.ReadAsync(buffer.AsMemory(),ct)
                more <- count>0
                if dst.Position+int64 count>268435456L then failwith "Запись превышает 256 МБ"
                if more then do! dst.WriteAsync(buffer.AsMemory(0,count),ct)
            if dst.Length=0L then failwith "Запись пуста"
            return file
        with ex ->
            File.Delete file
            return raise ex
    }
    member this.Login(name,password) = task {
        let data = Json.body ["userName",name; "password",password;"deviceId",Guid.NewGuid().ToString("N");"deviceName","Q.Sock Avalonia"]
        let! result = this.Request("/api/auth/login", Some data)
        remember result
    }
    interface IDisposable with member _.Dispose() = http.Dispose()
