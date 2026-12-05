using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using Q.Sock.Core;
using System.Net;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Browser;

internal static partial class BrowserStorage
{
    [JSImport("isEmbeddedCall", "qsock")]
    public static partial bool IsEmbeddedCall();

    [JSImport("origin", "qsock")]
    public static partial string Origin();

    [JSImport("readAccounts", "qsock")]
    public static partial string ReadAccounts();

    [JSImport("writeAccounts", "qsock")]
    public static partial void WriteAccounts(string value);

    [JSImport("refreshAccount", "qsock")]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    public static partial Task<string> RefreshAccount(string sessionId, string refreshToken);

    [JSImport("deviceId", "qsock")]
    public static partial string DeviceId();

    [JSImport("receiveLaunch", "qsock")]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    public static partial Task<string> ReceiveLaunch();

    [JSImport("closeHostedCall", "qsock")]
    public static partial void CloseHostedCall();

    [JSImport("setHostedCallExpanded", "qsock")]
    public static partial void SetHostedCallExpanded(bool expanded);
}

public sealed class BrowserAccountRepository : IAccountRepository, IAccountSessionRefresh
{
    public Task<List<SavedAccount>> LoadAsync()
    {
        var records =
            JsonSerializer.Deserialize(
                BrowserStorage.ReadAccounts(),
                BrowserJsonContext.Default.ListBrowserAccount
            ) ?? [];
        var accounts = records
            .Where(record => record.ServerUrl == BrowserStorage.Origin())
            .Select(record => new SavedAccount
            {
                ServerUrl = record.ServerUrl,
                UserName = record.UserName,
                Portrait = record.Portrait,
                SessionId = record.SessionId,
                ExpiresAtUtc = record.ExpiresAtUtc,
                AccessToken = record.AccessToken,
                RefreshToken = record.RefreshToken,
            })
            .ToList();
        return Task.FromResult(accounts);
    }

    public Task SaveAsync(IEnumerable<SavedAccount> accounts)
    {
        var records = accounts
            .Where(account => account.ServerUrl == BrowserStorage.Origin())
            .Select(account => new BrowserAccount
            {
                ServerUrl = account.ServerUrl,
                UserName = account.UserName,
                Portrait = account.Portrait,
                SessionId = account.SessionId,
                ExpiresAtUtc = account.ExpiresAtUtc,
                AccessToken = account.AccessToken,
                RefreshToken = account.RefreshToken,
            })
            .ToList();
        BrowserStorage.WriteAccounts(
            JsonSerializer.Serialize(records, BrowserJsonContext.Default.ListBrowserAccount)
        );
        return Task.CompletedTask;
    }

    public async Task<AuthResponse> RefreshSessionAsync(AuthResponse session, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = JsonSerializer.Deserialize(
            await BrowserStorage.RefreshAccount(session.SessionId.ToString(), session.RefreshToken).WaitAsync(cancellationToken),
            BrowserJsonContext.Default.BrowserRefreshResult);
        if (result is { Status: 200, Session: { } renewed })
            return renewed;
        if (result is { Status: > 0 })
            throw new ApiResponseException("Не удалось обновить сеанс.", (HttpStatusCode)result.Status);
        throw new HttpRequestException("Сервер сохранённого аккаунта недоступен.");
    }

    public Task<string> GetOrCreateDeviceIdAsync() => Task.FromResult(BrowserStorage.DeviceId());
}

internal sealed record BrowserRefreshResult(int Status, AuthResponse? Session);

internal sealed class BrowserAccount
{
    public string ServerUrl { get; set; } = "";
    public string UserName { get; set; } = "";
    public SavedAccountPortrait? Portrait { get; set; }
    public Guid SessionId { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
}
