using System.Net;

namespace Q.Sock.Core;

public sealed class ApiResponseException(string message, HttpStatusCode statusCode)
    : HttpRequestException(message, null, statusCode);
