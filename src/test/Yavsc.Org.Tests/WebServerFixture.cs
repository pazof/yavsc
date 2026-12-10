using IdentityServer8.EntityFramework.Entities;
using IdentityServer8.EntityFramework.Mappers;
using IdentityServer8.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Sockets;
using Yavsc.Extensions;
using Yavsc.Interfaces;
using Yavsc.Models;
using Yavsc.Server.Helpers;
using Yavsc.Tests.Shared;
using Client = IdentityServer8.EntityFramework.Entities.Client;
using Yavsc.Org.Tests.Fakes;
using Xunit;

namespace Yavsc.Org.Tests;

/// <summary>
/// Specialisation of <see cref="WebHostFixture"/> for the Yavsc.Org
/// host. Adds:
/// <list type="bullet">
///   <item><description>In-memory configuration (<c>ConnectionStrings</c>,
///   <c>Smtp</c>) before <c>ConfigureWebAppServices</c> runs.</description></item>
///   <item><description>Test-only <see cref="TestAuthPolicyProvider"/>
///   (from <c>Yavsc.Tests.Shared</c>) swapped in for
///   <see cref="IAuthorizationPolicyProvider"/>.</description></item>
///   <item><description>Recording <see cref="RecordingSmtpClientFactory"/>
///   fake for <see cref="ISmtpClientFactory"/>.</description></item>
///   <item><description>IdentityServer8 client + API scope + test user
///   seeded into the in-memory database.</description></item>
/// </list>
/// All cross-cutting Kestrel / cert / address plumbing is inherited
/// from <see cref="WebHostFixture"/>.
/// </summary>
[CollectionDefinition("Yavsc Server")]
public sealed class WebServerFixture : WebHostFixture
{
    private static readonly int _httpsPort = GetAvailableLoopbackPort();

    // One in-memory database name for the whole process: WebHostFixture
    // is a per-process singleton (see _app, _isInitialized, _sharedServices
    // in the base class), so every WebServerFixture instance shares the
    // same backing store. That is intentional — the "Yavsc Server" test
    // collection groups tests that should see the same seeded state, and
    // re-initialising the store per fixture would just regress the
    // order-dependence we are trying to eliminate. The GUID still matters
    // because TestWebApplicationFactory and WebServerFixture must not
    // collide in the in-memory store; see InMemoryDatabaseName.
    private static readonly string _fixtureId = Guid.NewGuid().ToString("N");

    protected override int HttpsPort => _httpsPort;

    private static IConfiguration? _sharedConfiguration;
    private static SiteSettings? _sharedSiteSettings;
    private static ILogger? _sharedLogger;
    private static string? _sharedTestClientId;
    private static string? _sharedTestClientSecret;
    private static string? _sharedTestingUserName;
    private static string? _sharedTestingUserPassword;
    private static string? _sharedTestingUserEmail;
    private static string? _sharedHttpsAuthority;
    private static RecordingSmtpClientFactory? _sharedSmtpClientFactory;

    public IConfiguration? Configuration { get; private set; }
    public string? TestClientId { get; private set; }
    public string? TestClientSecret { get; set; }
    public string? TestingUserName { get; private set; }
    public string? TestingUserPassword { get; private set; }
    public string? TestingUserEmail { get; set; }
    public string? ProtectedTestingApiKey { get; internal set; }
    public ApplicationUser? TestingUser { get; private set; }
    public bool DbCreated { get; internal set; }
    public SiteSettings? SiteSettings { get; set; }
    public RecordingSmtpClientFactory? SmtpClientFactory { get; private set; }
    public ILogger? Logger { get; internal set; }

    public string? HttpsAuthority { get; private set; }

    protected override WebApplicationOptions CreateBuilderOptions()
    {
        return new WebApplicationOptions
        {
            ApplicationName = typeof(Yavsc.Program).Assembly.GetName().Name
        };
    }

