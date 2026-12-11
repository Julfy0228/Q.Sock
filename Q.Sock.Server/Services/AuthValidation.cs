using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Server.Services;

internal static class AuthValidation
{
    internal static readonly CredentialRules Login = Read<LoginRequest>(
        nameof(LoginRequest.UserName), nameof(LoginRequest.Password));
    internal static readonly CredentialRules Registration = Read<RegisterRequest>(
        nameof(RegisterRequest.UserName), nameof(RegisterRequest.Password)) with
        {
            DisplayName = ReadField<RegisterRequest>(nameof(RegisterRequest.DisplayName)),
        };

    internal static string LoginJson { get; } = JsonSerializer.Serialize(Login, JsonSerializerOptions.Web);
    internal static string RegistrationJson { get; } = JsonSerializer.Serialize(Registration, JsonSerializerOptions.Web);

    private static CredentialRules Read<T>(string userName, string password) =>
        new(ReadField<T>(userName), ReadField<T>(password));

    private static InputRules ReadField<T>(string name)
    {
        var property = typeof(T).GetProperty(name)
            ?? throw new InvalidOperationException($"Не найдено поле {typeof(T).Name}.{name}.");
        var minimumLength = property.GetCustomAttribute<MinLengthAttribute>();
        return new InputRules(
            property.IsDefined(typeof(RequiredAttribute)),
            minimumLength?.Length,
            property.GetCustomAttribute<StringLengthAttribute>()?.MaximumLength,
            property.GetCustomAttribute<RegularExpressionAttribute>()?.Pattern,
            minimumLength?.FormatErrorMessage(name));
    }

    internal sealed record CredentialRules(InputRules UserName, InputRules Password)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public InputRules? DisplayName { get; init; }
    }

    internal sealed record InputRules(
        bool Required,
        [property: JsonPropertyName("minlength"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? MinimumLength,
        [property: JsonPropertyName("maxlength"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? MaximumLength,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pattern,
        [property: JsonIgnore] string? MinimumLengthMessage);
}
