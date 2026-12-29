using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

public sealed class AuthService(
    JadwalakDbContext db,
    IClock clock,
    IOtpDeliveryAdapter otpDelivery)
{
    private static readonly Regex PhoneE164Regex = new(@"^\+[1-9][0-9]{7,14}$", RegexOptions.Compiled);
    private static readonly Regex SixDigitRegex = new(@"^[0-9]{6}$", RegexOptions.Compiled);

    public static string Sha256Hex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();

    /// <summary>
    /// POST /v1/auth/challenges — Uniform response (does not reveal whether phone is registered).
    /// </summary>
    public async Task<ChallengeDto> CreateChallengeAsync(ChallengeInDto input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Phone) || !PhoneE164Regex.IsMatch(input.Phone))
        {
            throw new ApiProblemException(422, "INVALID_INPUT", "صيغة رقم الهاتف غير صحيحة (مثال: +201012004500).");
        }

        var now = clock.UtcNow;
        var recentCount = await db.AuthChallenges
            .CountAsync(c => c.PhoneE164 == input.Phone && c.CreatedAt >= now.AddMinutes(-5), ct);
        if (recentCount >= 10)
        {
            throw new ApiProblemException(429, "RATE_LIMITED", "تم تجاوز حد طلبات رمز التحقق مؤقتًا. يرجى الانتظار.");
        }

        var account = await db.Accounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.PhoneE164 == input.Phone && a.IsActive, ct);

        var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var challengeId = Guid.NewGuid();
        var expiresAt = now.AddMinutes(5);

        db.AuthChallenges.Add(new AuthChallenge
        {
            Id = challengeId,
            AccountId = account?.Id,
            PhoneE164 = input.Phone,
            CodeHash = Sha256Hex(code),
            Attempts = 0,
            ExpiresAt = expiresAt,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        if (account is not null)
        {
            await otpDelivery.DeliverAsync(input.Phone, challengeId, code, expiresAt, ct);
        }

        return new ChallengeDto(challengeId, expiresAt);
    }

    /// <summary>
    /// POST /v1/auth/verify — Single-use OTP verification, 3 attempts max, issues revocable Bearer token.
    /// </summary>
    public async Task<SessionDto> VerifyChallengeAsync(VerifyDto input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Code) || !SixDigitRegex.IsMatch(input.Code))
        {
            throw new ApiProblemException(422, "INVALID_INPUT", "يرجى إدخال رمز تحقق مكوّن من 6 أرقام.");
        }

        var now = clock.UtcNow;
        var ch = await db.AuthChallenges.FirstOrDefaultAsync(c => c.Id == input.ChallengeId, ct);
        if (ch is null || ch.ConsumedAt is not null || ch.ExpiresAt <= now || ch.Attempts >= 3)
        {
            throw new ApiProblemException(422, "INVALID_CHALLENGE", "انتهت صلاحية رمز التحقق أو استُخدم مسبقًا.");
        }

        var codeHash = Sha256Hex(input.Code);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(codeHash),
                Encoding.UTF8.GetBytes(ch.CodeHash)))
        {
            ch.Attempts += 1;
            await db.SaveChangesAsync(ct);
            throw new ApiProblemException(422, "INVALID_CODE", "رمز التحقق غير صحيح.");
        }

        if (ch.AccountId is null)
        {
            ch.Attempts += 1;
            await db.SaveChangesAsync(ct);
            throw new ApiProblemException(422, "INVALID_CODE", "رمز التحقق غير صحيح.");
        }

        var account = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == ch.AccountId.Value && a.IsActive, ct);
        if (account is null)
        {
            throw new ApiProblemException(403, "FORBIDDEN", "الحساب غير نشط.");
        }

        var facility = await db.Facilities.AsNoTracking().FirstAsync(f => f.Id == account.FacilityId, ct);

        ch.ConsumedAt = now;
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var expiresAt = now.AddHours(12);

        db.UserSessions.Add(new UserSession
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            TokenHash = Sha256Hex(rawToken),
            ExpiresAt = expiresAt,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        return new SessionDto(
            AccessToken: rawToken,
            ExpiresAt: expiresAt,
            Identity: new IdentityDto(
                AccountId: account.Id,
                EmployeeId: account.EmployeeId,
                DisplayName: account.DisplayName,
                Role: account.Role,
                Zone: facility.TimeZone));
    }

    public async Task<(Account Account, UserSession Session, Facility Facility)> AuthenticateBearerAsync(
        string? authHeader,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            throw new ApiProblemException(401, "SESSION_EXPIRED", "الجلسة غير موجودة أو منتهية. يرجى تسجيل الدخول.");
        }

        var rawToken = authHeader["Bearer ".Length..].Trim();
        if (string.IsNullOrEmpty(rawToken))
        {
            throw new ApiProblemException(401, "SESSION_EXPIRED", "رمز الجلسة غير صالح.");
        }

        var now = clock.UtcNow;
        var tokenHash = Sha256Hex(rawToken);
        var session = await db.UserSessions
            .FirstOrDefaultAsync(s => s.TokenHash == tokenHash && s.RevokedAt == null && s.ExpiresAt > now, ct);
        if (session is null)
        {
            throw new ApiProblemException(401, "SESSION_EXPIRED", "انتهت صلاحية الجلسة. يرجى تسجيل الدخول مجددًا.");
        }

        var account = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == session.AccountId && a.IsActive, ct);
        if (account is null)
        {
            throw new ApiProblemException(401, "SESSION_EXPIRED", "تم تعطيل الحساب.");
        }

        var facility = await db.Facilities.AsNoTracking().FirstAsync(f => f.Id == account.FacilityId, ct);
        return (account, session, facility);
    }

    public async Task LogoutAsync(UserSession session, CancellationToken ct)
    {
        session.RevokedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