    protected override WebApplication BuildApp(WebApplicationBuilder builder)
    {
        HttpsAuthority = $"https://localhost:{HttpsPort}";

        // WebApplication.CreateBuilder defaults WebRootPath to
        // {ContentRoot}/wwwroot. The test assembly runs from
        // src/Yavsc.Org.Tests/bin/.../, which has no wwwroot of
        // its own — so point the host at the Yavsc.Org project's
        // wwwroot so that ConfigurePipeline's static-assets middleware
        // can resolve it. The AddConfiguration extension takes care of
        // that plus the in-memory overrides below.
        builder.AddConfiguration(null).AddInMemoryCollection(new Dictionary<string, string?>
        {
                [$"ConnectionStrings:{Yavsc.Constants.YavscConnectionStringName}"] = InMemoryDatabaseName.For(_fixtureId),
                // SMTP test config: UserName non-null so MailSender
                // exercises the Authenticate branch — the
                // RecordingSmtpClient captures it.
                ["Smtp:Host"] = "smtp.test.local",
                ["Smtp:Port"] = "465",
                ["Smtp:UserName"] = "test-user",
                ["Smtp:Password"] = "test-pass",
                ["Site:Authority"] = HttpsAuthority
            });

        Configuration = builder.Configuration;

        // Swap the production authorization policy provider for
        // TestAuthPolicyProvider BEFORE ConfigureWebAppServices
        // runs. ConfigureWebAppServices calls builder.Build() at
        // the end, which freezes the service collection. Tests
        // can satisfy [Authorize("AdministratorOnly")] (and any
        // other policy that requires a role) by sending an
        // X-Test-Role header; the production policy is replaced
        // by the test one via the last-write-wins semantics of
        // IServiceCollection.AddSingleton.
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, TestAuthPolicyProvider>();

        // Replace the production ISmtpClientFactory (added later
        // by ConfigureWebAppServices via TryAddSingleton) with a
        // recording fake. By pre-registering here, the prod
        // TryAdd becomes a no-op and tests get a single shared
        // fake they can assert against.
        var smtpFactory = new RecordingSmtpClientFactory();
        builder.Services.AddSingleton<ISmtpClientFactory>(smtpFactory);
        _sharedSmtpClientFactory = smtpFactory;

        var app = builder.ConfigureWebAppServices();
        SiteSettings = app.Services.GetRequiredService<IOptions<SiteSettings>>().Value;

        using (var migrationScope = app.Services.CreateScope())
        {
            var db = migrationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.EnsureDeleted();
            db.Database.EnsureCreated();
            TestingUserName = "Tester";
            TestingUserPassword = "Test123!";
            TestClientId = "testClientId";
            TestingUserEmail = "test@no-reply.com";
            TestingUser = null;
            TestClientSecret = Guid.CreateVersion7().ToString();
            EnsureUser(TestingUserName, TestingUserPassword, TestingUserEmail, migrationScope);
            AddAuthorizedClient(migrationScope, TestClientId, TestClientSecret);
            TestingUser = db.Users.FirstOrDefaultAsync(u => u.UserName == TestingUserName).Result;

            // Add test API scope if it doesn't exist
            var testScope = db.ApiScopes.FirstOrDefault(s => s.Name == "test");
            if (testScope == null)
            {
                db.ApiScopes.Add(new IdentityServer8.EntityFramework.Entities.ApiScope
                {
                    Name = "test",
                    Enabled = true,
                    DisplayName = "Test API Scope",
                    Description = "Scope for testing purposes",
                    UserClaims = new List<IdentityServer8.EntityFramework.Entities.ApiScopeClaim>
                    {
                        new IdentityServer8.EntityFramework.Entities.ApiScopeClaim { Type = "role" },
                        new IdentityServer8.EntityFramework.Entities.ApiScopeClaim { Type = "email" }
                    }
                });

                // Add a basic API resource for the test scope
                var apiResource = new IdentityServer8.EntityFramework.Entities.ApiResource
                {
                    Name = "testapi",
                    DisplayName = "Test API",
                    Enabled = true,
                    Scopes = new List<IdentityServer8.EntityFramework.Entities.ApiResourceScope>
                    {
                        new IdentityServer8.EntityFramework.Entities.ApiResourceScope { Scope = "test" }
                    }
                };
                db.ApiResources.Add(apiResource);
                db.SaveChanges();
            }
        }

        _sharedConfiguration = Configuration;
        _sharedSiteSettings = SiteSettings;
        _sharedTestClientId = TestClientId;
        _sharedTestClientSecret = TestClientSecret;
        _sharedTestingUserName = TestingUserName;
        _sharedTestingUserPassword = TestingUserPassword;
        _sharedTestingUserEmail = TestingUserEmail;
        _sharedHttpsAuthority = HttpsAuthority;
        _sharedLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<WebServerFixture>();
        Logger = _sharedLogger;
        SmtpClientFactory = smtpFactory;

        return app;
    }

