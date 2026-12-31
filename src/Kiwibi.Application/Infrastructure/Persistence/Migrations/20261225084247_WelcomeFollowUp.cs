using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WelcomeFollowUp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Les comptes d'avant l'e-mail d'aide portent tous la date de la migration WelcomeHelp, la plus ancienne de la colonne :
            // ils passent à leur date de création, qui veut dire « rien envoyé ». Un envoi réel est toujours postérieur à la création.
            // La vue donne la première connexion d'une carte (même à la corbeille depuis) et la date de l'e-mail, s'il est parti.
            migrationBuilder.Sql("""
                UPDATE "Accounts" SET "WelcomeHelpSentAt" = "CreatedAt"
                WHERE "WelcomeHelpSentAt" = (SELECT min("WelcomeHelpSentAt") FROM "Accounts");
                CREATE OR REPLACE VIEW support."Accounts" AS
                SELECT a."Id", a."Name", a."CreatedAt", a."SuspendedAt",
                    (SELECT count(*) FROM "Places" p WHERE p."AccountId" = a."Id" AND p."DeletedAt" IS NULL)::int AS "Places",
                    (SELECT count(*) FROM "Memberships" m WHERE m."AccountId" = a."Id")::int AS "Users",
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."DeletedAt" IS NULL)::int AS "Devices",
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."Online" AND d."DeletedAt" IS NULL)::int AS "Online",
                    GREATEST(
                        (SELECT max(d."LastSeenAt") FROM "Devices" d WHERE d."AccountId" = a."Id"),
                        (SELECT max(u."LastSignInAt") FROM "Memberships" m JOIN "AspNetUsers" u ON u."Id" = m."UserId"
                         WHERE m."AccountId" = a."Id")) AS "LastActivityAt",
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."DeletedAt" IS NOT NULL)::int AS "InTrash",
                    (SELECT count(*) FROM "Webhooks" w WHERE w."AccountId" = a."Id")::int AS "Webhooks",
                    (SELECT count(*) FROM "Webhooks" w WHERE w."AccountId" = a."Id"
                     AND (w."FailingSince" IS NOT NULL OR w."PausedBecause" IN ('Failing', 'Gone')))::int AS "WebhooksFailing",
                    (SELECT min(d."FirstSeenAt") FROM "Devices" d WHERE d."AccountId" = a."Id") AS "FirstCardAt",
                    CASE WHEN a."WelcomeHelpSentAt" > a."CreatedAt" THEN a."WelcomeHelpSentAt" END AS "HelpMailAt"
                FROM "Accounts" a;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP VIEW support."Accounts";
                CREATE VIEW support."Accounts" AS
                SELECT a."Id", a."Name", a."CreatedAt", a."SuspendedAt",
                    (SELECT count(*) FROM "Places" p WHERE p."AccountId" = a."Id" AND p."DeletedAt" IS NULL)::int AS "Places",
                    (SELECT count(*) FROM "Memberships" m WHERE m."AccountId" = a."Id")::int AS "Users",
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."DeletedAt" IS NULL)::int AS "Devices",
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."Online" AND d."DeletedAt" IS NULL)::int AS "Online",
                    GREATEST(
                        (SELECT max(d."LastSeenAt") FROM "Devices" d WHERE d."AccountId" = a."Id"),
                        (SELECT max(u."LastSignInAt") FROM "Memberships" m JOIN "AspNetUsers" u ON u."Id" = m."UserId"
                         WHERE m."AccountId" = a."Id")) AS "LastActivityAt",
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."DeletedAt" IS NOT NULL)::int AS "InTrash",
                    (SELECT count(*) FROM "Webhooks" w WHERE w."AccountId" = a."Id")::int AS "Webhooks",
                    (SELECT count(*) FROM "Webhooks" w WHERE w."AccountId" = a."Id"
                     AND (w."FailingSince" IS NOT NULL OR w."PausedBecause" IN ('Failing', 'Gone')))::int AS "WebhooksFailing"
                FROM "Accounts" a;
                GRANT SELECT ON support."Accounts" TO kiwibi_admin;
                """);
        }
    }
}
