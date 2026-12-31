using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Trash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Schedules",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "Schedules",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Scenarios",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "Scenarios",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Places",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "Places",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "Devices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "AlertRules",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "AlertRules",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            // L'administration ne compte plus ce qui est à la corbeille ; elle sait combien d'appareils y sont.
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
                    (SELECT count(*) FROM "Devices" d WHERE d."AccountId" = a."Id" AND d."DeletedAt" IS NOT NULL)::int AS "InTrash"
                FROM "Accounts" a;

                CREATE OR REPLACE VIEW support."Places" AS
                SELECT p."Id", p."AccountId", p."Latitude", p."Longitude",
                    (SELECT count(*) FROM "Devices" d WHERE d."PlaceId" = p."Id" AND d."DeletedAt" IS NULL)::int AS "Devices"
                FROM "Places" p
                WHERE p."DeletedAt" IS NULL;

                CREATE OR REPLACE VIEW support."Devices" AS
                SELECT d."Id", d."AccountId", d."PlaceId", d."Contract" ->> 'model' AS "Model", d."Contract" ->> 'maker' AS "Maker",
                    COALESCE(d."Contract" ->> 'category', d."Category") AS "Category", d."Version", d."Sdk",
                    d."Online", d."ProtectedSecret" IS NOT NULL AS "Linked", d."CreatedAt", d."FirstSeenAt", d."LastSeenAt"
                FROM "Devices" d
                WHERE d."DeletedAt" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP VIEW support."Accounts";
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

                CREATE OR REPLACE VIEW support."Places" AS
                SELECT p."Id", p."AccountId", p."Latitude", p."Longitude",
                    (SELECT count(*) FROM "Devices" d WHERE d."PlaceId" = p."Id")::int AS "Devices"
                FROM "Places" p;

                CREATE OR REPLACE VIEW support."Devices" AS
                SELECT d."Id", d."AccountId", d."PlaceId", d."Contract" ->> 'model' AS "Model", d."Contract" ->> 'maker' AS "Maker",
                    COALESCE(d."Contract" ->> 'category', d."Category") AS "Category", d."Version", d."Sdk",
                    d."Online", d."ProtectedSecret" IS NOT NULL AS "Linked", d."CreatedAt", d."FirstSeenAt", d."LastSeenAt"
                FROM "Devices" d;
                GRANT SELECT ON support."Accounts" TO kiwibi_admin;
                """);

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Schedules");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "Schedules");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Places");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "Places");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "AlertRules");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "AlertRules");
        }
    }
}