    public void ResetAndMigrateDatabase()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureDeleted();
        db.Database.EnsureCreated();
        if (db.Database.IsRelational())
        {
            db.Database.Migrate();
            ReseedAuthTestData(scope);
            return;
        }
        ReseedAuthTestData(scope);
    }

    private void ReseedAuthTestData(IServiceScope scope)
    {
        TestingUserName ??= "Tester";
        TestingUserPassword ??= "Test123!";
        TestingUserEmail ??= "test@no-reply.com";
        TestClientId ??= "testClientId";
        TestClientSecret ??= Guid.CreateVersion7().ToString();

        TestingUser = null;
        EnsureUser(TestingUserName, TestingUserPassword, TestingUserEmail, scope);

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        TestingUser = db.Users.FirstOrDefault(u => u.UserName == TestingUserName);

        var configDb = scope.ServiceProvider.GetRequiredService<IdentityServer8.EntityFramework.DbContexts.ConfigurationDbContext>();
        var hasClient = configDb.Set<Client>().Any(c => c.ClientId == TestClientId);
        if (!hasClient)
        {
            AddAuthorizedClient(scope, TestClientId, TestClientSecret);
        }
        else
        {
            EnsureAuthorizedClientScopes(configDb, TestClientId);
        }
        EnsureTestApiScope(configDb);

        // EnsureDefaultApplicationScopes seeds the standard identity
        // resources (openid, profile) once at host startup, but a
        // ResetAndMigrateDatabase call does EnsureDeleted on the shared
        // in-memory store, which wipes them — and ReseedAuthTestData
        // previously only re-added the client. Without openid/profile
        // present, any token request asking for those scopes returns
        // invalid_scope, so a password-grant token carrying the "name"
        // claim (scope "openid profile") could not be minted after a
        // reset. Re-seed them here to mirror the startup seed.
        var identityResources = configDb.Set<IdentityServer8.EntityFramework.Entities.IdentityResource>();
        if (!identityResources.Any(r => r.Name == "openid"))
        {
            identityResources.Add(new IdentityResources.OpenId().ToEntity());
        }
        if (!identityResources.Any(r => r.Name == "profile"))
        {
            identityResources.Add(new IdentityResources.Profile().ToEntity());
        }
        configDb.SaveChanges();

        _sharedTestClientId = TestClientId;
        _sharedTestClientSecret = TestClientSecret;
        _sharedTestingUserName = TestingUserName;
        _sharedTestingUserPassword = TestingUserPassword;
        _sharedTestingUserEmail = TestingUserEmail;
    }

    protected override async Task<WebApplication> ConfigurePipelineAsync(WebApplication app)
    {
        // The MSBuild target CopyYavscOrgStaticAssets in
        // Yavsc.Org.Tests.csproj mirrors the Yavsc.Org static
        // assets manifest into the test bin directory. Call
        // MapStaticAssets() with the explicit path so the test
        // host resolves the manifest by file location rather
        // than by {AssemblyName}.staticwebassets.* convention
        // (which would look for Yavsc.Org.Tests.staticwebassets.*,
        // a file we don't produce).
        var testRuntimeManifest = Path.Combine(AppContext.BaseDirectory,
            "Yavsc.Org.staticwebassets.runtime.json");
        return await app.ConfigurePipeline(testRuntimeManifest);
    }

    protected override void CopySpecialisedSharedState()
    {
        TestClientId = _sharedTestClientId;
        TestClientSecret = _sharedTestClientSecret;
        TestingUserName = _sharedTestingUserName;
        TestingUserPassword = _sharedTestingUserPassword;
        TestingUserEmail = _sharedTestingUserEmail;
        HttpsAuthority = _sharedHttpsAuthority;
        SmtpClientFactory = _sharedSmtpClientFactory;
        Configuration = _sharedConfiguration;
        SiteSettings = _sharedSiteSettings;
        Logger = _sharedLogger;
    }

    private void AddAuthorizedClient(IServiceScope scope, string testClientId, string testClientSecret)
    {
        var configDb = scope.ServiceProvider.GetRequiredService<IdentityServer8.EntityFramework.DbContexts.ConfigurationDbContext>();
        if (configDb == null)
            throw new InvalidOperationException("ConfigurationDbContext is not available for IdentityServer client seeding.");

        Client testingClient = new Client
        {
            ClientId = testClientId,
            AccessTokenLifetime = 3600000,
            // AccessTokenType = 0 → Jwt in IdentityServer8 (1 = Reference,
            // the inverse of Duende's enum). The real PostIt client issues
            // JWT access tokens so the Blogs/Api bearer hosts can validate
            // them with JwtBearer; mirror that here so the token can be
            // decoded and its "name" claim asserted.
            AccessTokenType = 0,
            ClientName = "Testing client",
            Enabled = true,
            RequireClientSecret = true
        };
        configDb.Set<Client>().Add(testingClient);
        configDb.SaveChanges();

        EnsureTestApiScope(configDb);

        ClientSecret secret = new ClientSecret
        {
            Value = testClientSecret.Sha256(),
            Type = IdentityServer8.IdentityServerConstants.SecretTypes.SharedSecret,
            ClientId = testingClient.Id
        };
        configDb.Set<ClientSecret>().Add(secret);

        configDb.Set<ClientGrantType>().Add(new ClientGrantType
        {
            ClientId = testingClient.Id,
            GrantType = "client_credentials"
        });
        configDb.Set<ClientGrantType>().Add(new ClientGrantType
        {
            ClientId = testingClient.Id,
            GrantType = "password"
        });
        configDb.SaveChanges();
        EnsureAuthorizedClientScopes(configDb, testingClient.ClientId);
    }

    private static void EnsureAuthorizedClientScopes(
        IdentityServer8.EntityFramework.DbContexts.ConfigurationDbContext configDb,
        string clientId)
    {
        var client = configDb.Set<Client>().Single(c => c.ClientId == clientId);
        foreach (var scope in new[] { "test", "openid", "profile" })
        {
            if (!configDb.Set<ClientScope>().Any(s => s.ClientId == client.Id && s.Scope == scope))
                configDb.Set<ClientScope>().Add(new ClientScope { ClientId = client.Id, Scope = scope });
        }
        configDb.SaveChanges();
    }

    private static void EnsureTestApiScope(
        IdentityServer8.EntityFramework.DbContexts.ConfigurationDbContext configDb)
    {
        var apiScope = configDb.Set<IdentityServer8.EntityFramework.Entities.ApiScope>()
            .SingleOrDefault(s => s.Name == "test");
        if (apiScope is null)
        {
            configDb.Set<IdentityServer8.EntityFramework.Entities.ApiScope>().Add(
                new IdentityServer8.EntityFramework.Entities.ApiScope
                {
                    Name = "test",
                    DisplayName = "Test Scope",
                    Description = "Scope for testing",
                    Enabled = true,
                    Required = false,
                    ShowInDiscoveryDocument = true,
                    Emphasize = false
                });
            configDb.SaveChanges();
        }

        var apiResource = configDb.Set<IdentityServer8.EntityFramework.Entities.ApiResource>()
            .SingleOrDefault(r => r.Name == "testapi");
        if (apiResource is null)
        {
            apiResource = new IdentityServer8.EntityFramework.Entities.ApiResource
            {
                Name = "testapi",
                DisplayName = "Test API",
                Enabled = true,
                Created = DateTime.UtcNow
            };
            configDb.Set<IdentityServer8.EntityFramework.Entities.ApiResource>().Add(apiResource);
            configDb.SaveChanges();
        }

        if (!configDb.Set<ApiResourceScope>().Any(s =>
                s.ApiResourceId == apiResource.Id && s.Scope == "test"))
        {
            configDb.Set<ApiResourceScope>().Add(new ApiResourceScope
            {
                ApiResourceId = apiResource.Id,
                ApiResource = apiResource,
                Scope = "test"
            });
            configDb.SaveChanges();
        }
    }

    public void EnsureUser(string testingUserName, string password, string email, IServiceScope scope)
    {
        if (TestingUser == null)
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            TestingUser = new ApplicationUser
            {
                UserName = testingUserName,
                Email = testingUserName + "@example.com",
                EmailConfirmed = true
            };

            var result = userManager.CreateAsync(TestingUser, password).Result;

            Assert.True(result.Succeeded);

            ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            TestingUser = dbContext.Users.FirstOrDefault(u => u.UserName == testingUserName);
        }
    }

    private static int GetAvailableLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }
}
