using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExpiresAt",
                table: "Accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Accounts",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "customer");

            // Les comptes déjà là sont des clients.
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
                     AND (w."FailingSince" IS NOT NULL OR w."PausedBecause" IN ('Failing', 'Gone')))::int AS "WebhooksFailing",
                    (SELECT min(d."FirstSeenAt") FROM "Devices" d WHERE d."AccountId" = a."Id") AS "FirstCardAt",
                    CASE WHEN a."WelcomeHelpSentAt" > a."CreatedAt" THEN a."WelcomeHelpSentAt" END AS "HelpMailAt",
                    a."Kind", a."ExpiresAt"
                FROM "Accounts" a;
                """);
            // L'état du parc ne compte que les cartes des clients : ni celles des démonstrations, ni celles du bac à sable.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW support."FleetHealth" AS
                SELECT d."Contract" ->> 'model' AS "Model", d."Version", d."Sdk",
                    count(*)::int AS "Devices",
                    count(DISTINCT d."AccountId")::int AS "Accounts",
                    (count(*) FILTER (WHERE d."Online"))::int AS "Online",
                    COALESCE(sum(c."Cuts"), 0)::int AS "Cuts",
                    COALESCE(sum(c."Crashes"), 0)::int AS "Crashes"
                FROM "Devices" d
                LEFT JOIN LATERAL (
                    SELECT count(*) FILTER (WHERE e."Type" = 'Offline') AS "Cuts",
                        count(*) FILTER (WHERE e."Type" = 'Reported' AND e."Signal" = 'restarted'
                            AND e."Data" ->> 'reason' IN ('crash', 'watchdog', 'brownout')) AS "Crashes"
                    FROM "Events" e
                    WHERE e."DeviceId" = d."Id" AND e."At" >= now() - interval '7 days'
                ) c ON true
                WHERE d."DeletedAt" IS NULL AND d."ProtectedSecret" IS NOT NULL AND d."FirstSeenAt" IS NOT NULL
                    AND EXISTS (SELECT 1 FROM "Accounts" a WHERE a."Id" = d."AccountId" AND a."Kind" = 'customer')
                GROUP BY 1, 2, 3;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW support."FleetHealth" AS
                SELECT d."Contract" ->> 'model' AS "Model", d."Version", d."Sdk",
                    count(*)::int AS "Devices",
                    count(DISTINCT d."AccountId")::int AS "Accounts",
                    (count(*) FILTER (WHERE d."Online"))::int AS "Online",
                    COALESCE(sum(c."Cuts"), 0)::int AS "Cuts",
                    COALESCE(sum(c."Crashes"), 0)::int AS "Crashes"
                FROM "Devices" d
                LEFT JOIN LATERAL (
                    SELECT count(*) FILTER (WHERE e."Type" = 'Offline') AS "Cuts",
                        count(*) FILTER (WHERE e."Type" = 'Reported' AND e."Signal" = 'restarted'
                            AND e."Data" ->> 'reason' IN ('crash', 'watchdog', 'brownout')) AS "Crashes"
                    FROM "Events" e
                    WHERE e."DeviceId" = d."Id" AND e."At" >= now() - interval '7 days'
                ) c ON true
                WHERE d."DeletedAt" IS NULL AND d."ProtectedSecret" IS NOT NULL AND d."FirstSeenAt" IS NOT NULL
                GROUP BY 1, 2, 3;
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
                     AND (w."FailingSince" IS NOT NULL OR w."PausedBecause" IN ('Failing', 'Gone')))::int AS "WebhooksFailing",
                    (SELECT min(d."FirstSeenAt") FROM "Devices" d WHERE d."AccountId" = a."Id") AS "FirstCardAt",
                    CASE WHEN a."WelcomeHelpSentAt" > a."CreatedAt" THEN a."WelcomeHelpSentAt" END AS "HelpMailAt"
                FROM "Accounts" a;
                GRANT SELECT ON support."Accounts" TO kiwibi_admin;
                """);
            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Accounts");
        }
    }
}
