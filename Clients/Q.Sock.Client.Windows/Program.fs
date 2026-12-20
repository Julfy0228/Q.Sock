module Q.Sock.Client.Windows.Program
open System
open Avalonia
open Q.Sock.Client

[<EntryPoint;STAThread>]
let main args =
    AppBuilder.Configure<App>().UseWin32().UseSkia().StartWithClassicDesktopLifetime(args)
