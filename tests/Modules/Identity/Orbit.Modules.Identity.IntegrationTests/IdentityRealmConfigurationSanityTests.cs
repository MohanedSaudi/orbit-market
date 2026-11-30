using System.Text.Json;

namespace Orbit.Modules.Identity.IntegrationTests;

public sealed class IdentityRealmConfigurationSanityTests
{
    [Fact]
    public void OrbitRealmJson_ExistsAndEnforcesSprint1SecurityDefaults()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        string? realmPath = null;
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "infra", "keycloak", "orbit-realm.json");
            if (File.Exists(candidate))
            {
                realmPath = candidate;
                break;
            }

            dir = dir.Parent;
        }

        Assert.NotNull(realmPath);

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(realmPath));
        JsonElement root = doc.RootElement;

        Assert.Equal("orbit", root.GetProperty("realm").GetString());
        Assert.Equal(300, root.GetProperty("accessTokenLifespan").GetInt32());
        Assert.True(root.GetProperty("revokeRefreshToken").GetBoolean());
        Assert.Equal(0, root.GetProperty("refreshTokenMaxReuse").GetInt32());
        Assert.True(root.GetProperty("verifyEmail").GetBoolean());
        Assert.True(root.GetProperty("bruteForceProtected").GetBoolean());
    }
}
