using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WebhookCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Le nombre de webhooks, et de ceux en échec ou mis en pause par Kiwibi ; jamais leurs adresses.
            migrationBuilder.Sql("""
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
                     AND (w."FailingSince" IS NOT NULL OR w."PausedBecause" IN ('Failing', 'Gone')))::int AS "WebhooksFailing"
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
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."DeletedAt" IS NOT NULL)::int AS "InTrash"
                FROM "Accounts" a;
                GRANT SELECT ON support."Accounts" TO kiwibi_admin;
                """);
        }
    }
}
