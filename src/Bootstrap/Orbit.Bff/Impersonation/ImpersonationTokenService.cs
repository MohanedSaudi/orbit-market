using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Orbit.Bff.Security;

namespace Orbit.Bff.Impersonation;

internal sealed class ImpersonationTokenService
{
    private readonly JsonWebTokenHandler _tokenHandler = new();
    private readonly TimeProvider _clock;
    private readonly SymmetricSecurityKey _signingKey;

    public ImpersonationTokenService(
        IOptions<BffOptions> bffOptions,
        IHostEnvironment environment,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(bffOptions);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(clock);

        _clock = clock;
        string secret = bffOptions.Value.Impersonation.SigningSecret;

        byte[] keyBytes;
        if (!string.IsNullOrWhiteSpace(secret))
        {
            keyBytes = Encoding.UTF8.GetBytes(secret);
            if (keyBytes.Length < 32)
            {
                throw new InvalidOperationException("Bff:Impersonation:SigningSecret must be at least 32 bytes.");
            }
        }
        else if (environment.IsDevelopment())
        {
            keyBytes = RandomNumberGenerator.GetBytes(32);
        }
        else
        {
            throw new InvalidOperationException("Bff:Impersonation:SigningSecret is required outside Development.");
        }

        _signingKey = new SymmetricSecurityKey(keyBytes);
    }

    public string CreateToken(ImpersonationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        DateTimeOffset now = _clock.GetUtcNow();
        SigningCredentials credentials = new(_signingKey, SecurityAlgorithms.HmacSha256);

        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = ImpersonationConstants.Issuer,
            Audience = ImpersonationConstants.Audience,
            NotBefore = context.StartedAt.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = context.ExpiresAt.UtcDateTime,
            SigningCredentials = credentials,
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["sub"] = context.SubjectKeycloakId,
                [ImpersonationConstants.SubjectIdClaim] = context.SubjectKeycloakId,
                [ImpersonationConstants.SubjectUserIdClaim] = context.SubjectUserId.ToString("D"),
                [ImpersonationConstants.ActorIdClaim] = context.ActorSubjectId,
                [ImpersonationConstants.ActorClaim] = JsonSerializer.Serialize(new { sub = context.ActorSubjectId }),
                ["jti"] = context.ImpersonationId.ToString("D"),
            },
        };

        return _tokenHandler.CreateToken(descriptor);
    }
}
