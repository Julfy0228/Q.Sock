using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Display;
using Android.Media;
using Android.Media.Projection;
using Android.OS;
using Android.Views;
using System.Diagnostics;

namespace Q.Sock.Android;

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMediaProjection)]
public sealed class ProjectionCaptureService : Service, ImageReader.IOnImageAvailableListener
{
    private const string Channel = "screen_share";
    private MediaProjection? projection;
    private VirtualDisplay? display;
    private ImageReader? frames;
    private HandlerThread? frameThread;
    private Handler? frameHandler;
    private Bitmap? bitmap;
    private long lastFrame;
    public static event Action<string>? Frame;
    public static event Action? Stopped;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        try
        {
            if (projection is not null)
                return StartCommandResult.NotSticky;
            var notification = CreateNotification();
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                StartForeground(8, notification, ForegroundService.TypeMediaProjection);
            else
                StartForeground(8, notification);
            if (CapturePermission(intent) is not { } permission ||
                GetSystemService(MediaProjectionService) is not MediaProjectionManager manager)
            {
                StopSelf();
                return StartCommandResult.NotSticky;
            }
            projection = manager.GetMediaProjection((int)Result.Ok, permission);
            StartCapture();
        }
        catch (Exception error)
        {
            global::Android.Util.Log.Warn("QSock", $"Screen capture: {error.Message}");
            StopSelf();
        }
        return StartCommandResult.NotSticky;
    }

    private static Intent? CapturePermission(Intent? intent)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            return intent?.GetParcelableExtra("permission", Java.Lang.Class.FromType(typeof(Intent))) as Intent;
        return intent?.GetParcelableExtra("permission") as Intent;
    }

    private void StartCapture()
    {
        if (projection is null || Resources?.DisplayMetrics is not { } metrics)
        {
            StopSelf();
            return;
        }
        var scale = Math.Min(1d, 720d / Math.Max(metrics.WidthPixels, metrics.HeightPixels));
        var width = Math.Max(1, (int)(metrics.WidthPixels * scale));
        var height = Math.Max(1, (int)(metrics.HeightPixels * scale));
        frameThread = new HandlerThread("Q.Sock screen");
        frameThread.Start();
        frameHandler = new Handler(frameThread.Looper!);
        frames = ImageReader.NewInstance(width, height, (ImageFormatType)Format.Rgba8888, 2);
        frames.SetOnImageAvailableListener(this, frameHandler);
        projection.RegisterCallback(new ProjectionCallback(this), new Handler(Looper.MainLooper!));
        display = projection.CreateVirtualDisplay("Q.Sock", width, height, (int)metrics.DensityDpi,
            (DisplayFlags)VirtualDisplayFlags.AutoMirror, frames.Surface, null, frameHandler);
    }

    public void OnImageAvailable(ImageReader? reader)
    {
        try
        {
            using var image = reader?.AcquireLatestImage();
            if (image is null)
                return;
            try
            {
                var now = Stopwatch.GetTimestamp();
                if (now - lastFrame < Stopwatch.Frequency / 8)
                    return;
                lastFrame = now;
                var plane = image.GetPlanes()?.FirstOrDefault();
                if (plane?.Buffer is not { } buffer)
                    return;
                var strideWidth = plane.RowStride / plane.PixelStride;
                if (bitmap is null || bitmap.Width != strideWidth || bitmap.Height != image.Height)
                {
                    bitmap?.Dispose();
                    bitmap = Bitmap.CreateBitmap(strideWidth, image.Height, Bitmap.Config.Argb8888!);
                }
                if (bitmap is null)
                    return;
                bitmap.CopyPixelsFromBuffer(buffer);
                using var output = new MemoryStream();
                if (strideWidth == image.Width)
                    bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 65, output);
                else
                {
                    using var cropped = Bitmap.CreateBitmap(bitmap, 0, 0, image.Width, image.Height);
                    cropped.Compress(Bitmap.CompressFormat.Jpeg!, 65, output);
                }
                Frame?.Invoke(Convert.ToBase64String(output.ToArray()));
            }
            finally
            {
                image.Close();
            }
        }
        catch (Exception error)
        {
            global::Android.Util.Log.Warn("QSock", $"Screen frame: {error.Message}");
        }
    }

    private Notification CreateNotification()
    {
        Notification.Builder builder;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            var manager = (NotificationManager)GetSystemService(NotificationService)!;
            using var channel = new NotificationChannel(Channel, "Демонстрация экрана", NotificationImportance.Low);
            manager.CreateNotificationChannel(channel);
            builder = new Notification.Builder(this, Channel);
        }
        else
            builder = new Notification.Builder(this);
        return builder.SetSmallIcon(global::Android.Resource.Drawable.IcMenuCamera)!
            .SetContentTitle("Q.Sock показывает экран")!
            .SetOngoing(true)!
            .Build();
    }

    public override void OnDestroy()
    {
        display?.Release();
        projection?.Stop();
        frameHandler?.Post(() =>
        {
            frames?.Close();
            bitmap?.Dispose();
            frameThread?.QuitSafely();
        });
        Stopped?.Invoke();
        base.OnDestroy();
    }

    private sealed class ProjectionCallback(ProjectionCaptureService owner) : MediaProjection.Callback
    {
        public override void OnStop() => owner.StopSelf();
    }
}
