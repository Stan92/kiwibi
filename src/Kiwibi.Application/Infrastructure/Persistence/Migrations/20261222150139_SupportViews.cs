using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SupportViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FirstSeenAt",
                table: "Devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FirstSignInAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSignInAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            // Ce que l'on savait déjà : la plus ancienne et la plus récente trace gardée.
            migrationBuilder.Sql("""
                UPDATE "AspNetUsers" u SET "FirstSignInAt" = s.first, "LastSignInAt" = s.last
                FROM (SELECT "UserId", min("At") AS first, max("At") AS last FROM "SignIns" WHERE "Kind" = 'Success' GROUP BY "UserId") s
                WHERE u."Id" = s."UserId";
                UPDATE "Devices" d SET "FirstSeenAt" = e.first
                FROM (SELECT "DeviceId", min("At") AS first FROM "Events" WHERE "Type" = 'Online' GROUP BY "DeviceId") e
                WHERE d."Id" = e."DeviceId";
                """);

            // Ce que l'administration a le droit de lire : seulement ces colonnes, jamais les tables elles-mêmes.
            // Ni nom de lieu ou d'appareil, ni mesure, événement, photo, conversation, clé ou contenu d'une commande.
            migrationBuilder.Sql("""
                CREATE SCHEMA support;
                GRANT USAGE ON SCHEMA support TO kiwibi_admin;

                CREATE VIEW support."Accounts" AS
                SELECT a."Id", a."Name", a."CreatedAt", a."SuspendedAt",
                    (SELECT count(*) FROM "Places" p WHERE p."AccountId" = a."Id")::int AS "Places",
                    (SELECT count(*) FROM "Memberships" m WHERE m."AccountId" = a."Id")::int AS "Users",
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id")::int AS "Devices",
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."Online")::int AS "Online",
                    GREATEST(
                        (SELECT max(d."LastSeenAt") FROM "Devices" d WHERE d."AccountId" = a."Id"),
                        (SELECT max(u."LastSignInAt") FROM "Memberships" m JOIN "AspNetUsers" u ON u."Id" = m."UserId"
                         WHERE m."AccountId" = a."Id")) AS "LastActivityAt"
                FROM "Accounts" a;

                CREATE VIEW support."Members" AS
                SELECT m."AccountId", u."Id" AS "UserId", u."DisplayName", u."Email", m."Role",
                    u."TwoFactorEnabled", u."PasswordHash" IS NULL AS "Invited", u."EmailConfirmed",
                    u."CreatedAt", u."FirstSignInAt", u."LastSignInAt"
                FROM "Memberships" m JOIN "AspNetUsers" u ON u."Id" = m."UserId";

                CREATE VIEW support."Places" AS
                SELECT p."Id", p."AccountId", p."Latitude", p."Longitude",
                    (SELECT count(*) FROM "Devices" d WHERE d."PlaceId" = p."Id")::int AS "Devices"
                FROM "Places" p;

                CREATE VIEW support."Devices" AS
                SELECT d."Id", d."AccountId", d."PlaceId", d."Contract" ->> 'model' AS "Model", d."Contract" ->> 'maker' AS "Maker",
                    COALESCE(d."Contract" ->> 'category', d."Category") AS "Category", d."Version", d."Sdk",
                    d."Online", d."ProtectedSecret" IS NOT NULL AS "Linked", d."CreatedAt", d."FirstSeenAt", d."LastSeenAt"
                FROM "Devices" d;

                CREATE VIEW support."AiThisMonth" AS
                SELECT c."AccountId", count(*)::int AS "Calls"
                FROM "AiCalls" c WHERE c."At" >= date_trunc('month', now())
                GROUP BY c."AccountId";

                GRANT SELECT ON ALL TABLES IN SCHEMA support TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SCHEMA support CASCADE;");

            migrationBuilder.DropColumn(
                name: "FirstSeenAt",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "FirstSignInAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LastSignInAt",
                table: "AspNetUsers");
        }
    }
}
