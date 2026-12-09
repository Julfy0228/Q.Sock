using NUnit.Framework;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

internal static class ApiAssert
{
    /// <summary>Ожидает ApiException с указанным кодом состояния.</summary>
    public static async Task Status(int expected, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (ApiException exception) when (exception.Status == expected)
        {
            return;
        }
        Assert.Fail($"Ожидалась ошибка API {expected}.");
    }
}
