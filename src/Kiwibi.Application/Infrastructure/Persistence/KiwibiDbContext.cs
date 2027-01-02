using System.Text.Json;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Catalog;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kiwibi.Application.Infrastructure.Persistence;

public sealed class KiwibiDbContext(DbContextOptions<KiwibiDbContext> options, CurrentAccount current)
    : IdentityUserContext<AppUser, Guid>(options)
{
    /// <summary>Les widgets d'un écran mural : sortes en mots (« clock »), champs vides omis.</summary>
    private static readonly JsonSerializerOptions WidgetJson = new(JsonSerializerOptions.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private Guid? AccountId => current.Id;
    private Guid UserId => current.UserId;
    // Un membre ne voit que ses lieux, leurs appareils et ce que ceux-ci ont envoyé.
    private bool AllPlaces => current.Places is null;
    private Guid[] PlaceIds => current.Places ?? [];

    /// <summary>
    /// Montre aussi ce qui est à la corbeille, et ce qui en dépend. Seuls les cas d'usage de la corbeille le
    /// demandent ; partout ailleurs, un élément mis à la corbeille a disparu.
    /// </summary>
    public bool ShowTrash { get; set; }

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<PlaceAccess> PlaceAccess => Set<PlaceAccess>();
    public DbSet<Place> Places => Set<Place>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<ElementRoom> ElementRooms => Set<ElementRoom>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<Sensor> Sensors => Set<Sensor>();
    public DbSet<SensorMessage> SensorMessages => Set<SensorMessage>();
    public DbSet<ZigbeeThing> ZigbeeThings => Set<ZigbeeThing>();
    public DbSet<HomeOrder> HomeOrders => Set<HomeOrder>();
    public DbSet<Measurement> Measurements => Set<Measurement>();
    public DbSet<LatestValue> LatestValues => Set<LatestValue>();
    public DbSet<LateReading> LateReadings => Set<LateReading>();
    public DbSet<ReadingHour> ReadingHours => Set<ReadingHour>();
    public DbSet<UsualRange> UsualRanges => Set<UsualRange>();
    public DbSet<UnusualValue> UnusualValues => Set<UnusualValue>();
    public DbSet<DeviceCommand> Commands => Set<DeviceCommand>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<Favorite> Favorites => Set<Favorite>();
    public DbSet<PersonalHome> PersonalHomes => Set<PersonalHome>();
    public DbSet<Scenario> Scenarios => Set<Scenario>();
    public DbSet<Scene> Scenes => Set<Scene>();
    public DbSet<PlaceMode> PlaceModes => Set<PlaceMode>();
    public DbSet<ModeChange> ModeChanges => Set<ModeChange>();
    public DbSet<ScenarioRun> ScenarioRuns => Set<ScenarioRun>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<ScheduleRun> ScheduleRuns => Set<ScheduleRun>();
    public DbSet<SettingChange> SettingChanges => Set<SettingChange>();
    public DbSet<ConnectionRefusal> ConnectionRefusals => Set<ConnectionRefusal>();
    /// <summary>Une vue, sans limite de compte : toujours la restreindre à des appareils déjà lus dans <see cref="Devices"/>.</summary>
    public DbSet<OfflineFact> OfflineFacts => Set<OfflineFact>();
    public DbSet<DeviceEvent> Events => Set<DeviceEvent>();
    public DbSet<ElementChange> ElementChanges => Set<ElementChange>();
    public DbSet<Photo> Photos => Set<Photo>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<Outage> Outages => Set<Outage>();
    public DbSet<OpenFault> OpenFaults => Set<OpenFault>();
    public DbSet<Fault> Faults => Set<Fault>();
    public DbSet<FaultCursor> FaultCursors => Set<FaultCursor>();
    public DbSet<AiKey> AiKeys => Set<AiKey>();
    public DbSet<AccountAi> AccountAis => Set<AccountAi>();
    public DbSet<AiCall> AiCalls => Set<AiCall>();
    public DbSet<AiConversation> AiConversations => Set<AiConversation>();
    public DbSet<AiMessage> AiMessages => Set<AiMessage>();
    public DbSet<AiProposal> AiProposals => Set<AiProposal>();
    public DbSet<AiOutput> AiOutputs => Set<AiOutput>();
    public DbSet<Kiwibi.Core.Ai.UnansweredQuestion> UnansweredQuestions => Set<Kiwibi.Core.Ai.UnansweredQuestion>();

    // Le catalogue est le même pour tous les comptes.
    public DbSet<Signal> Signals => Set<Signal>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<CatalogName> CatalogNames => Set<CatalogName>();
    /// <summary>Écrites par l'administration.</summary>
    public DbSet<CompatibleRelease> CompatibleReleases => Set<CompatibleRelease>();
    public DbSet<Kiwibi.Core.Announcements.Announcement> Announcements => Set<Kiwibi.Core.Announcements.Announcement>();

    // Elles appartiennent à un utilisateur, pas à un compte : aucun filtre automatique ici.
    public DbSet<Avatar> Avatars => Set<Avatar>();
    public DbSet<AccountLogo> AccountLogos => Set<AccountLogo>();
    public DbSet<AlertPreference> AlertPreferences => Set<AlertPreference>();
    public DbSet<Visit> Visits => Set<Visit>();
    public DbSet<NotificationChoice> NotificationChoices => Set<NotificationChoice>();
    public DbSet<AlertDelivery> AlertDeliveries => Set<AlertDelivery>();
    public DbSet<BulletinPreference> BulletinPreferences => Set<BulletinPreference>();
    public DbSet<ReadingMail> ReadingMails => Set<ReadingMail>();
    public DbSet<Notice> Notices => Set<Notice>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<SignIn> SignIns => Set<SignIn>();
    public DbSet<Webhook> Webhooks => Set<Webhook>();
    public DbSet<DataKey> DataKeys => Set<DataKey>();
    public DbSet<WallScreen> WallScreens => Set<WallScreen>();
    public DbSet<Pass> Passes => Set<Pass>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<WebhookAttempt> WebhookAttempts => Set<WebhookAttempt>();
    public DbSet<SupportRequest> SupportRequests => Set<SupportRequest>();
    public DbSet<SignUpInvitation> SignUpInvitations => Set<SignUpInvitation>();
    public DbSet<FleetLimits> FleetLimits => Set<FleetLimits>();
    public DbSet<WelcomeSettings> WelcomeSettings => Set<WelcomeSettings>();
    public DbSet<SandboxLimits> SandboxLimits => Set<SandboxLimits>();
    public DbSet<MailDay> MailDays => Set<MailDay>();
    public DbSet<BackupDay> BackupDays => Set<BackupDay>();
    public DbSet<PlatformAiKey> PlatformAiKeys => Set<PlatformAiKey>();
    public DbSet<SandboxUsage> SandboxUsage => Set<SandboxUsage>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<PushKey> PushKeys => Set<PushKey>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<AppCode> AppCodes => Set<AppCode>();
    public DbSet<SupportGrant> SupportGrants => Set<SupportGrant>();
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
    public DbSet<SupportGrantEvent> SupportGrantEvents => Set<SupportGrantEvent>();
    public DbSet<HelpThread> HelpThreads => Set<HelpThread>();
    public DbSet<HelpMessage> HelpMessages => Set<HelpMessage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Le dernier usage d'une clé d'accès, que la table d'Identity ne garde pas.
        Security.PasskeyUse.MapPasskeys(builder);

        builder.HasPostgresExtension("unaccent");   // recherche sans tenir compte des accents
        builder.HasPostgresExtension("pg_trgm");    // recherche globale : noms proches à une faute de frappe près

        builder.Entity<AppUser>().Property(u => u.DisplayName).HasMaxLength(100);
        builder.Entity<AppUser>().Property(u => u.Language).HasMaxLength(5);
        builder.Entity<AppUser>().Property(u => u.Pseudonym).HasMaxLength(Pseudonyms.Written);
        builder.Entity<AppUser>().HasIndex(u => u.Pseudonym).IsUnique();
        builder.Entity<AppUser>().HasIndex(u => u.OperatorId).IsUnique().HasFilter("\"OperatorId\" IS NOT NULL");
        builder.Entity<Account>().Property(a => a.Name).HasMaxLength(100);
        // En mots, comme l'administration les lit : « customer », « demo », « sandbox ».
        builder.Entity<Account>().Property(a => a.Kind).HasMaxLength(16)
            .HasConversion(k => Kiwibi.Core.Accounts.AccountKinds.Code(k), c => Kiwibi.Core.Accounts.AccountKinds.Parse(c));

        // Sans lien vers le compte : la demande de suppression reste après lui.
        builder.Entity<FleetLimits>(e =>
        {
            e.Property(f => f.Id).ValueGeneratedNever();
            e.HasData(Domain.FleetLimits.From(Kiwibi.Core.Fleet.FleetThresholds.Default));
        });
        builder.Entity<WelcomeSettings>(e =>
        {
            e.Property(w => w.Id).ValueGeneratedNever();
            e.HasData(new WelcomeSettings());
        });
        builder.Entity<MailDay>(ServiceDays.Map);
        builder.Entity<BackupDay>(ServiceDays.Map);
        builder.Entity<SandboxLimits>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Ignore(s => s.Values);
            e.HasData(new SandboxLimits());
        });
        builder.Entity<SupportRequest>(e =>
        {
            e.Property(r => r.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(r => r.Outcome).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Reason).HasMaxLength(SupportRequest.MaxReason);
            e.Property(r => r.Operator).HasMaxLength(256);
            e.Property(r => r.OperatorName).HasMaxLength(100);
            e.Property(r => r.Error).HasMaxLength(400);
            e.Property(r => r.Text).HasMaxLength(HelpThread.MaxText);
            e.HasIndex(r => new { r.AccountId, r.At });
            e.HasIndex(r => r.At).HasFilter("\"DoneAt\" IS NULL");
        });
        builder.Entity<SignUpInvitation>(e =>
        {
            e.Property(i => i.Email).HasMaxLength(256);
            e.Property(i => i.Language).HasMaxLength(5);
            e.Property(i => i.AccountName).HasMaxLength(Names.MaxLength);
            e.Property(i => i.Message).HasMaxLength(SignUpInvitation.MaxMessage);
            e.Property(i => i.Operator).HasMaxLength(256);
            e.Property(i => i.OperatorName).HasMaxLength(100);
            e.Property(i => i.TokenHash).HasMaxLength(64);
            e.Property(i => i.Error).HasMaxLength(400);
            e.HasIndex(i => i.TokenHash).IsUnique();
            e.HasIndex(i => i.At);
        });

        builder.Entity<Membership>(e =>
        {
            e.HasKey(m => new { m.AccountId, m.UserId });
            e.HasOne(m => m.Account).WithMany().HasForeignKey(m => m.AccountId);
            e.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId);
            e.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
        });

        builder.Entity<PlatformAiKey>(e =>
        {
            e.HasKey(k => k.Provider);
            e.Property(k => k.Provider).HasConversion<string>().HasMaxLength(20);
            e.Property(k => k.Hint).HasMaxLength(8);
        });
        builder.Entity<SandboxUsage>(e => e.HasKey(u => u.Month));
        builder.Entity<AccountLogo>(e =>
        {
            Owned(e);
            e.HasQueryFilter(l => l.AccountId == AccountId);
            e.HasKey(l => l.AccountId);
        });
        builder.Entity<AccountAi>(e =>
        {
            Owned(e);
            e.HasQueryFilter(a => a.AccountId == AccountId);
            e.HasKey(a => a.AccountId);
            e.Property(a => a.Url).HasMaxLength(Kiwibi.Core.Webhooks.WebhookAddress.MaxLength);
            e.Property(a => a.Model).HasMaxLength(OwnAi.MaxModel);
        });
        builder.Entity<AiKey>(e =>
        {
            Owned(e);
            e.HasQueryFilter(k => k.AccountId == AccountId);
            e.HasIndex(k => new { k.AccountId, k.Provider }).IsUnique();
            e.Property(k => k.Provider).HasConversion<string>().HasMaxLength(20);
            e.Property(k => k.Hint).HasMaxLength(8);
        });

        // Découpées par mois : la date fait partie de leur clé, PostgreSQL l'exige.
        builder.Entity<AiCall>(e =>
        {
            Owned(e);
            e.HasQueryFilter(c => c.AccountId == AccountId);
            e.HasKey(c => new { c.Id, c.At });
            e.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.SetNull);
            e.Property(c => c.Need).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Provider).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Outcome).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Model).HasMaxLength(100);
            e.HasIndex(c => new { c.AccountId, c.At });
        });
        builder.Entity<AiMessage>(e =>
        {
            Owned(e);
            e.HasQueryFilter(m => m.AccountId == AccountId
                && Set<AiConversation>().Any(c => c.Id == m.ConversationId && c.UserId == UserId));
            e.HasKey(m => new { m.Id, m.At });
            e.HasOne<AiConversation>().WithMany().HasForeignKey(m => m.ConversationId);
            e.Property(m => m.Provider).HasConversion<string>().HasMaxLength(20);
            e.Property(m => m.Sources).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
                text => JsonSerializer.Deserialize<AiSource[]>(text, JsonSerializerOptions.Web)!,
                new ValueComparer<AiSource[]>((a, b) => a!.SequenceEqual(b!), v => v.Length, v => v));
            e.HasIndex(m => new { m.ConversationId, m.At });
        });

        builder.Entity<AiConversation>(e =>
        {
            Owned(e);
            // Personnelle : le reste du compte ne la voit pas, quel que soit son rôle.
            e.HasQueryFilter(c => c.AccountId == AccountId && c.UserId == UserId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId);
            e.Property(c => c.Title).HasMaxLength(AiConversation.MaxTitle);
            e.HasIndex(c => new { c.UserId, c.LastAt });
        });

        builder.Entity<AiProposal>(e =>
        {
            Owned(e);
            e.HasQueryFilter(p => p.AccountId == AccountId
                && Set<AiConversation>().Any(c => c.Id == p.ConversationId && c.UserId == UserId));
            e.HasOne<AiConversation>().WithMany().HasForeignKey(p => p.ConversationId);
            e.Property(p => p.State).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.Rule).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
                text => JsonSerializer.Deserialize<ProposedRule>(text, JsonSerializerOptions.Web)!);
            e.Property(p => p.Command).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
                text => JsonSerializer.Deserialize<ProposedCommand>(text, JsonSerializerOptions.Web)!);
            e.Property(p => p.Change).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
                text => JsonSerializer.Deserialize<ProposedRuleChange>(text, JsonSerializerOptions.Web)!);
            JsonOf(e.Property(p => p.Scenario!));
            JsonOf(e.Property(p => p.Message!));
            e.HasIndex(p => new { p.ConversationId, p.CreatedAt });
        });

        builder.Entity<AiOutput>(e =>
        {
            Owned(e);
            e.HasQueryFilter(o => o.AccountId == AccountId
                && Set<AiConversation>().Any(c => c.Id == o.ConversationId && c.UserId == UserId));
            e.HasOne<AiConversation>().WithMany().HasForeignKey(o => o.ConversationId).OnDelete(DeleteBehavior.Cascade);
            AiOutputMapping.Map(e);
        });

        builder.Entity<Avatar>(e =>
        {
            e.HasKey(a => a.UserId);
            e.HasOne<AppUser>().WithOne().HasForeignKey<Avatar>(a => a.UserId);
        });

        builder.Entity<Session>(e =>
        {
            e.Property(s => s.Browser).HasMaxLength(Visitor.MaxBrowser);
            e.Property(s => s.App).HasMaxLength(40);
            e.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId);
            e.HasOne<SupportGrant>().WithMany().HasForeignKey(s => s.GrantId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<AppCode>(e =>
        {
            e.HasKey(c => c.Hash);
            e.Property(c => c.Hash).HasMaxLength(64);
            e.Property(c => c.App).HasMaxLength(40);
            e.Property(c => c.RedirectUri).HasMaxLength(500);
            e.Property(c => c.Challenge).HasMaxLength(43);
            e.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId);
        });

        builder.Entity<WallScreen>(e =>
        {
            Owned(e);
            e.HasQueryFilter(w => w.AccountId == AccountId);
            e.Property(w => w.Name).HasMaxLength(Kiwibi.Core.Walls.WallRules.MaxName);
            e.Property(w => w.Widgets).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, WidgetJson),
                text => JsonSerializer.Deserialize<List<Kiwibi.Core.Walls.WallWidget>>(text, WidgetJson)!,
                new ValueComparer<List<Kiwibi.Core.Walls.WallWidget>>((a, b) => a!.SequenceEqual(b!), v => v.Count, v => v.ToList()));
            e.Property(w => w.LinkHash).HasMaxLength(64);
            e.HasIndex(w => w.LinkHash).IsUnique().HasFilter("\"LinkHash\" IS NOT NULL");
            e.HasIndex(w => w.UserId).IsUnique();
            // Son utilisateur à lui : le supprimer emporte l'écran. ManagedBy n'est pas une clé : l'écran survit au
            // départ de cette personne, il ne voit simplement plus rien jusqu'à ce qu'un administrateur le reprenne.
            e.HasOne<AppUser>().WithMany().HasForeignKey(w => w.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Pass>(e =>
        {
            Owned(e);
            e.HasQueryFilter(p => p.AccountId == AccountId);
            e.Property(p => p.Name).HasMaxLength(Kiwibi.Core.Passes.PassRules.MaxName);
            e.Property(p => p.TimeZone).HasMaxLength(64);
            e.Property(p => p.Things).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, WidgetJson),
                text => JsonSerializer.Deserialize<List<Kiwibi.Core.Walls.WallWidget>>(text, WidgetJson)!,
                new ValueComparer<List<Kiwibi.Core.Walls.WallWidget>>((a, b) => a!.SequenceEqual(b!), v => v.Count, v => v.ToList()));
            e.Property(p => p.LinkHash).HasMaxLength(64);
            e.HasIndex(p => p.LinkHash).IsUnique().HasFilter("\"LinkHash\" IS NOT NULL");
            e.HasIndex(p => p.UserId).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Webhook>(e =>
        {
            Owned(e);
            e.HasQueryFilter(w => w.AccountId == AccountId);
            e.Property(w => w.Name).HasMaxLength(Webhook.MaxName);
            e.Property(w => w.Url).HasMaxLength(Kiwibi.Core.Webhooks.WebhookAddress.MaxLength);
            e.Property(w => w.State).HasConversion<string>().HasMaxLength(10);
            e.Property(w => w.PausedBecause).HasConversion<string>().HasMaxLength(10);
            e.HasOne<AppUser>().WithMany().HasForeignKey(w => w.CreatedBy);
        });

        builder.Entity<DataKey>(e =>
        {
            Owned(e);
            e.HasQueryFilter(k => k.AccountId == AccountId);
            e.Property(k => k.Name).HasMaxLength(DataKey.MaxName);
            e.Property(k => k.Hash).HasMaxLength(64);
            e.HasIndex(k => k.Hash).IsUnique();
            e.Property(k => k.Hint).HasMaxLength(4);
            e.Property(k => k.TimeZone).HasMaxLength(64);
            e.Property(k => k.Language).HasMaxLength(2);
        });

        builder.Entity<WebhookDelivery>(e =>
        {
            e.HasQueryFilter(d => d.Webhook!.AccountId == AccountId);
            e.Property(d => d.Kind).HasMaxLength(30);
            e.HasOne(d => d.Webhook).WithMany().HasForeignKey(d => d.WebhookId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(d => d.DueAt);
        });

        builder.Entity<WebhookAttempt>(e =>
        {
            // La date fait partie de la clé parce que PostgreSQL l'exige d'une table découpée par date. Pas de lien vers
            // le webhook : une table découpée ne se nettoie pas en cascade, et le journal reste lisible par son compte seul.
            e.HasKey(a => new { a.Id, a.At });
            e.HasQueryFilter(a => Set<Webhook>().Any(w => w.Id == a.WebhookId && w.AccountId == AccountId));
            e.Property(a => a.Kind).HasMaxLength(30);
            e.Property(a => a.Error).HasMaxLength(WebhookAttempt.MaxError);
            e.Property(a => a.Result).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(a => new { a.WebhookId, a.At });
        });

        builder.Entity<SignIn>(e =>
        {
            // La date fait partie de la clé parce que PostgreSQL l'exige d'une table découpée par date.
            e.HasKey(s => new { s.Id, s.At });
            e.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.Address).HasMaxLength(45);
            e.Property(s => s.Place).HasMaxLength(Kiwibi.Core.Geolocation.IpPlaces.MaxLength);
            e.Property(s => s.Browser).HasMaxLength(Visitor.MaxBrowser);
            e.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId);
            e.HasIndex(s => new { s.UserId, s.At });
        });

        builder.Entity<SupportGrant>(e =>
        {
            Owned(e);
            e.HasQueryFilter(g => g.AccountId == AccountId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(g => g.OpenedBy);
            e.Property(g => g.Reason).HasMaxLength(SupportGrant.MaxReason);
            e.HasIndex(g => new { g.AccountId, g.EndsAt });
        });
        builder.Entity<SupportTicket>(e =>
        {
            e.HasKey(t => t.Hash);
            e.Property(t => t.Hash).HasMaxLength(64);
            e.Property(t => t.Operator).HasMaxLength(256);
            e.HasOne<SupportGrant>().WithMany().HasForeignKey(t => t.GrantId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<SupportGrantEvent>(e =>
        {
            Owned(e);
            e.HasQueryFilter(v => v.AccountId == AccountId);
            // Découpée par mois : la date fait partie de la clé, PostgreSQL l'exige.
            e.HasKey(v => new { v.Id, v.At });
            e.Property(v => v.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.By).HasMaxLength(256);
            e.Property(v => v.Subject).HasMaxLength(SupportGrantEvent.MaxSubject);
            e.HasIndex(v => new { v.AccountId, v.At });
        });

        builder.Entity<HelpThread>(e =>
        {
            Owned(e);
            e.HasQueryFilter(t => t.AccountId == AccountId);
            e.Property(t => t.AuthorName).HasMaxLength(100);
            e.Property(t => t.Subject).HasConversion<string>().HasMaxLength(20);
            e.Property(t => t.State).HasConversion<string>().HasMaxLength(20);
            e.Property(t => t.DeviceId).HasMaxLength(20);
            JsonOf(e.Property(t => t.Context));
            // Le membre qui quitte le compte emporte ses demandes, comme ses autres données.
            e.HasOne<AppUser>().WithMany().HasForeignKey(t => t.AuthorId);
            e.HasOne<Device>().WithMany().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(t => t.Messages).WithOne().HasForeignKey(m => m.ThreadId);
            e.HasIndex(t => new { t.AccountId, t.AuthorId, t.LastAt });
            e.HasIndex(t => new { t.State, t.LastAt });
        });
        builder.Entity<HelpMessage>(e =>
        {
            Owned(e);
            e.HasQueryFilter(m => m.AccountId == AccountId);
            e.Property(m => m.AuthorName).HasMaxLength(100);
            e.Property(m => m.Text).HasMaxLength(HelpThread.MaxText);
            e.HasIndex(m => new { m.ThreadId, m.At });
        });

        builder.Entity<RefreshToken>(e =>
        {
            e.HasKey(t => t.Hash);
            e.Property(t => t.Hash).HasMaxLength(64);
            e.HasOne(t => t.Session).WithMany().HasForeignKey(t => t.SessionId);
        });

        builder.Entity<PlaceAccess>(e =>
        {
            e.HasQueryFilter(a => a.AccountId == AccountId);
            e.HasKey(a => new { a.PlaceId, a.UserId });
            // Retirer le membre ou le lieu retire aussi l'accès.
            e.HasOne<Membership>().WithMany().HasForeignKey(a => new { a.AccountId, a.UserId });
            e.HasOne<Place>().WithMany().HasForeignKey(a => a.PlaceId);
        });

        builder.Entity<Place>(e =>
        {
            Owned(e);
            e.HasQueryFilter(p => p.AccountId == AccountId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id)));
            e.Ignore(p => p.Position);
            e.Property(p => p.Name).HasMaxLength(100);
        });

        builder.Entity<Room>(e =>
        {
            Owned(e);
            e.HasQueryFilter(r => r.AccountId == AccountId && (AllPlaces || PlaceIds.Contains(r.PlaceId))
                && Set<Place>().Any(p => p.Id == r.PlaceId && (ShowTrash || p.DeletedAt == null)));
            e.Property(r => r.Name).HasMaxLength(100);
            e.Property(r => r.Icon).HasMaxLength(20);
            e.HasIndex(r => new { r.PlaceId, r.Name }).IsUnique();
            e.HasOne<Place>().WithMany().HasForeignKey(r => r.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ElementRoom>(e =>
        {
            Owned(e);
            e.HasKey(r => new { r.DeviceId, r.Element });
            e.HasQueryFilter(r => r.AccountId == AccountId && Set<Room>().Any(room => room.Id == r.RoomId && (AllPlaces || PlaceIds.Contains(room.PlaceId))));
            e.Property(r => r.Element).HasMaxLength(40);
            e.HasOne<Device>().WithMany(d => d.ElementRooms).HasForeignKey(r => r.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Room>().WithMany().HasForeignKey(r => r.RoomId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Device>(e =>
        {
            Owned(e);
            e.HasQueryFilter(d => d.AccountId == AccountId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId)));
            e.Property(d => d.Id).HasMaxLength(20);
            e.Property(d => d.Name).HasMaxLength(100);
            e.Property(d => d.Version).HasMaxLength(200);
            e.Property(d => d.Sdk).HasMaxLength(200);
            e.Property(d => d.LastErrorCode).HasMaxLength(20);
            e.Property(d => d.ProtectedSecret).HasMaxLength(500);
            e.Property(d => d.Category).HasMaxLength(40);
            Json(e.Property(d => d.State));
            JsonOf(e.Property(d => d.Elements));
            JsonOf(e.Property(d => d.Hardware!));
            JsonOf(e.Property(d => d.Swap!));
            JsonOf(e.Property(d => d.Surveillance!));
            JsonOf(e.Property(d => d.Sensors)).HasDefaultValueSql("'[]'::jsonb");
            JsonOf(e.Property(d => d.Abouts));
            e.Property(d => d.AboutAccepted).HasMaxLength(64);
            e.Property(d => d.Contract).HasColumnType("jsonb").HasConversion(
                value => value == null ? null : value.ToJson(),
                text => text == null ? null : DeviceContract.FromJson(text),
                new ValueComparer<DeviceContract?>((a, b) => a == null ? b == null : a.Same(b), value => value == null ? 0 : value.Model.GetHashCode(), value => value));
            // Un lieu qui contient des appareils ne peut pas être supprimé.
            e.HasOne(d => d.Place).WithMany().HasForeignKey(d => d.PlaceId).OnDelete(DeleteBehavior.Restrict);
            // Supprimer une pièce ne supprime rien d'autre.
            e.HasOne<Room>().WithMany().HasForeignKey(d => d.RoomId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(d => d.Latest).WithOne().HasForeignKey(l => l.DeviceId);
        });

        builder.Entity<Machine>(e =>
        {
            Owned(e);
            e.HasKey(m => m.DeviceId);
            e.HasQueryFilter(m => m.AccountId == AccountId && Set<Device>().Any(d => d.Id == m.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.Property(m => m.DeviceId).HasMaxLength(20);
            e.Property(m => m.BoxId).HasMaxLength(20);
            JsonOf(e.Property(m => m.Sheet));
            e.HasOne<Device>().WithOne(d => d.Machine).HasForeignKey<Machine>(m => m.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Device>().WithMany().HasForeignKey(m => m.BoxId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Sensor>(e =>
        {
            Owned(e);
            e.HasQueryFilter(s => s.AccountId == AccountId && (AllPlaces || PlaceIds.Contains(s.PlaceId)));
            e.Property(s => s.Id).HasMaxLength(20);
            e.Property(s => s.Name).HasMaxLength(100);
            e.Property(s => s.UserName).HasMaxLength(Kiwibi.Core.Sensors.SensorCredentials.MaxUserName);
            e.Property(s => s.HomeTopic).HasMaxLength(200);
            e.HasIndex(s => s.UserName).IsUnique();
            e.HasIndex(s => s.KeyHash).IsUnique();
            e.Property(s => s.SourceId).HasMaxLength(20);
            e.Property(s => s.Serial).HasMaxLength(Kiwibi.Core.Sensors.RelayedMessages.MaxNumber);
            e.Property(s => s.Announced).HasMaxLength(Kiwibi.Core.Sensors.RelayedMessages.MaxName);
            // Son serveur supprimé, il garde son passé.
            e.HasOne<Sensor>().WithMany().HasForeignKey(s => s.SourceId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(s => new { s.SourceId, s.Serial }).IsUnique();
            JsonOf(e.Property(s => s.Rule!));
            e.HasOne<Place>().WithMany().HasForeignKey(s => s.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ZigbeeThing>(e =>
        {
            e.HasKey(t => new { t.HomeId, t.Ieee });
            e.HasQueryFilter(t => t.AccountId == AccountId && Set<Sensor>().Any(s => s.Id == t.HomeId));
            e.Property(t => t.HomeId).HasMaxLength(20);
            e.Property(t => t.Ieee).HasMaxLength(18);
            e.Property(t => t.Name).HasMaxLength(Kiwibi.Core.Zigbee.ZigbeeList.MaxName);
            e.Property(t => t.DeviceId).HasMaxLength(20);
            JsonOf(e.Property(t => t.Said));
            JsonOf(e.Property(t => t.Rule!));
            e.HasOne<Sensor>().WithMany().HasForeignKey(t => t.HomeId).OnDelete(DeleteBehavior.Cascade);
            // Son appareil effacé, il attend de nouveau dans la liste.
            e.HasOne<Device>().WithMany().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(t => t.DeviceId).IsUnique();
        });

        builder.Entity<HomeOrder>(e =>
        {
            e.HasQueryFilter(o => o.AccountId == AccountId);
            e.Property(o => o.HomeId).HasMaxLength(20);
            e.HasOne<Sensor>().WithMany().HasForeignKey(o => o.HomeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(o => o.HomeId);
        });

        builder.Entity<SensorMessage>(e =>
        {
            // La date fait partie de la clé : PostgreSQL l'exige d'une table découpée par date.
            e.HasKey(m => new { m.Id, m.At });
            e.HasQueryFilter(m => m.AccountId == AccountId && Set<Sensor>().Any(s => s.Id == m.SensorId));
            e.Property(m => m.SensorId).HasMaxLength(20);
            e.Property(m => m.Topic).HasMaxLength(SensorMessage.MaxTopic);
            e.Property(m => m.Client).HasMaxLength(SensorMessage.MaxClient);
            e.HasOne<Sensor>().WithMany().HasForeignKey(m => m.SensorId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(m => new { m.SensorId, m.At });
        });

        builder.Entity<Measurement>(e =>
        {
            // Pas de lien direct vers le compte : celui vers l'appareil suffit, et un index de moins compte ici.
            e.HasQueryFilter(m => m.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == m.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            // Un message reçu deux fois ne compte qu'une fois. La date fait partie de la clé parce que
            // PostgreSQL l'exige d'une table découpée par date.
            e.HasKey(m => new { m.DeviceId, m.MessageId, m.Metric, m.At });
            e.Property(m => m.DeviceId).HasMaxLength(20);
            e.Property(m => m.MessageId).HasMaxLength(64);
            e.Property(m => m.Metric).HasMaxLength(40);
            e.HasOne<Device>().WithMany().HasForeignKey(m => m.DeviceId);
            e.HasIndex(m => new { m.DeviceId, m.Metric, m.At });
        });

        builder.Entity<LatestValue>(e =>
        {
            Owned(e);
            e.HasQueryFilter(l => l.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == l.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.HasKey(l => new { l.DeviceId, l.Metric });
            e.Property(l => l.Metric).HasMaxLength(40);
        });

        builder.Entity<LateReading>(e =>
        {
            Owned(e);
            e.HasQueryFilter(l => l.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == l.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.HasKey(l => l.DeviceId);
            e.HasOne<Device>().WithOne().HasForeignKey<LateReading>(l => l.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReadingHour>(e =>
        {
            e.HasOne<Account>().WithMany().HasForeignKey(h => h.AccountId);
            e.HasQueryFilter(h => h.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == h.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.HasKey(h => new { h.DeviceId, h.Hour });
            e.HasOne<Device>().WithMany().HasForeignKey(h => h.DeviceId);
        });

        builder.Entity<UsualRange>(e =>
        {
            Owned(e);
            e.HasQueryFilter(l => l.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == l.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.HasKey(r => new { r.DeviceId, r.Metric, r.Hour });
            e.HasOne<Device>().WithMany().HasForeignKey(r => r.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.Property(r => r.Metric).HasMaxLength(40);
        });

        builder.Entity<UnusualValue>(e =>
        {
            Owned(e);
            e.HasQueryFilter(l => l.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == l.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.HasOne<Device>().WithMany().HasForeignKey(u => u.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.Property(u => u.Metric).HasMaxLength(40);
            e.Property(u => u.Side).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(u => new { u.DeviceId, u.Metric }).IsUnique().HasFilter("\"EndedAt\" IS NULL");
            e.HasIndex(u => new { u.AccountId, u.Since });
        });

        builder.Entity<DeviceCommand>(e =>
        {
            Owned(e);
            e.HasQueryFilter(c => c.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == c.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.Property(c => c.Type).HasMaxLength(40);
            e.Property(c => c.Error).HasMaxLength(200);
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            Json(e.Property(c => c.Data));
            e.HasOne<Device>().WithMany().HasForeignKey(c => c.DeviceId);
            e.HasIndex(c => new { c.DeviceId, c.CreatedAt });
            // Pour retrouver vite les ordres encore en cours, peu nombreux.
            e.HasIndex(c => c.ExpiresAt).HasFilter("\"Status\" IN ('Pending', 'Sent')");
        });

        builder.Entity<Scene>(e =>
        {
            Owned(e);
            e.HasQueryFilter(s => s.AccountId == AccountId && (ShowTrash || s.DeletedAt == null)
                && Set<Place>().Any(p => p.Id == s.PlaceId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id))));
            e.Property(s => s.Name).HasMaxLength(Names.MaxLength);
            e.Property(s => s.Icon).HasMaxLength(20);
            JsonOf(e.Property(s => s.Steps));
            JsonOf(e.Property(s => s.Last!));
            e.HasOne<Place>().WithMany().HasForeignKey(s => s.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<PlaceMode>(e =>
        {
            Owned(e);
            e.HasKey(m => m.PlaceId);
            e.HasQueryFilter(m => m.AccountId == AccountId
                && Set<Place>().Any(p => p.Id == m.PlaceId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id))));
            e.Ignore(m => m.Night);
            e.Property(m => m.Mode).HasConversion<string>().HasMaxLength(20);
            e.Property(m => m.TimeZone).HasMaxLength(64);
            JsonOf(e.Property(m => m.Scenes));
            e.HasOne<Place>().WithOne().HasForeignKey<PlaceMode>(m => m.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ModeChange>(e =>
        {
            Owned(e);
            e.HasKey(c => new { c.Id, c.At });
            e.HasQueryFilter(c => c.AccountId == AccountId
                && Set<Place>().Any(p => p.Id == c.PlaceId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id))));
            e.Property(c => c.From).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.To).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Origin).HasConversion<string>().HasMaxLength(20);
            e.HasOne<Place>().WithMany().HasForeignKey(c => c.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.PlaceId, c.At });
        });

        builder.Entity<Scenario>(e =>
        {
            Owned(e);
            e.HasQueryFilter(s => s.AccountId == AccountId && (ShowTrash || s.DeletedAt == null)
                && (Set<Device>().Any(d => d.Id == s.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId)))
                    || Set<Place>().Any(p => p.Id == s.PlaceId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id)))));
            e.Ignore(s => s.Window);
            e.Ignore(s => s.Site);
            e.Ignore(s => s.UsesMode);
            e.Ignore(s => s.Zone);
            e.Property(s => s.Name).HasMaxLength(60);
            e.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.Comparison).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.Signal).HasMaxLength(40);
            e.Property(s => s.State).HasMaxLength(100);
            e.Property(s => s.Element).HasMaxLength(40);
            e.Property(s => s.Days).HasMaxLength(7);
            e.Property(s => s.TimeZone).HasMaxLength(64);
            e.Property(s => s.Suspended).HasMaxLength(400);
            JsonOf(e.Property(s => s.Steps));
            JsonOf(e.Property(s => s.ReturnStep!));
            JsonOf(e.Property(s => s.Conditions)).HasDefaultValueSql("'[]'::jsonb");
            JsonOf(e.Property(s => s.Modes)).HasDefaultValueSql("'[]'::jsonb");
            e.HasOne(s => s.Device).WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Place).WithMany().HasForeignKey(s => s.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        // Découpée par mois, comme les autres journaux : la date fait partie de sa clé.
        // Lue seulement à travers un appareil du compte ; écrite par ConnectionRefusals, en SQL.
        builder.Entity<ConnectionRefusal>(e =>
        {
            e.HasKey(r => new { r.DeviceId, r.At });
            e.Property(r => r.DeviceId).HasMaxLength(20);
        });
        builder.Entity<OfflineFact>(e =>
        {
            e.HasNoKey();
            e.ToView("OfflineFacts", "support");
        });
        builder.Entity<SettingChange>(e =>
        {
            Owned(e);
            e.HasQueryFilter(c => c.AccountId == AccountId);
            e.HasKey(c => new { c.Id, c.At });
            e.Property(c => c.Subject).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Action).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Origin).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.TargetId).HasMaxLength(100);
            e.Property(c => c.TargetName).HasMaxLength(200);
            e.Property(c => c.AuthorName).HasMaxLength(200);
            JsonOf(e.Property(c => c.Fields));
            e.HasIndex(c => new { c.AccountId, c.At });
        });

        builder.Entity<ScenarioRun>(e =>
        {
            Owned(e);
            // Celles d'un scénario mis à la corbeille partent avec lui.
            e.HasQueryFilter(r => r.AccountId == AccountId
                && Set<Scenario>().Any(s => s.Id == r.ScenarioId && (ShowTrash || s.DeletedAt == null)));
            e.HasKey(r => new { r.Id, r.At });
            e.HasOne<Scenario>().WithMany().HasForeignKey(r => r.ScenarioId);
            e.Property(r => r.Result).HasConversion<string>().HasMaxLength(20);
            JsonOf(e.Property(r => r.Steps));
            JsonOf(e.Property(r => r.Rest!));
            JsonOf(e.Property(r => r.Why!));
            e.Property(r => r.Count).HasDefaultValue(1);
            e.HasIndex(r => new { r.ScenarioId, r.At });
            // Ceux dont on attend encore une réponse, ou la suite : relus à chaque passage.
            e.HasIndex(r => r.AccountId).HasFilter("\"Result\" IN ('Sent', 'Waiting')");
        });

        builder.Entity<Question>(e =>
        {
            Owned(e);
            e.HasKey(q => new { q.Id, q.At });
            e.HasQueryFilter(q => q.AccountId == AccountId
                && Set<Place>().Any(p => p.Id == q.PlaceId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id))));
            JsonOf(e.Property(q => q.Texts));
            e.HasOne<Place>().WithMany().HasForeignKey(q => q.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Scenario>().WithMany().HasForeignKey(q => q.ScenarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(q => new { q.AccountId, q.ExpiresAt });
            e.HasIndex(q => q.RunId);
        });

        builder.Entity<ScheduleRun>(e =>
        {
            Owned(e);
            // Les fois d'une programmation qu'on ne voit pas (lieu, corbeille) ne se voient pas non plus.
            e.HasQueryFilter(r => r.AccountId == AccountId && Set<Schedule>().Any(s => s.Id == r.ScheduleId));
            e.HasKey(r => new { r.Id, r.At });
            e.HasOne<Schedule>().WithMany().HasForeignKey(r => r.ScheduleId).OnDelete(DeleteBehavior.Cascade);
            e.Property(r => r.Result).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Error).HasMaxLength(300);
            e.HasIndex(r => new { r.AccountId, r.At });
            e.HasIndex(r => r.CommandId);
        });

        builder.Entity<Schedule>(e =>
        {
            Owned(e);
            e.HasQueryFilter(s => s.AccountId == AccountId && (ShowTrash || s.DeletedAt == null) && (
                Set<Device>().Any(d => d.Id == s.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId)))
                || Set<Place>().Any(p => p.Id == s.PlaceId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id)))));
            e.Ignore(s => s.Room);
            e.Ignore(s => s.Site);
            e.Ignore(s => s.Timetable);
            e.Ignore(s => s.Zone);
            e.Property(s => s.Type).HasMaxLength(40);
            e.Property(s => s.Sun).HasConversion<string>().HasMaxLength(10);
            e.Property(s => s.Days).HasMaxLength(7);
            e.Property(s => s.TimeZone).HasMaxLength(64);
            e.Property(s => s.LastError).HasMaxLength(300);
            e.Property(s => s.LastResult).HasConversion<string>().HasMaxLength(20);
            Json(e.Property(s => s.Data));
            // Peut être nul : EF Core écrit alors NULL sans passer par la conversion ni la comparaison.
            Json(e.Property(s => s.Undoes!));
            // Supprimer l'appareil, ou le lieu, supprime ce qui était programmé pour lui.
            e.HasOne(s => s.Device).WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Place).WithMany().HasForeignKey(s => s.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => s.NextAt);
        });

        builder.Entity<Notice>(e =>
        {
            e.HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId);
            e.Property(n => n.Title).HasMaxLength(200);
            e.Property(n => n.Page).HasMaxLength(200);
            e.HasIndex(n => n.DueAt);
        });

        builder.Entity<DeviceEvent>(e =>
        {
            e.HasOne<Account>().WithMany().HasForeignKey(v => v.AccountId);
            e.HasQueryFilter(v => v.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == v.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            // La date fait partie de la clé parce que PostgreSQL l'exige d'une table découpée par date.
            e.HasKey(v => new { v.Id, v.At });
            e.Property(v => v.Type).HasConversion<string>().HasMaxLength(20);
            Json(e.Property(v => v.Data));
            e.HasOne(v => v.Device).WithMany().HasForeignKey(v => v.DeviceId);
            e.HasIndex(v => new { v.AccountId, v.At });
            e.HasIndex(v => new { v.DeviceId, v.At });
            e.Property(v => v.Signal).HasMaxLength(40);
            e.Property(v => v.MessageId).HasMaxLength(64);
            // Un message reçu deux fois ne compte qu'une fois : la base le garantit pour une carte qui date ses
            // messages (même date à chaque envoi), MessageStore pour les autres (date de réception).
            e.HasIndex(v => new { v.DeviceId, v.MessageId, v.At }).IsUnique().HasFilter("\"MessageId\" IS NOT NULL");
        });

        builder.Entity<ElementChange>(e =>
        {
            e.HasOne<Account>().WithMany().HasForeignKey(c => c.AccountId);
            e.HasQueryFilter(c => c.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == c.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.HasKey(c => new { c.Id, c.At });
            e.HasOne<Device>().WithMany().HasForeignKey(c => c.DeviceId);
            e.HasIndex(c => new { c.DeviceId, c.At });
            e.Property(c => c.Element).HasMaxLength(40);
            e.Property(c => c.Signal).HasMaxLength(40);
            e.Property(c => c.Value).HasMaxLength(100);
        });

        builder.Entity<Photo>(e =>
        {
            e.HasQueryFilter(p => p.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == p.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.HasKey(p => p.EventId);
            e.Property(p => p.EventId).ValueGeneratedNever();
            e.Property(p => p.DeviceId).HasMaxLength(20);
            e.Property(p => p.Signal).HasMaxLength(40);
            // Effacer l'appareil efface l'image. Pas de lien vers l'événement : voir Photo.EventId.
            e.HasOne<Device>().WithMany().HasForeignKey(p => p.DeviceId);
            e.HasIndex(p => new { p.DeviceId, p.At });
            e.HasIndex(p => p.At);
        });

        builder.Entity<AlertRule>(e =>
        {
            Owned(e);
            e.HasQueryFilter(r => r.AccountId == AccountId && (ShowTrash || r.DeletedAt == null) && (
                (r.PlaceId == null && r.DeviceId == null && AllPlaces)
                || Set<Place>().Any(p => p.Id == r.PlaceId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id)))
                || Set<Device>().Any(d => d.Id == r.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId)))));
            e.Property(r => r.Name).HasMaxLength(Names.MaxLength);
            e.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Comparison).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Signal).HasMaxLength(40);
            e.Property(r => r.State).HasMaxLength(100);
            e.Property(r => r.Element).HasMaxLength(40);
            JsonOf(e.Property(r => r.Silence!));
            JsonOf(e.Property(r => r.Modes)).HasDefaultValueSql("'[]'::jsonb");
            // Supprimer le lieu ou l'appareil supprime ses règles.
            e.HasOne<Place>().WithMany().HasForeignKey(r => r.PlaceId);
            e.HasOne<Device>().WithMany().HasForeignKey(r => r.DeviceId);
        });

        builder.Entity<Alert>(e =>
        {
            Owned(e);
            e.HasQueryFilter(a => a.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == a.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId)))
                && Set<AlertRule>().Any(r => r.Id == a.RuleId && (ShowTrash || r.DeletedAt == null)));
            e.HasOne(a => a.Rule).WithMany().HasForeignKey(a => a.RuleId);
            e.HasOne(a => a.Device).WithMany().HasForeignKey(a => a.DeviceId);
            e.Property(a => a.Element).HasMaxLength(40);
            e.Property(a => a.ElementName).HasMaxLength(200);
            // Une seule alerte en cours par règle et par appareil, ou par élément.
            e.HasIndex(a => new { a.RuleId, a.DeviceId, a.Element }).IsUnique().AreNullsDistinct(false).HasFilter("\"ClosedAt\" IS NULL");
            e.HasIndex(a => new { a.AccountId, a.OpenedAt });
            e.HasOne(a => a.Outage).WithMany().HasForeignKey(a => a.OutageId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Outage>(e =>
        {
            Owned(e);
            e.HasQueryFilter(o => o.AccountId == AccountId
                && Set<Place>().Any(p => p.Id == o.PlaceId && (ShowTrash || p.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(p.Id))));
            e.HasOne<Place>().WithMany().HasForeignKey(o => o.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.Property(o => o.Cause).HasConversion<string>().HasMaxLength(20);
            e.Ignore(o => o.Whole);
            e.HasIndex(o => o.PlaceId).HasFilter("\"EndedAt\" IS NULL");
        });

        builder.Entity<OpenFault>(e =>
        {
            MapFault(e);
            // Une seule panne en cours par sorte et par appareil, ou par objet derrière lui.
            e.HasIndex(f => new { f.DeviceId, f.Kind, f.Element }).IsUnique().AreNullsDistinct(false);
        });

        builder.Entity<Fault>(e =>
        {
            MapFault(e);
            // La date fait partie de la clé parce que PostgreSQL l'exige d'une table découpée par date.
            e.HasKey(f => new { f.Id, f.EndedAt });
            e.HasIndex(f => new { f.AccountId, f.Since });
            e.HasIndex(f => new { f.DeviceId, f.Since });
        });

        builder.Entity<FaultCursor>(e =>
        {
            Owned(e);
            e.HasQueryFilter(c => c.AccountId == AccountId);
            e.HasKey(c => c.AccountId);
        });

        builder.Entity<AlertPreference>(e =>
        {
            e.HasKey(p => p.UserId);
            e.Property(p => p.TimeZone).HasMaxLength(64);
            // Vrai pour ceux qui avaient déjà réglé leurs heures calmes. Sans sentinelle, EF ignorerait un « non ».
            e.Property(p => p.UrgentAnytime).HasDefaultValue(true).HasSentinel(true);
            e.HasOne<AppUser>().WithOne().HasForeignKey<AlertPreference>(p => p.UserId);
        });

        builder.Entity<Visit>(e =>
        {
            e.HasKey(v => v.UserId);
            e.HasOne<AppUser>().WithOne().HasForeignKey<Visit>(v => v.UserId);
        });

        builder.Entity<NotificationChoice>(e =>
        {
            e.HasKey(c => new { c.UserId, c.Topic });
            // Le code de la catégorie, pas son numéro : une catégorie ajoutée ne décale rien.
            e.Property(c => c.Topic).HasMaxLength(20).HasConversion(
                t => Kiwibi.Core.Notifications.Topics.Code(t), code => Kiwibi.Core.Notifications.Topics.Parse(code)!.Value);
            e.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<BulletinPreference>(e =>
        {
            e.HasKey(p => p.UserId);
            e.Property(p => p.TimeZone).HasMaxLength(64);
            e.HasOne(p => p.User).WithOne().HasForeignKey<BulletinPreference>(p => p.UserId);
            e.HasIndex(p => p.NextAt);
        });

        builder.Entity<ReadingMail>(e =>
        {
            e.HasKey(m => new { m.UserId, m.Rhythm });
            e.Property(m => m.Rhythm).HasConversion<string>().HasMaxLength(10);
            e.Property(m => m.Format).HasConversion<string>().HasMaxLength(10);
            e.Property(m => m.TimeZone).HasMaxLength(64);
            e.Ignore(m => m.Zone);
            e.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId);
            e.HasIndex(m => m.NextAt);
        });

        builder.Entity<AlertDelivery>(e =>
        {
            e.HasQueryFilter(d => d.Alert!.AccountId == AccountId);
            e.HasKey(d => new { d.AlertId, d.UserId });
            e.HasOne(d => d.Alert).WithMany().HasForeignKey(d => d.AlertId);
            e.HasOne(d => d.User).WithMany().HasForeignKey(d => d.UserId);
            e.HasIndex(d => d.DueAt);
        });

        builder.Entity<Favorite>(e =>
        {
            Owned(e);
            e.HasQueryFilter(f => f.AccountId == AccountId
                && Set<Device>().Any(d => d.Id == f.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
            e.Property(f => f.Type).HasMaxLength(81);
            e.Property(f => f.Element).HasMaxLength(40);
            e.HasIndex(f => new { f.UserId, f.DeviceId, f.Type, f.Element }).IsUnique().AreNullsDistinct(false);
            e.HasOne<AppUser>().WithMany().HasForeignKey(f => f.UserId);
            // Supprimer l'appareil supprime les favoris qui le visent.
            e.HasOne(f => f.Device).WithMany().HasForeignKey(f => f.DeviceId);
        });
        builder.Entity<PersonalHome>(e =>
        {
            Owned(e);
            e.HasKey(h => new { h.AccountId, h.UserId });
            e.HasQueryFilter(h => h.AccountId == AccountId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(h => h.UserId);
            e.Property(h => h.Layout).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, WidgetJson),
                text => JsonSerializer.Deserialize<Kiwibi.Core.Home.HomeLayout>(text, WidgetJson)!);
        });

        builder.Entity<PushSubscription>(e =>
        {
            e.Property(s => s.Endpoint).HasMaxLength(Kiwibi.Core.Push.PushEndpoints.MaxLength);
            e.Property(s => s.P256dh).HasMaxLength(200);
            e.Property(s => s.Auth).HasMaxLength(200);
            e.HasIndex(s => s.Endpoint).IsUnique();
            e.HasIndex(s => s.UserId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId);
            e.HasOne<Session>().WithMany().HasForeignKey(s => s.SessionId);
        });

        builder.Entity<PushKey>(e =>
        {
            e.Property(k => k.Id).ValueGeneratedNever();
            e.Property(k => k.PublicKey).HasMaxLength(200);
        });

        CatalogModel.Map(builder);
        AnnouncementModel.Map(builder);
        UnansweredModel.Map(builder);
        CompatibleModel.Map(builder);

        foreach (var type in builder.Model.GetEntityTypes().Where(t => typeof(ITrashable).IsAssignableFrom(t.ClrType)).ToList())
            builder.Entity(type.ClrType).Property(nameof(ITrashable.DeletedBy)).HasMaxLength(100);
    }

    /// <summary>
    /// Cette donnée appartient à un compte. Les filtres ci-dessus limitent toute lecture au compte courant et aux
    /// lieux du membre, sans avoir à y penser dans chaque requête.
    /// </summary>
    private static void Owned<T>(EntityTypeBuilder<T> entity) where T : class, IAccountOwned =>
        entity.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId);

    private void MapFault<T>(EntityTypeBuilder<T> e) where T : FaultBase
    {
        Owned(e);
        e.HasQueryFilter(f => f.AccountId == AccountId
            && Set<Device>().Any(d => d.Id == f.DeviceId && (ShowTrash || d.DeletedAt == null) && (AllPlaces || PlaceIds.Contains(d.PlaceId))));
        e.Property(f => f.Id).ValueGeneratedNever();
        e.HasOne<Device>().WithMany().HasForeignKey(f => f.DeviceId);
        e.Property(f => f.Kind).HasConversion<string>().HasMaxLength(20);
        e.Property(f => f.Cause).HasConversion<string>().HasMaxLength(30);
        e.Property(f => f.Element).HasMaxLength(40);
        Json(e.Property(f => f.Data));
    }

    /// <summary>Une valeur toujours remplacée en entier, jamais modifiée sur place.</summary>
    private static PropertyBuilder<T> JsonOf<T>(PropertyBuilder<T> property) where T : class => property
        .HasColumnType("jsonb")
        .HasConversion(
            value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
            text => JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!,
            new ValueComparer<T>((a, b) => ReferenceEquals(a, b), value => value.GetHashCode(), value => value));

    private static void Json(PropertyBuilder<Dictionary<string, string>> property) => property
        .HasColumnType("jsonb")
        .HasConversion(
            value => JsonSerializer.Serialize(value, JsonSerializerOptions.Default),
            text => JsonSerializer.Deserialize<Dictionary<string, string>>(text, JsonSerializerOptions.Default)!,
            new ValueComparer<Dictionary<string, string>>(
                (a, b) => a!.Count == b!.Count && !a.Except(b).Any(),
                value => value.Count,
                value => new Dictionary<string, string>(value)));

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        CheckAccount();
        await PseudonymStamp.DrawAsync<AppUser>(this, Pseudonyms.Person, cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        CheckAccount();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <summary>Même règle pour l'écriture : le compte est rempli ici, et celui d'un autre est refusé.</summary>
    private void CheckAccount()
    {
        foreach (var entry in ChangeTracker.Entries<IAccountOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            if (entry.State == EntityState.Added && entry.Entity.AccountId == Guid.Empty && current.Id is { } id)
                entry.Entity.AccountId = id;
            if (entry.Entity.AccountId != current.Id)
                throw new InvalidOperationException("Écriture refusée : cette donnée n'est pas celle du compte courant.");
        }
    }
}
