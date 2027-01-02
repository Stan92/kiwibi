using System.Text.Json;
using Kiwibi.Admin.Domain;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Messages;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Kiwibi.Admin.Persistence;

/// <summary>
/// La base, vue par l'administration. Ses propres tables sont dans le schéma « admin », qu'elle met à jour elle-même au
/// démarrage. Le reste (journal, vues sur les comptes) est créé par les migrations de Kiwibi.Cloud.
/// </summary>
public sealed class AdminDbContext(DbContextOptions<AdminDbContext> options) : IdentityUserContext<Operator, Guid>(options)
{
    public const string Schema = "admin";

    public DbSet<OperatorSession> Sessions => Set<OperatorSession>();
    public DbSet<OperatorAction> Actions => Set<OperatorAction>();
    /// <summary>Créée par Kiwibi.Cloud : l'administration ajoute et lit, Kiwibi exécute et note le résultat.</summary>
    public DbSet<Kiwibi.Application.Domain.SupportRequest> SupportRequests => Set<Kiwibi.Application.Domain.SupportRequest>();
    public DbSet<UseCases.CustomerInvitation> CustomerInvitations => Set<UseCases.CustomerInvitation>();
    public DbSet<SupportTicketRow> SupportTickets => Set<SupportTicketRow>();
    public DbSet<SupportGrantRow> Grants => Set<SupportGrantRow>();
    public DbSet<SupportGrantEventRow> GrantEvents => Set<SupportGrantEventRow>();

    /// <summary>Le vocabulaire commun de Kiwibi : la base ne laisse changer ni un code, ni un ordre interne.</summary>
    public DbSet<Kiwibi.Core.Catalog.Signal> Signals => Set<Kiwibi.Core.Catalog.Signal>();
    public DbSet<Kiwibi.Core.Catalog.Order> Orders => Set<Kiwibi.Core.Catalog.Order>();
    public DbSet<Kiwibi.Application.Domain.CatalogName> CatalogNames => Set<Kiwibi.Application.Domain.CatalogName>();
    public DbSet<Kiwibi.Core.Announcements.Announcement> Announcements => Set<Kiwibi.Core.Announcements.Announcement>();
    /// <summary>Écrites par l'assistant de Kiwibi ; l'administration ne change que leur date de traitement.</summary>
    public DbSet<Kiwibi.Core.Ai.UnansweredQuestion> UnansweredQuestions => Set<Kiwibi.Core.Ai.UnansweredQuestion>();

    public DbSet<OperatorAiKey> AiKeys => Set<OperatorAiKey>();
    public DbSet<AssistantSettings> AssistantSettings => Set<AssistantSettings>();
    /// <summary>Créée par Kiwibi.Cloud, découpée par mois : l'administration ajoute, lit et ferme ses appels.</summary>
    public DbSet<OperatorAiCall> AiCalls => Set<OperatorAiCall>();
    /// <summary>Créées par Kiwibi.Cloud : les messages sont découpés par mois.</summary>
    public DbSet<OperatorAiConversation> AiConversations => Set<OperatorAiConversation>();
    public DbSet<OperatorAiMessage> AiMessages => Set<OperatorAiMessage>();
    public DbSet<OperatorAiOutput> AiOutputs => Set<OperatorAiOutput>();

