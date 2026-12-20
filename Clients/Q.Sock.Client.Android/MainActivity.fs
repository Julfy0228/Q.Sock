namespace Q.Sock.Client.Android

open Android.App
open Android.Content.PM
open Avalonia.Android
open Q.Sock.Client

[<Activity(Label="Q.Sock",MainLauncher=true,Exported=true,Theme="@android:style/Theme.Material.NoActionBar",
          ConfigurationChanges=(ConfigChanges.Orientation ||| ConfigChanges.ScreenSize ||| ConfigChanges.UiMode))>]
type MainActivity() =
    inherit AvaloniaMainActivity<App>()
