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
    IOtpDeliveryAdapter otpDelivery,
    IHostEnvironment env)
{
    public const string DevDefaultPassword = "Jadwalak@2026";
    private static readonly Regex PhoneE164Regex = new(@"^\+[1-9][0-9]{7,14}$", RegexOptions.Compiled);
    private static readonly Regex SixDigitRegex = new(@"^[0-9]{6}$", RegexOptions.Compiled);

    public static string Sha256Hex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();

    public static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            100_000,
            HashAlgorithmName.SHA256,
            32);
        return $"pbkdf2$100000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string storedHash)
    {
        var parts = storedHash.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2" || !int.TryParse(parts[1], out var iterations))
            return false;
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch { return false; }

        var actual = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>
    /// POST /v1/auth/login — Direct phone + password login (no OTP required for initial pilot).
    /// Enforces PBKDF2-SHA256 verification and 5-attempt temporary lockout.
    /// </summary>
    public async Task<SessionDto> LoginWithPasswordAsync(PasswordLoginDto input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Phone) || !PhoneE164Regex.IsMatch(input.Phone.Trim()))
            throw new ApiProblemException(422, "INVALID_INPUT", "صيغة رقم الهاتف غير صحيحة (مثال: +201012004500).");
        if (string.IsNullOrWhiteSpace(input.Password) || input.Password.Length < 4)
            throw new ApiProblemException(422, "INVALID_INPUT", "يرجى إدخال كلمة المرور.");

        var now = clock.UtcNow;
        var phone = input.Phone.Trim();
        var account = await db.Accounts
            .FirstOrDefaultAsync(a => a.PhoneE164 == phone && a.IsActive, ct);

        if (account is null)
            throw new ApiProblemException(401, "INVALID_CREDENTIALS", "رقم الهاتف أو كلمة المرور غير صحيحة.");

        if (account.LockedUntil.HasValue && account.LockedUntil.Value > now)
            throw new ApiProblemException(429, "ACCOUNT_LOCKED", "تم إيقاف محاولات الدخول مؤقتًا لعدة دقائق بسبب محاولات خاطئة متكررة.");

        bool valid;
        if (!string.IsNullOrEmpty(account.PasswordHash))
        {
            valid = VerifyPassword(input.Password, account.PasswordHash);
        }
        else if (env.IsDevelopment() || env.IsEnvironment("Testing"))
        {
            // Dev/Testing bootstrap only: accept default dev password and immediately persist PBKDF2 hash
            valid = input.Password == DevDefaultPassword;
            if (valid)
                account.PasswordHash = HashPassword(input.Password);
        }
        else
        {
            // Production strictly requires a real stored password_hash
            valid = false;
        }

        if (!valid)
        {
            account.FailedLoginAttempts += 1;
            if (account.FailedLoginAttempts >= 5)
            {
                account.LockedUntil = now.AddMinutes(5);
                account.FailedLoginAttempts = 0;
            }
            await db.SaveChangesAsync(ct);
            throw new ApiProblemException(401, "INVALID_CREDENTIALS", "رقم الهاتف أو كلمة المرور غير صحيحة.");
        }

        account.FailedLoginAttempts = 0;
        account.LockedUntil = null;

        var facility = await db.Facilities.AsNoTracking().FirstAsync(f => f.Id == account.FacilityId, ct);
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var expiresAt = now.AddHours(24);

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
