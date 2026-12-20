namespace Q.Sock.Client

/// Local file playback. Methods and events run on the UI thread.
type IAudioPlayer =
    abstract Open: string -> unit
    abstract Play: unit -> unit
    abstract Pause: unit -> unit
    abstract Stop: unit -> unit
    abstract Seek: float -> unit
    abstract Volume: float with set
    abstract Position: float
    abstract Duration: float
    abstract Playing: bool
    abstract Ended: IEvent<unit>
    abstract Failed: IEvent<string>

module Audio =
    let mutable player: IAudioPlayer option = None