    // Lecture seule, par les vues de Kiwibi.Cloud.
    public IQueryable<SupportAccount> Accounts => Set<SupportAccount>().AsNoTracking();
    /// <summary>Les vrais clients : les chiffres, la carte, « À accompagner » et Kiwa ne comptent qu'eux.</summary>
    public IQueryable<SupportAccount> Customers => Accounts.Where(a => a.Kind == Kiwibi.Core.Accounts.AccountKind.Customer);
    public IQueryable<SupportMember> Members => Set<SupportMember>().AsNoTracking();
    public IQueryable<SupportPlace> Places => Set<SupportPlace>().AsNoTracking();
    public IQueryable<SupportDevice> Devices => Set<SupportDevice>().AsNoTracking();
    public IQueryable<SupportFleetRow> Fleet => Set<SupportFleetRow>().AsNoTracking();
    /// <summary>Les seuils de l'état du parc : une table de Kiwibi, dont l'administration ne change que les valeurs.</summary>
    public DbSet<Kiwibi.Application.Domain.FleetLimits> FleetLimits => Set<Kiwibi.Application.Domain.FleetLimits>();
    /// <summary>Ce que Kiwibi sait des cartes hors ligne : la cause dans la fiche d'un compte.</summary>
    public DbSet<Kiwibi.Application.Domain.OfflineFact> OfflineFacts => Set<Kiwibi.Application.Domain.OfflineFact>();
    public DbSet<Kiwibi.Application.Domain.WelcomeSettings> WelcomeSettings => Set<Kiwibi.Application.Domain.WelcomeSettings>();
    public DbSet<Kiwibi.Application.Domain.SandboxLimits> SandboxLimits => Set<Kiwibi.Application.Domain.SandboxLimits>();
    public IQueryable<SupportAiMonth> AiThisMonth => Set<SupportAiMonth>().AsNoTracking();
    public IQueryable<SupportCatalogUse> CatalogUses => Set<SupportCatalogUse>().AsNoTracking();
    public IQueryable<SupportHelpThread> HelpThreads => Set<SupportHelpThread>().AsNoTracking();
    public IQueryable<SupportHelpMessage> HelpMessages => Set<SupportHelpMessage>().AsNoTracking();
    public IQueryable<SupportHelpImage> HelpImages => Set<SupportHelpImage>().AsNoTracking();
    public DbSet<HelpAssignment> HelpAssignments => Set<HelpAssignment>();
    public DbSet<AccountNote> Notes => Set<AccountNote>();

