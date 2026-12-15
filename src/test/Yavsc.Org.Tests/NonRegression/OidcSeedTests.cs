using IdentityServer8.EntityFramework.DbContexts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Yavsc.Org.Tests;
using Xunit;

namespace Yavsc
{
    /// <summary>
    /// Non-regression tests for the IdentityServer8 configuration seed.
    /// Today (2026-06-25) we hit a runtime crash on prod because the
    /// seed attempted to insert 'openid' / 'profile' both as
    /// IdentityResources and as ApiScopes:
    ///
    ///   Found identity scopes and API scopes that use the same names.
    ///   This is an invalid configuration. Use different names for
    ///   identity scopes and API scopes. Scopes found: openid, profile
    ///
    /// These tests pin the invariants that prevent that mistake from
    /// regressing: the application-defined scope list must never
    /// contain names that collide with identity scopes, every entry
    /// must reference an ApiResource, and the seed's translation to
    /// SQL must stay valid.
    /// </summary>
    [Trait("Category", "non-reg")]
    [Trait("regression", "OIDC seed")]
    [Collection("Yavsc Server")]
    public class OidcSeedTests
    {
        // Identity scopes that IdentityServer8 manages on its own. They
        // must never appear in Constants.BuildInApiScopes nor in
        // Constants.ApiResourcesScopes — an ApiScope that shares its
        // Name with an IdentityResource prevents the host from starting.
        private static readonly string[] ReservedIdentityScopeNames =
        {
            "openid",
            "profile",
            "offline_access"
        };

        [Fact]
        public void BuildInApiScopes_DoesNotContainIdentityScopes()
        {
            foreach (var reserved in ReservedIdentityScopeNames)
            {
                Assert.DoesNotContain(reserved, Org.Constants.BuildInApiScopes);
            }
        }

        [Fact]
        public void ApiResourcesScopes_DoesNotContainIdentityScopes()
        {
            foreach (var reserved in ReservedIdentityScopeNames)
            {
                foreach (var spec in Org.Constants.ApiResourcesScopes)
                {
                    Assert.NotEqual(reserved, spec.ScopeName);
                }
            }
        }

        [Fact]
        public void ApiResourcesScopes_EveryEntryReferencesAUniqueResource()
        {
            // Same ScopeName appearing twice would mean two ApiScopes
            // (and two ApiResourceScopes rows) trying to claim the same
            // name — IdentityServer8 would reject that on startup.
            var scopeNames = Org.Constants.ApiResourcesScopes
                .Select(s => s.ScopeName)
                .ToList();
            Assert.Equal(scopeNames.Count, scopeNames.Distinct().Count());

            // Same ResourceName appearing twice would mean two
            // ApiResources rows with the same Name — the EF seed would
            // crash on the unique index.
            var resourceNames = Org.Constants.ApiResourcesScopes
                .Select(s => s.ResourceName)
                .ToList();
            Assert.Equal(resourceNames.Count, resourceNames.Distinct().Count());
        }

        [Fact]
        public void ApiResourcesScopes_EveryEntryHasNonEmptyStrings()
        {
            // An empty ScopeName or ResourceName silently produces an
            // ApiScope / ApiResource row with no key, which breaks the
            // scope validator's string-based lookup later on.
            foreach (var spec in Org.Constants.ApiResourcesScopes)
            {
                Assert.False(string.IsNullOrWhiteSpace(spec.ScopeName),
                    $"ScopeName must be set (got '{spec.ScopeName}')");
                Assert.False(string.IsNullOrWhiteSpace(spec.ResourceName),
                    $"ResourceName must be set (got '{spec.ResourceName}')");
                Assert.False(string.IsNullOrWhiteSpace(spec.ResourceDisplayName),
                    $"ResourceDisplayName must be set (got '{spec.ResourceDisplayName}')");
            }
        }

        [Fact]
        public void ApiResourcesScopes_IsNotEmpty()
        {
            // Belt and braces: if someone ever wipes the list thinking
            // it's stale, this test forces them to be explicit about it.
            Assert.NotEmpty(Org.Constants.ApiResourcesScopes);
        }

        [Fact]
        public async Task PostIt_client_keeps_sessions_refreshable_for_shared_native_clients()
        {
            using var factory = new TestWebApplicationFactory();
            await using var scope = factory.Services.CreateAsyncScope();
            var configDb = scope.ServiceProvider.GetRequiredService<ConfigurationDbContext>();

            var client = await configDb.Clients
                .AsNoTracking()
                .SingleAsync(c => c.ClientId == "postit", TestContext.Current.CancellationToken);

            Assert.True(client.AllowOfflineAccess);
            Assert.Equal(0, client.AccessTokenType);
            Assert.Equal(60 * 60, client.AccessTokenLifetime);
            Assert.Equal(0, client.RefreshTokenUsage);
            Assert.Equal(0, client.RefreshTokenExpiration);
            Assert.Equal(30 * 24 * 60 * 60, client.SlidingRefreshTokenLifetime);
            Assert.Equal(365 * 24 * 60 * 60, client.AbsoluteRefreshTokenLifetime);
            Assert.True(client.UpdateAccessTokenClaimsOnRefresh);
        }
    }
}
