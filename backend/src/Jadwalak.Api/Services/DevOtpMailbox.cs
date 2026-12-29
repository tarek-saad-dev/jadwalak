using System.Collections.Concurrent;
using System.Text.Json;

namespace Jadwalak.Api.Services;

/// <summary>
/// Development-only isolated OTP delivery adapter (Section 8).
/// Never returns OTP codes in API responses and never prints OTP codes to logs.
/// Refuses to activate outside Development or Testing environments.
/// </summary>
public interface IOtpDeliveryAdapter
{
    Task DeliverAsync(string phoneE164, Guid challengeId, string code, DateTimeOffset expiresAt, CancellationToken ct = default);
}

public sealed class DevOtpMailbox : IOtpDeliveryAdapter
{
    private readonly string _mailboxFilePath;
    private readonly bool _isAllowedEnvironment;
    private readonly ConcurrentDictionary<Guid, string> _inMemory = new();
    private readonly SemaphoreSlim _fileLock = new(1, 1);

    public DevOtpMailbox(IHostEnvironment env, IConfiguration config)
    {
        _isAllowedEnvironment = env.IsDevelopment() || env.IsEnvironment("Testing");
        _mailboxFilePath = config["DevOtpMailboxPath"]
            ?? Path.Combine(env.ContentRootPath, ".dev-otp-mailbox.json");
    }

    public async Task DeliverAsync(
        string phoneE164,
        Guid challengeId,
        string code,
        DateTimeOffset expiresAt,
        CancellationToken ct = default)
    {
        if (!_isAllowedEnvironment)
        {
            throw new InvalidOperationException(
                "DevOtpMailbox is strictly forbidden outside Development/Testing environments.");
        }

        _inMemory[challengeId] = code;

        await _fileLock.WaitAsync(ct);
        try
        {
            var payload = new
            {
                phone = phoneE164,
                challengeId,
                code,
                expiresAt,
                updatedAt = DateTimeOffset.UtcNow,
            };
            await File.WriteAllTextAsync(_mailboxFilePath, JsonSerializer.Serialize(payload), ct);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    /// <summary>Used by automated integration tests to read the delivered code from the isolated dev mailbox.</summary>
    public string? TryReadCode(Guid challengeId) =>
        _inMemory.TryGetValue(challengeId, out var code) ? code : null;
}
