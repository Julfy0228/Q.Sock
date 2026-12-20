module Q.Sock.Client.Windows.Program
open System
open Avalonia
open Q.Sock.Client

[<EntryPoint;STAThread>]
let main args =
    Audio.player <- Some(new Q.Sock.Client.Windows.WindowsAudio())
    AppBuilder.Configure<App>().UseWin32().UseSkia().StartWithClassicDesktopLifetime(args)
