namespace Q.Sock.Client.Android

open Android.App
open Android.Content.PM
open Avalonia.Android
open Q.Sock.Client

[<Activity(Label="Q.Sock",MainLauncher=true,Exported=true,Theme="@style/Theme.AppCompat.NoActionBar",
          ConfigurationChanges=(ConfigChanges.Orientation ||| ConfigChanges.ScreenSize ||| ConfigChanges.UiMode))>]
type MainActivity() =
    inherit AvaloniaMainActivity<App>()
    let audio = new AndroidAudio() :> IAudioPlayer
    override this.OnCreate(state) =
        Audio.player <- Some audio
        base.OnCreate(state)
    override this.OnDestroy() =
        audio.Stop()
        if Audio.player |> Option.exists(fun p -> obj.ReferenceEquals(p,audio)) then
            Audio.player <- None
        base.OnDestroy()
