using System.Text.Json.Serialization;

namespace Jadwalak.Api.Domain;

public sealed record ProblemDto(
    string Code,
    string MessageAr,
    string TraceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    long? CurrentVersion = null);

public sealed class ApiProblemException : Exception
{
    public ApiProblemException(
        int statusCode,
        string code,
        string messageAr,
        long? currentVersion = null) : base(messageAr)
    {
        StatusCode = statusCode;
        Code = code;
        MessageAr = messageAr;
        CurrentVersion = currentVersion;
    }

    public int StatusCode { get; }
    public string Code { get; }
    public string MessageAr { get; }
    public long? CurrentVersion { get; }
}
