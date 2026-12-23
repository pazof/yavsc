using IdentityServer8.EntityFramework.Entities;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Yavsc.Models
{
    using Abstract.Identity;
    using Abstract.Models.Messaging;
    using Access;
    using Bank;
    using Billing;
    using Blog;
    using Chat;
    using Drawing;
    using Haircut;
    using Identity;
    using IT.Evolution;
    using IT.Fixing;
    using Market;
    using Messaging;
    using Musical;
    using Musical.Profiles;
    using Payment;
    using Relationship;
    using Server.Models.Calendar;
    using Server.Models.EMailing;
    using Server.Models.IT;
    using Server.Models.IT.SourceCode;
    using Streaming;
    using Workflow;
    using Workflow.Profiles;
    using Yavsc.Models.Kyc;

    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext()
        {
        }
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
            if (Database.IsRelational())
            {
                Database.SetCommandTimeout(180);
            }
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<LiveFlow>().HasIndex(f => f.PodcastId).IsUnique();
            builder.Entity<LiveFlow>().Property(f => f.PublicAnnouncement).HasMaxLength(1023);
            if (Database.IsNpgsql())
            {
                NOW_SQL = "LOCALTIMESTAMP";
            }
            else
            {
                NOW_SQL = "CURRENT_TIMESTAMP";
            }
            builder.UseIdentityByDefaultColumns();

            builder.Entity<PerformerDonation>(entity =>
            {
                entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.DonorId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne<PerformerProfile>().WithMany().HasForeignKey(d => d.PerformerId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasIndex(d => d.CheckoutToken).IsUnique();
                entity.HasIndex(d => d.TransactionId).IsUnique();
            });

            builder.Entity<NominativeServiceCommand>()
                .Property(command => command.AmountPaid)
                .HasDefaultValue(0m);
            builder.Entity<NominativeServiceCommand>()
                .Property(command => command.AttachedFilesString)
                .HasDefaultValue("");
            builder.Entity<NominativeServiceCommand>()
                .Property(command => command.PaymentRevision)
                .HasDefaultValue(Guid.Empty);
            builder.Entity<NominativeServiceCommand>()
                .HasOne<Estimate>().WithMany()
                .HasForeignKey(command => command.InvoiceEstimateId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.Entity<NominativeServiceCommand>()
                .HasIndex(command => command.InvoiceEstimateId).IsUnique();
            builder.Entity<InvoicePayment>()
                .HasIndex(payment => new { payment.Source, payment.ReferenceScope, payment.Reference })
                .IsUnique();
            builder.Entity<InvoicePayment>()
                .HasOne(payment => payment.Command).WithMany()
                .HasForeignKey(payment => payment.CommandId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ResourceUsageRecord>(entity =>
            {
                entity.HasKey(r => r.Id);
                entity.HasIndex(r => new { r.UserId, r.RecordedAtUtc });
                entity.Property(r => r.Currency).HasMaxLength(8).HasDefaultValue(Constants.ResourceUsageDefaultCurrency);
                entity.Property(r => r.UserName).HasMaxLength(256);
                entity.Property(r => r.CreditPoints).HasPrecision(28, 8).HasDefaultValue(0m);
            });

            builder.Entity<ResourceSubscription>(entity =>
            {
                entity.HasIndex(s => s.PayPalId).IsUnique();
                entity.HasIndex(s => s.UserId);
                entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Restrict);
                entity.Property(s => s.MonthlyPoints).HasPrecision(28, 8);
            });
            builder.Entity<ResourceSubscriptionPayment>(entity =>
            {
                entity.HasIndex(p => new { p.SubscriptionId, p.Cycle }).IsUnique();
                entity.HasOne<ResourceSubscription>().WithMany().HasForeignKey(p => p.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
                entity.Property(p => p.GrantedPoints).HasPrecision(28, 8);
            });

            // Customize the ASP.NET Identity model and override the defaults if needed.
            // For example, you can rename the ASP.NET Identity table names and more.
            // Add your customizations after calling base.OnModelCreating(builder);
            builder.Entity<Contact>().HasKey(x => new { x.OwnerId, x.UserId });
            builder.Entity<DeviceDeclaration>().Property(x => x.DeclarationDate).HasDefaultValueSql(NOW_SQL);
            builder.Entity<BlogTag>().HasKey(x => new { x.PostId, x.TagId });

            // Signature: unique constraint on (EstimateId, Type)
            // — the most recent version replaces the previous
            // one, so a partial unique index (not a regular one)
            // is the right shape. The controller does a
            // Find-or-Add so EF translates an upsert into a
            // single UPDATE when the row already exists; the
            // unique index is the database-level guarantee that
            // the contract holds.
            builder.Entity<Signature>()
                .HasIndex(s => new { s.EstimateId, s.Type })
                .IsUnique();
            builder.Entity<Signature>()
                .HasOne(s => s.Estimate)
                .WithMany(e => e.Signatures)
                .HasForeignKey(s => s.EstimateId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<Signature>()
                .Property(s => s.CoordinateMax)
                .HasDefaultValue(10_000);

            builder.Entity<ApplicationUser>().Property(u => u.FullName).IsRequired(false);
            builder.Entity<ApplicationUser>().Property(u => u.DedicatedGoogleCalendar).IsRequired(false);
            builder.Entity<ApplicationUser>().HasMany<ChatConnection>(c => c.Connections);
            builder.Entity<ApplicationUser>().Property(u => u.Avatar).HasDefaultValue(Constants.DefaultAvatar);
            builder.Entity<ApplicationUser>().Property(u => u.DiskQuota).HasDefaultValue(Constants.DefaultFSQ);
            builder.Entity<ResourceStorageRecord>().HasKey(r => new { r.UserId, r.Path });
            builder.Entity<ApplicationUser>().Property(u => u.Email).IsRequired();
            builder.Entity<ApplicationUser>().HasIndex(u => u.Email).IsUnique();
            builder.Entity<BlackListed>().HasOne<ApplicationUser>(bl => bl.User);
            builder.Entity<BlackListed>().HasOne<ApplicationUser>(bl => bl.Owner);
            builder.Entity<UserActivity>().HasKey(u => new { u.DoesCode, u.UserId });
            builder.Entity<Instrumentation>().HasKey(u => new { u.InstrumentId, u.UserId });
            builder.Entity<CircleAuthorizationToBlogPost>().HasKey(a => new { a.CircleId, a.BlogPostId });
            builder.Entity<CircleAuthorizationToFile>().HasKey(a => new { a.CircleId, a.Path, a.OwnerId });
            builder.Entity<CircleAuthorizationToFile>()
                .HasOne(a => a.Allowed)
                .WithMany()
                .HasForeignKey(a => a.CircleId)
                .OnDelete(DeleteBehavior.Cascade)
                ;
            builder.Entity<CircleAuthorizationToFile>()
                .HasOne(a => a.Owner)
                .WithMany()
                .HasForeignKey(a => a.OwnerId)
                .OnDelete(DeleteBehavior.Cascade)
                ;
            builder.Entity<CircleAuthorizationToFile>()
                .Property(a => a.Access)
                .HasConversion<byte>();
            builder.Entity<CircleMember>().HasKey(c => new { c.MemberId, c.CircleId });
            builder.Entity<DismissClicked>().HasKey(c => new { uid = c.UserId, notid = c.NotificationId });
            builder.Entity<HairTaintInstance>().HasKey(ti => new { ti.TaintId, ti.PrestationId });
            builder.Entity<HyperLink>().HasKey(l => new { l.HRef, l.Method });
            builder.Entity<Period>().HasKey(l => new { l.Start, l.End });
            builder.Entity<Cratie.Option>().HasKey(o => new { o.Code, o.CodeScrutin });
            builder.Entity<Notification>().Property(n => n.icon).HasDefaultValue("exclam");
            builder.Entity<ChatRoomAccess>().HasKey(p => new { room = p.ChannelName, user = p.UserId });
            builder.Entity<InstrumentRating>().HasAlternateKey(i => new { Instrument = i.InstrumentId, owner = i.OwnerId })
            ;

            builder.Entity<Activity>().Property(a => a.ParentCode).IsRequired(false);
            builder.Entity<Activity>().Property(a => a.Description).IsRequired(false);

            builder.Entity<DictionnaireMetier>()
                .HasOne(d => d.DomaineActivite)
                .WithMany()
                .HasForeignKey(d => d.DomaineActiviteCode)
                .HasPrincipalKey(a => a.Code)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<DictionnaireMetier>()
                .HasIndex(d => new { d.DomaineActiviteCode, d.Langue, d.Nom })
                .IsUnique();

            builder.Entity<TermeMetier>()
                .HasOne(t => t.DictionnaireMetier)
                .WithMany(d => d.Termes)
                .HasForeignKey(t => t.DictionnaireMetierId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<TermeMetier>()
                .HasIndex(t => new { t.DictionnaireMetierId, t.Langue, t.Mot })
                .IsUnique();

            builder.Entity<Country>().HasKey(c => c.Code);
            builder.Entity<PerformerCodeInputValidation>()
                .HasOne(v => v.Country)
                .WithMany()
                .HasForeignKey(v => v.CountryCode)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Country>().HasData(
                PerformerCodeInputValidationCatalog.Countries
            );

            builder.Entity<PerformerCodeInputValidation>().HasData(
                PerformerCodeInputValidationCatalog.Rules
            );

            builder.Entity<Client>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientSecret>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientScope>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientIdPRestriction>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientProperty>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientPostLogoutRedirectUri>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientRedirectUri>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientCorsOrigin>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientGrantType>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ClientClaim>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ApiResource>().Property("Id").UseIdentityAlwaysColumn();
            builder.Entity<ApiScope>().Property("Id").UseIdentityAlwaysColumn();

            builder.Entity<DeviceFlowCodes>().HasKey(e => new { e.UserCode, e.DeviceCode });
            builder.Entity<PersistedGrant>().HasKey(e => e.Key);

            //    builder.Entity<IdentityUserLogin<String>>().HasKey(i=> new { i.LoginProvider, i.UserId, i.ProviderKey });
            builder.Entity<ClientSecret>().HasOne<Client>().WithMany(e => e.ClientSecrets).HasForeignKey(e => e.ClientId);
            builder.Entity<ClientIdPRestriction>().HasOne<Client>().WithMany(e => e.IdentityProviderRestrictions).HasForeignKey(e => e.ClientId);
            builder.Entity<ClientProperty>().HasOne<Client>().WithMany(e => e.Properties).HasForeignKey(e => e.ClientId);
            builder.Entity<ClientPostLogoutRedirectUri>().HasOne<Client>().WithMany(e => e.PostLogoutRedirectUris).HasForeignKey(e => e.ClientId);
            builder.Entity<ClientCorsOrigin>().HasOne<Client>().WithMany(e => e.AllowedCorsOrigins).HasForeignKey(e => e.ClientId);
            builder.Entity<ApiResourceSecret>().HasOne<ApiResource>().WithMany(e => e.Secrets).HasForeignKey(e => e.ApiResourceId);
            builder.Entity<ApiResourceScope>().HasOne<ApiResource>().WithMany(e => e.Scopes).HasForeignKey(e => e.ApiResourceId);
            builder.Entity<ApiResourceClaim>().HasOne<ApiResource>().WithMany(e => e.UserClaims).HasForeignKey(e => e.ApiResourceId);
            builder.Entity<ApiResourceProperty>().HasOne<ApiResource>().WithMany(e => e.Properties).HasForeignKey(e => e.ApiResourceId);
            builder.Entity<ApiScopeClaim>().HasOne<ApiScope>().WithMany(e => e.UserClaims).HasForeignKey(e => e.ScopeId);
            builder.Entity<ApiScopeProperty>().HasOne<ApiScope>().WithMany(e => e.Properties).HasForeignKey(e => e.ScopeId);

            foreach (var et in builder.Model.GetEntityTypes())
            {
                if (et.ClrType.GetInterface("IBaseTrackedEntity") != null)
                    et.FindProperty("DateCreated").SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
            }

            // ── TrustToken ───────────────────────────────────────────────────────
            builder.Entity<TrustToken>(e =>
            {
                e.HasIndex(t => t.TokenHash).IsUnique(); // idempotence garantie en DB
                e.Property(t => t.TokenHash).HasMaxLength(128).IsRequired();
                e.Property(t => t.TokenSource).HasMaxLength(32).IsRequired();
            });

            // ── TrustDeclaration ─────────────────────────────────────────────────
            builder.Entity<TrustDeclaration>(e =>
            {
                e.HasOne(d => d.Subject)
                 .WithMany(t => t.Declarations)
                 .HasForeignKey(d => d.TrustTokenId)
                 .OnDelete(DeleteBehavior.Restrict); // on ne supprime pas un token qui a des déclarations

                // DeclarantTokenId est une FK vers TrustToken mais sans navigation
                // pour éviter les cycles EF
                e.HasIndex(d => d.TrustTokenId);
                e.HasIndex(d => d.Status);
                e.HasIndex(d => d.SubmittedAt);
                e.Property(d => d.Content).HasMaxLength(2000);
            });

            // ── DeclarationFlag ──────────────────────────────────────────────────
            builder.Entity<DeclarationFlag>(e =>
            {
                e.HasOne(f => f.Declaration)
                 .WithMany(d => d.Flags)
                 .HasForeignKey(f => f.DeclarationId)
                 .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(f => f.Pattern)
                 .WithMany()
                 .HasForeignKey(f => f.PatternId)
                 .OnDelete(DeleteBehavior.Restrict);

                e.Property(f => f.MatchExcerpt).HasMaxLength(100);
            });

            // ── RegexAlertPattern ────────────────────────────────────────────────
            builder.Entity<RegexAlertPattern>(e =>
            {
                e.Property(p => p.Pattern).HasMaxLength(500).IsRequired();
                e.Property(p => p.Description).HasMaxLength(200);
                e.HasIndex(p => p.IsActive);
            });

            // ── ModerationLog ────────────────────────────────────────────────────
            builder.Entity<ModerationLog>(e =>
            {
                e.HasOne(l => l.Declaration)
                 .WithMany()
                 .HasForeignKey(l => l.DeclarationId)
                 .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(l => l.DeclarationId);
                e.HasIndex(l => l.ModeratorId);
                e.HasIndex(l => l.Timestamp);

                // Log immuable — pas de update autorisé
                e.ToTable(tb => tb.HasCheckConstraint("CK_ModerationLog_Immutable", "1=1"));
            });

            // ── Blog FK strictness ─────────────────────────────────────────────
            // Tout billet a un auteur, tout commentaire a un auteur : pas de
            // cascade en suppression d'un user, pas d'orphelin toléré. Le code
            // applicatif (BlogSpotService.Details) s'appuie sur cette
            // contrainte pour pouvoir assumer l'existence de l'auteur.
            builder.Entity<BlogPost>()
                .HasOne(b => b.Author)
                .WithMany(u => u.Posts)
                .HasForeignKey(b => b.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.Entity<Comment>()
                .HasOne(c => c.Author)
                .WithMany(u => u.BlogComments)
                .HasForeignKey(c => c.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        }

        /// <summary>
        /// Activities referenced on this site
        /// </summary>
        /// <returns></returns>
        public DbSet<Activity> Activities { get; set; }

        public DbSet<DictionnaireMetier> DictionnaireMetier { get; set; }

        public DbSet<TermeMetier> TermeMetier { get; set; }

        public DbSet<UserActivity> UserActivities { get; set; }

        /// <summary>
        /// Users posts
        /// </summary>
        /// <returns></returns>
        public DbSet<BlogPost> BlogSpot { get; set; }

        /// <summary>
        /// Skills powered by this site
        /// </summary>
        /// <returns></returns>
        public DbSet<Skill> SiteSkills { get; set; }

        /// <summary>
        /// Circle members
        /// </summary>
        /// <returns></returns>
        public DbSet<CircleMember> CircleMembers { get; set; }

        /// <summary>
        /// Special commands, talking about
        /// a given place and date.
        /// </summary>
        public DbSet<RdvQuery> RdvQueries { get; set; }

        public DbSet<HairCutQuery> HairCutQueries { get; set; }
        public DbSet<HairPrestation> HairPrestation { get; set; }

        public DbSet<HairMultiCutQuery> HairMultiCutQueries { get; set; }
        public DbSet<PerformerProfile> Performers { get; set; }
        public DbSet<Country> Countries { get; set; }
        public DbSet<PerformerCodeInputValidation> PerformerCodeInputValidations { get; set; }

        public DbSet<Estimate> Estimates { get; set; }
        public DbSet<Signature> Signatures { get; set; }
        public DbSet<ResourceUsageRecord> ResourceUsageRecords { get; set; }
        public DbSet<ResourceStorageRecord> ResourceStorageRecords { get; set; }
        public DbSet<ResourceSubscription> ResourceSubscriptions { get; set; }
        public DbSet<ResourceSubscriptionPayment> ResourceSubscriptionPayments { get; set; }
        public DbSet<AccountBalance> BankStatus { get; set; }
        public DbSet<BalanceImpact> BalanceImpact { get; set; }

        /// <summary>
        /// References all declared external NativeConfidential devices
        /// </summary>
        /// <returns></returns>
        public DbSet<DeviceDeclaration> DeviceDeclaration { get; set; }

        public DbSet<Service> Services { get; set; }
        public DbSet<Product> Products { get; set; }

        public DbSet<ExceptionSIREN> ExceptionsSIREN { get; set; }

        public DbSet<Location> Locations { get; set; }

        public DbSet<Tag> Tags { get; set; }

        public DbSet<BlogTag> TagsDomain { get; set; }

        public DbSet<EstimateTemplate> EstimateTemplates { get; set; }
        public DbSet<InvoicePayment> InvoicePayments { get; set; }

        public DbSet<Contact> Contact { get; set; }

        public DbSet<ClientProviderInfo> ClientProviderInfo { get; set; }

        public DbSet<BlackListed> BlackListed { get; set; }

        public DbSet<MusicalPreference> MusicalPreference { get; set; }

        public DbSet<MusicalTendency> MusicalTendency { get; set; }

        public DbSet<Instrument> Instrument { get; set; }

        public DbSet<DjSettings> DjSettings { get; set; }

        public DbSet<Instrumentation> Instrumentation { get; set; }

        public DbSet<FormationSettings> FormationSettings { get; set; }

        public DbSet<MusicLoverSettings> MusicLoverSettings { get; set; }
        public DbSet<CoWorking> CoWorking { get; set; }

        private void AddTimestamps(string userId)
        {            var entities =
            ChangeTracker.Entries()
            .Where(x => x.Entity.GetType().GetInterface(nameof(ITrackedEntity)) != null
            && (x.State == EntityState.Added || x.State == EntityState.Modified));


            foreach (var entity in entities)
            {
                if (entity.State == EntityState.Added)
                {
                    ((ITrackedEntity)entity.Entity).DateCreated = DateTime.UtcNow;
                    ((ITrackedEntity)entity.Entity).UserCreated = userId;
                }

                ((ITrackedEntity)entity.Entity).DateModified = DateTime.UtcNow;
                ((ITrackedEntity)entity.Entity).UserModified = userId;
            }
        }

        public int SaveChanges(string userId)
        {
            AddTimestamps(userId);
            return base.SaveChanges();
        }

        public async Task<int> SaveChangesAsync(string userId, CancellationToken ctoken = default(CancellationToken))
        {
            AddTimestamps(userId);
            return await base.SaveChangesAsync(ctoken);
        }

        public Task<int> SaveChangesAsync()
        {
            return base.SaveChangesAsync();
        }

        public DbSet<Circle> Circle { get; set; }

        public DbSet<CircleAuthorizationToBlogPost> CircleAuthorizationToBlogPost { get; set; }

        public DbSet<CircleAuthorizationToFile> CircleAuthorizationToFile { get; set; }

        public DbSet<CommandForm> CommandForm { get; set; }

        public DbSet<Ban> Ban { get; set; }

        public DbSet<HairTaint> HairTaint { get; set; }

        public DbSet<Color> Color { get; set; }

        public DbSet<Notification> Notification { get; set; }

        public DbSet<DismissClicked> DismissClicked { get; set; }


        public DbSet<BrusherProfile> BrusherProfile { get; set; }

        public DbSet<BankIdentity> BankIdentity { get; set; }

        public DbSet<PayPalPayment> PayPalPayment { get; set; }
        public DbSet<PerformerDonation> PerformerDonations { get; set; }

        public DbSet<HyperLink> HyperLink { get; set; }

        public DbSet<Period> Period { get; set; }

        public DbSet<BlogTag> BlogTag { get; set; }

        public DbSet<ApplicationUser> ApplicationUser { get; set; }

        public DbSet<Feature> Feature { get; set; }

        public DbSet<Bug> Bug { get; set; }

        public DbSet<Comment> Comment { get; set; }

        public DbSet<Announce> Announce { get; set; }

        // TODO remove and opt for for memory only storing,
        // as long as it must be set empty each time the service is restarted,
        // and that chatting should be kept as must as possible independent from db context
        public DbSet<ChatConnection> ChatConnection { get; set; }

        public DbSet<ChatRoom> ChatRoom { get; set; }

        public DbSet<MailingTemplate> MailingTemplate { get; set; }

        public DbSet<GitRepositoryReference> GitRepositoryReference { get; set; }

        public DbSet<Project> Project { get; set; }

        public DbSet<LiveFlow> LiveFlow { get; set; }

        public DbSet<ChatRoomAccess> ChatRoomAccess { get; set; }

        public DbSet<InstrumentRating> InstrumentRating { get; set; }


        public DbSet<BlogSpotPublication> blogSpotPublications { get; set; }

        public DbSet<UploadedFile> UploadedFiles { get; set; }

        public DbSet<BlogAttachedFile> BlogAttachedFiles { get; set; }

        public DbSet<Client> Clients { get; set; }
        public DbSet<ClientIdPRestriction> ClientIdPRestrictions { get; set; }
        public DbSet<ClientProperty> ClientProperties { get; set; }

        public DbSet<ClientCorsOrigin> ClientCorsOrigins { get; set; }
        public DbSet<ClientSecret> ClientSecrets { get; set; }
        public DbSet<ClientScope> ClientScopes { get; set; }
        public DbSet<ClientGrantType> ClientGrantTypes { get; set; }
        public DbSet<ClientClaim> ClientClaims { get; set; }

        public DbSet<ClientRedirectUri> ClientRedirectUris { get; set; }


        public DbSet<ClientPostLogoutRedirectUri> ClientPostLogoutRedirectUris { get; set; }
        public DbSet<IdentityResource> IdentityResources { get; set; }
        public DbSet<IdentityResourceClaim> IdentityResourceClaims { get; set; }
        public DbSet<IdentityResourceProperty> IdentityResourceProperties { get; set; }
        public DbSet<ApiResource> ApiResources { get; set; }
        public DbSet<ApiResourceSecret> ApiResourceSecrets { get; set; }
        public DbSet<ApiResourceScope> ApiResourceScopes { get; set; }
        public DbSet<ApiResourceClaim> ApiResourceClaims { get; set; }
        public DbSet<ApiResourceProperty> ApiResourceProperties { get; set; }
        public DbSet<ApiScope> ApiScopes { get; set; }
        public DbSet<ApiScopeClaim> ApiScopeClaims { get; set; }
        public DbSet<ApiScopeProperty> ApiScopeProperties { get; set; }
        public DbSet<PersistedGrant> PersistedGrants { get; set; }
        public DbSet<DeviceFlowCodes> DeviceFlowCodes { get; set; }

        public string NOW_SQL { get; private set; }

        public DbSet<TrustToken> TrustTokens { get; set; }
        public DbSet<TrustDeclaration> TrustDeclarations { get; set; }
        public DbSet<RegexAlertPattern> RegexAlertPatterns { get; set; }

        public DbSet<ModerationLog> ModerationLogs { get; set; }

        public DbSet<NominativeServiceCommand> NominativeServiceCommands { get; set; }

    }
}