    // « État du service » : ce que Kiwibi et « backup.sh » comptent par jour, et ce que l'administration en retient.
    public IQueryable<MailDay> MailDays => Set<MailDay>().AsNoTracking();
    public IQueryable<BackupDay> BackupDays => Set<BackupDay>().AsNoTracking();
    public DbSet<ServiceIncident> ServiceIncidents => Set<ServiceIncident>();
    public DbSet<ServiceSeen> ServicesSeen => Set<ServiceSeen>();
    public DbSet<DiskDay> DiskDays => Set<DiskDay>();
    // La page d'état publique.
    public DbSet<StatusDay> StatusDays => Set<StatusDay>();
    public DbSet<StatusSettings> StatusSettings => Set<StatusSettings>();
    // Les listes d'appareils compatibles : la table est à Kiwibi, la dernière recherche à l'administration.
    public DbSet<Kiwibi.Application.Domain.CompatibleRelease> CompatibleReleases => Set<Kiwibi.Application.Domain.CompatibleRelease>();
    public DbSet<CompatibleCheck> CompatibleChecks => Set<CompatibleCheck>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);

        builder.Entity<MailDay>(e => { ServiceDays.Map(e); e.ToTable("MailDays", "public", t => t.ExcludeFromMigrations()); });
        builder.Entity<BackupDay>(e => { ServiceDays.Map(e); e.ToTable("BackupDays", "public", t => t.ExcludeFromMigrations()); });
        builder.Entity<ServiceIncident>(e =>
        {
            e.ToTable("ServiceIncidents");
            e.Property(i => i.Subject).HasConversion<string>().HasMaxLength(20);
            // Un seul souci ouvert par sujet.
            e.HasIndex(i => i.Subject).IsUnique().HasFilter("\"EndedAt\" IS NULL");
        });
        builder.Entity<ServiceSeen>(e => { e.ToTable("ServicesSeen"); e.HasKey(s => s.Name); e.Property(s => s.Name).HasMaxLength(200); });
        builder.Entity<DiskDay>(e => { e.ToTable("DiskDays"); e.HasKey(d => d.Day); });
        builder.Entity<StatusDay>(e =>
        {
            e.ToTable("StatusDays");
            e.HasKey(d => new { d.Service, d.Day });
            e.Property(d => d.Service).HasConversion<string>().HasMaxLength(20);
            e.Property(d => d.Worst).HasConversion<string>().HasMaxLength(20);
        });
        builder.Entity<StatusSettings>(e => { e.ToTable("StatusSettings"); e.Property(s => s.Id).ValueGeneratedNever(); e.Ignore(s => s.Rules); });

        builder.Entity<Operator>(e =>
        {
            e.ToTable("Operators");
            e.Property(o => o.DisplayName).HasMaxLength(100);
            e.Property(o => o.Role).HasConversion<string>().HasMaxLength(30);
            e.Property(o => o.Language).HasMaxLength(5);
            e.Property(o => o.Pseudonym).HasMaxLength(Pseudonyms.Written);
            e.HasIndex(o => o.Pseudonym).IsUnique();
        });
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("OperatorClaims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("OperatorLogins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("OperatorTokens");
        builder.Entity<IdentityUserPasskey<Guid>>().ToTable("OperatorPasskeys");
        Kiwibi.Application.Infrastructure.Security.PasskeyUse.MapPasskeys(builder);

        builder.Entity<OperatorSession>(e =>
        {
            e.ToTable("OperatorSessions");
            e.Property(s => s.Hash).HasMaxLength(64);
            e.HasIndex(s => s.Hash).IsUnique();
            e.Property(s => s.Browser).HasMaxLength(Visitor.MaxBrowser);
            e.Property(s => s.Address).HasMaxLength(45);
            e.HasOne(s => s.Operator).WithMany().HasForeignKey(s => s.OperatorId).OnDelete(DeleteBehavior.Cascade);
        });

        // Créée par Kiwibi.Cloud, découpée par mois : à ne pas toucher ici.
        builder.Entity<OperatorAction>(e =>
        {
            e.ToTable("OperatorActions", "public", t => t.ExcludeFromMigrations());
            e.HasKey(a => new { a.Id, a.At });
        });

        builder.Entity<OperatorAiKey>(e =>
        {
            e.ToTable("AiKeys");
            e.Property(k => k.Provider).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(k => k.Provider).IsUnique();
            e.Property(k => k.Hint).HasMaxLength(8);
            e.HasOne<Operator>().WithMany().HasForeignKey(k => k.SetBy).OnDelete(DeleteBehavior.SetNull);
        });
        builder.Entity<AssistantSettings>(e =>
        {
            e.ToTable("AssistantSettings");
            e.Property(s => s.Id).ValueGeneratedNever();
        });
        builder.Entity<OperatorAiCall>(e =>
        {
            e.ToTable("OperatorAiCalls", "public", t => t.ExcludeFromMigrations());
            e.HasKey(c => new { c.Id, c.At });
            e.Property(c => c.Provider).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Outcome).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Model).HasMaxLength(100);
        });

        builder.Entity<OperatorAiConversation>(e =>
        {
            e.ToTable("OperatorAiConversations", "public", t => t.ExcludeFromMigrations());
            e.Property(c => c.Title).HasMaxLength(80);
        });
        builder.Entity<OperatorAiMessage>(e =>
        {
            e.ToTable("OperatorAiMessages", "public", t => t.ExcludeFromMigrations());
            e.HasKey(m => new { m.Id, m.At });
            e.Property(m => m.Provider).HasConversion<string>().HasMaxLength(20);
            e.HasOne<OperatorAiConversation>().WithMany().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<OperatorAiOutput>(e =>
        {
            e.ToTable("OperatorAiOutputs", "public", t => t.ExcludeFromMigrations());
            e.HasOne<OperatorAiConversation>().WithMany().HasForeignKey(o => o.ConversationId).OnDelete(DeleteBehavior.Cascade);
            Kiwibi.Application.Infrastructure.Persistence.AiOutputMapping.Map(e);
        });

        builder.Entity<Kiwibi.Application.Domain.SupportRequest>(e =>
        {
            e.ToTable("SupportRequests", "public", t => t.ExcludeFromMigrations());
            e.Property(r => r.Kind).HasConversion<string>();
            e.Property(r => r.Outcome).HasConversion<string>();
            // Écrites par Kiwibi seul : l'administration n'a pas le droit de les remplir, même vides.
            e.Property(r => r.DoneAt).ValueGeneratedOnAdd();
            e.Property(r => r.Outcome).ValueGeneratedOnAdd();
            e.Property(r => r.Error).ValueGeneratedOnAdd();
        });
        builder.Entity<UseCases.CustomerInvitation>(e =>
        {
            e.ToTable("SignUpInvitations", "public", t => t.ExcludeFromMigrations());
            // Écrites par Kiwibi seul : l'administration n'a pas le droit de les remplir, même vides.
            e.Property(i => i.ResendAt).ValueGeneratedOnAdd();
            e.Property(i => i.CancelledAt).ValueGeneratedOnAdd();
            e.Property(i => i.TriedAt).ValueGeneratedOnAdd();
            e.Property(i => i.SentAt).ValueGeneratedOnAdd();
            e.Property(i => i.ExpiresAt).ValueGeneratedOnAdd();
            e.Property(i => i.AcceptedAt).ValueGeneratedOnAdd();
            e.Property(i => i.AccountId).ValueGeneratedOnAdd();
            e.Property(i => i.Error).ValueGeneratedOnAdd();
        });
        // Un ticket d'entrée en assistance : la base ne l'accepte que pour un accès ouvert, et pour deux minutes au plus.
        builder.Entity<SupportTicketRow>(e =>
        {
            e.ToTable("SupportTickets", "public", t => t.ExcludeFromMigrations());
            e.HasKey(t => t.Hash);
        });
        builder.Entity<SupportGrantRow>(e => e.ToView("Grants", Support));
        builder.Entity<SupportGrantEventRow>(e =>
        {
            e.ToView("GrantEvents", Support);
            e.HasKey(v => new { v.Id, v.At });
            e.Property(v => v.Kind).HasConversion<string>();
        });
        builder.Entity<SupportAccount>(e =>
        {
            e.ToView("Accounts", Support);
            e.Property(a => a.Kind).HasConversion(k => Kiwibi.Core.Accounts.AccountKinds.Code(k), c => Kiwibi.Core.Accounts.AccountKinds.Parse(c));
        });
        builder.Entity<SupportMember>(e =>
        {
            e.ToView("Members", Support);
            e.HasKey(m => new { m.AccountId, m.UserId });
            e.Property(m => m.Role).HasConversion<string>();
        });
        builder.Entity<SupportPlace>(e => e.ToView("Places", Support));
        builder.Entity<Kiwibi.Application.Domain.OfflineFact>(e =>
        {
            e.HasNoKey();
            e.ToView("OfflineFacts", Support);
        });
        builder.Entity<SupportDevice>(e =>
        {
            e.ToView("Devices", Support);
            e.Property(d => d.Hardware).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web), text => JsonSerializer.Deserialize<DeviceHardware>(text, JsonSerializerOptions.Web));
            e.Property(d => d.Sensors).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web), text => JsonSerializer.Deserialize<DeviceSensor[]>(text, JsonSerializerOptions.Web)!);
        });
        builder.Entity<SupportAiMonth>(e =>
        {
            e.ToView("AiThisMonth", Support);
            e.HasKey(a => a.AccountId);
        });
        builder.Entity<SupportFleetRow>(e =>
        {
            e.ToView("FleetHealth", Support);
            e.HasNoKey();
        });
        builder.Entity<Kiwibi.Application.Domain.FleetLimits>(e =>
        {
            e.ToTable("FleetLimits", "public", t => t.ExcludeFromMigrations());
            e.Property(f => f.Id).ValueGeneratedNever();
        });
        builder.Entity<Kiwibi.Application.Domain.WelcomeSettings>(e =>
        {
            e.ToTable("WelcomeSettings", "public", t => t.ExcludeFromMigrations());
            e.Property(w => w.Id).ValueGeneratedNever();
        });
        builder.Entity<Kiwibi.Application.Domain.SandboxLimits>(e =>
        {
            e.ToTable("SandboxLimits", "public", t => t.ExcludeFromMigrations());
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Ignore(s => s.Values);
        });
        builder.Entity<SupportCatalogUse>(e =>
        {
            e.ToView("CatalogUses", Support);
            e.HasNoKey();
        });
        builder.Entity<SupportHelpThread>(e =>
        {
            e.ToView("HelpThreads", Support);
            e.Property(t => t.Subject).HasConversion<string>();
            e.Property(t => t.State).HasConversion<string>();
            e.Property(t => t.Context).HasColumnType("jsonb").HasConversion(
                value => System.Text.Json.JsonSerializer.Serialize(value, System.Text.Json.JsonSerializerOptions.Web),
                text => System.Text.Json.JsonSerializer.Deserialize<Kiwibi.Application.Domain.HelpContext>(text, System.Text.Json.JsonSerializerOptions.Web)!);
        });
        builder.Entity<SupportHelpMessage>(e => e.ToView("HelpMessages", Support));
        builder.Entity<SupportHelpImage>(e => e.ToView("HelpImages", Support));
        builder.Entity<AccountNote>(e =>
        {
            e.ToTable("AccountNotes");
            e.Property(n => n.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(n => n.Text).HasMaxLength(AccountNote.MaxText);
            e.HasOne<Operator>().WithMany().HasForeignKey(n => n.AuthorId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(n => new { n.AccountId, n.CreatedAt });
            // Une seule note épinglée par compte.
            e.HasIndex(n => n.AccountId).IsUnique().HasFilter("\"Pinned\"").HasDatabaseName("IX_AccountNotes_Pinned");
            e.HasIndex(n => n.RemindOn).HasFilter("\"Kind\" = 'Todo' AND NOT \"Done\"");
        });
        builder.Entity<HelpAssignment>(e =>
        {
            e.ToTable("HelpAssignments");
            e.HasKey(a => a.ThreadId);
            e.HasOne<Operator>().WithMany().HasForeignKey(a => a.OperatorId).OnDelete(DeleteBehavior.Cascade);
        });
        Kiwibi.Application.Infrastructure.Persistence.CatalogModel.Map(builder, admin: true);
        Kiwibi.Application.Infrastructure.Persistence.AnnouncementModel.Map(builder, admin: true);
        Kiwibi.Application.Infrastructure.Persistence.UnansweredModel.Map(builder, admin: true);
        Kiwibi.Application.Infrastructure.Persistence.CompatibleModel.Map(builder, admin: true);
        builder.Entity<CompatibleCheck>(e => { e.ToTable("CompatibleChecks"); e.Property(c => c.Id).ValueGeneratedNever(); e.Property(c => c.Outcome).HasConversion<string>().HasMaxLength(20); e.Property(c => c.Version).HasMaxLength(40); e.Property(c => c.IgnoredVersion).HasMaxLength(40); e.Property(c => c.Detail).HasMaxLength(300); });
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await PseudonymStamp.DrawAsync<Operator>(this, Pseudonyms.Collaborator, cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private const string Support = "support";
}

/// <summary>Pour « dotnet ef migrations add » : aucune base n'est jointe.</summary>
public sealed class AdminDbContextFactory : IDesignTimeDbContextFactory<AdminDbContext>
{
    // La version du schéma d'Identity (avec les clés d'accès) se lit dans ses réglages, comme au démarrage.
    public AdminDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AdminDbContext>()
        .UseNpgsql("Host=127.0.0.1;Database=kiwibi;Username=kiwibi_admin", AdminDatabase.Options)
        .UseApplicationServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection()
            .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3).BuildServiceProvider())
        .Options);
}

public static class AdminDatabase
{
    /// <summary>L'historique des migrations de l'administration, à part de celui de Kiwibi.Cloud.</summary>
    public static void Options(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AdminDbContext.Schema);
}
