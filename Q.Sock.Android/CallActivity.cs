using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media.Projection;
using Android.OS;
using Android.Views;
using Android.Webkit;

namespace Q.Sock.Android;

[Activity(Exported = false, Label = "Звонок Q.Sock", Theme = "@style/Theme.AppCompat.DayNight.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation |
    ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode)]
public sealed class CallActivity : Activity
{
    private const int MediaPermissionRequest = 41;
    private const int ProjectionRequest = 42;
    private WebView? browser;
    private Uri? server;
    private PermissionRequest? permission;
    private bool requestingProjection;
    private bool acceptingFrames;

    internal static Task Open(Guid callId, Uri address)
    {
        var activity = MainActivity.Active ?? throw new InvalidOperationException("Приложение свернуто.");
        var intent = new Intent(activity, typeof(CallActivity));
        intent.PutExtra("address", address.AbsoluteUri);
        activity.StartActivity(intent);
        return Task.CompletedTask;
    }

    protected override void OnCreate(Bundle? state)
    {
        RequestWindowFeature(WindowFeatures.NoTitle);
        base.OnCreate(state);
        if (!Uri.TryCreate(Intent?.GetStringExtra("address"), UriKind.Absolute, out server) ||
            server.Scheme is not ("http" or "https"))
        {
            Finish();
            return;
        }
        var dark = (Resources?.Configuration?.UiMode & global::Android.Content.Res.UiMode.NightMask)
            == global::Android.Content.Res.UiMode.NightYes;
        var background = global::Android.Graphics.Color.ParseColor(dark ? "#313338" : "#F8F9FC");
        browser = new WebView(this);
        browser.SetBackgroundColor(background);
        browser.VerticalScrollBarEnabled = false;
        browser.HorizontalScrollBarEnabled = false;
        browser.ScrollBarStyle = ScrollbarStyles.InsideOverlay;
        browser.Settings.JavaScriptEnabled = true;
        browser.Settings.DomStorageEnabled = true;
        browser.Settings.MediaPlaybackRequiresUserGesture = false;
        browser.Settings.AllowFileAccess = false;
        browser.Settings.AllowContentAccess = false;
        browser.SetWebViewClient(new CallNavigation(this));
        browser.SetWebChromeClient(new CallChrome(this));
        SetContentView(browser);
        ProjectionCaptureService.Frame += DisplayFrame;
        ProjectionCaptureService.Stopped += ProjectionStopped;
        browser.LoadUrl(server.AbsoluteUri);
    }

    private bool IsServer(string? address) =>
        server is not null && Uri.TryCreate(address, UriKind.Absolute, out var target) &&
        string.Equals(server.GetLeftPart(UriPartial.Authority),
            target.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);

    private void RequestMedia(PermissionRequest request)
    {
        if (!IsServer(request.Origin?.ToString()) || permission is not null)
        {
            request.Deny();
            return;
        }
        var required = (request.GetResources() ?? [])
            .Select(resource => resource switch
            {
                PermissionRequest.ResourceAudioCapture => Manifest.Permission.RecordAudio,
                PermissionRequest.ResourceVideoCapture => Manifest.Permission.Camera,
                _ => null,
            })
            .Where(item => item is not null)
            .OfType<string>()
            .Where(item => CheckSelfPermission(item) != Permission.Granted)
            .Distinct()
            .ToArray();
        if (required.Length == 0)
            GrantMedia(request);
        else
        {
            permission = request;
            RequestPermissions(required, MediaPermissionRequest);
        }
    }

    private void GrantMedia(PermissionRequest request)
    {
        var granted = (request.GetResources() ?? []).Where(resource => resource switch
        {
            PermissionRequest.ResourceAudioCapture => CheckSelfPermission(Manifest.Permission.RecordAudio) == Permission.Granted,
            PermissionRequest.ResourceVideoCapture => CheckSelfPermission(Manifest.Permission.Camera) == Permission.Granted,
            _ => false,
        }).ToArray();
        if (granted.Length == 0)
            request.Deny();
        else
            request.Grant(granted);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] results)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, results);
        if (requestCode == MediaPermissionRequest && permission is { } request)
        {
            permission = null;
            GrantMedia(request);
        }
    }

    private void StartProjection()
    {
        if (requestingProjection || acceptingFrames)
            return;
        if (GetSystemService(MediaProjectionService) is not MediaProjectionManager manager)
        {
            browser?.EvaluateJavascript("window.qsockAndroidProjection?.failed()", null);
            return;
        }
        requestingProjection = true;
        StartActivityForResult(manager.CreateScreenCaptureIntent(), ProjectionRequest);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != ProjectionRequest || !requestingProjection)
            return;
        requestingProjection = false;
        if (resultCode != Result.Ok || data is null || IsFinishing)
        {
            browser?.EvaluateJavascript("window.qsockAndroidProjection?.failed()", null);
            return;
        }
        acceptingFrames = true;
        var service = new Intent(this, typeof(ProjectionCaptureService));
        service.PutExtra("permission", data);
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            StartForegroundService(service);
        else
            StartService(service);
    }

    private void DisplayFrame(string image) => RunOnUiThread(() =>
    {
        if (acceptingFrames && !IsFinishing)
            browser?.EvaluateJavascript($"window.qsockAndroidProjection?.frame('{image}')", null);
    });

    private void ProjectionStopped() => RunOnUiThread(() =>
    {
        acceptingFrames = false;
        browser?.EvaluateJavascript("window.qsockAndroidProjection?.ended()", null);
    });

    protected override void OnDestroy()
    {
        acceptingFrames = false;
        ProjectionCaptureService.Frame -= DisplayFrame;
        ProjectionCaptureService.Stopped -= ProjectionStopped;
        StopService(new Intent(this, typeof(ProjectionCaptureService)));
        permission?.Deny();
        browser?.StopLoading();
        browser?.Destroy();
        browser = null;
        base.OnDestroy();
    }

    private sealed class CallNavigation(CallActivity activity) : WebViewClient
    {
        public override bool ShouldOverrideUrlLoading(WebView? view, IWebResourceRequest? request) =>
            request?.IsForMainFrame == true && !activity.IsServer(request.Url?.ToString());

        public override void OnPageFinished(WebView? view, string? url)
        {
            if (activity.IsServer(url))
                view?.EvaluateJavascript("window.qsockAndroidCall = true; window.qsockAndroidCallHostCanClose = true", null);
        }
    }

    private sealed class CallChrome(CallActivity activity) : WebChromeClient
    {
        public override void OnPermissionRequest(PermissionRequest? request)
        {
            if (request is not null)
                activity.RequestMedia(request);
        }

        public override void OnPermissionRequestCanceled(PermissionRequest? request)
        {
            if (activity.permission == request)
                activity.permission = null;
        }

        public override bool OnJsPrompt(WebView? view, string? url, string? message, string? value, JsPromptResult? result)
        {
            if (!activity.IsServer(url) || result is null)
                return base.OnJsPrompt(view, url, message, value, result);
            switch (message)
            {
                case "qsock-call-ended":
                    result.Confirm("ok");
                    activity.Finish();
                    return true;
                case "qsock-screen-start":
                    result.Confirm("ok");
                    activity.StartProjection();
                    return true;
                case "qsock-screen-stop":
                    result.Confirm("ok");
                    activity.requestingProjection = false;
                    activity.acceptingFrames = false;
                    activity.StopService(new Intent(activity, typeof(ProjectionCaptureService)));
                    return true;
                default:
                    return base.OnJsPrompt(view, url, message, value, result);
            }
        }
    }
}
