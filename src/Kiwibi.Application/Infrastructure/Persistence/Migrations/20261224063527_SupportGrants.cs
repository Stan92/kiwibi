using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SupportGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "GrantId",
                table: "Sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OperatorId",
                table: "AspNetUsers",
                type: "uuid",
                nullable: true);

            // Écrit à la main : EF Core ne sait pas créer une table découpée par mois. Colonnes de SupportGrantEvent.
            migrationBuilder.Sql("""
                CREATE TABLE "SupportGrantEvents" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "GrantId" uuid,
                    "Kind" character varying(20) NOT NULL,
                    "By" character varying(256),
                    "Subject" character varying(300),
                    CONSTRAINT "PK_SupportGrantEvents" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_SupportGrantEvents_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateTable(
                name: "SupportGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Photos = table.Column<bool>(type: "boolean", nullable: false),
                    Changes = table.Column<bool>(type: "boolean", nullable: false),
                    FirstSessionAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FirstChangeAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndNoticedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportGrants", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportGrants_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupportGrants_AspNetUsers_OpenedBy",
                        column: x => x.OpenedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupportTickets",
                columns: table => new
                {
                    Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    GrantId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Operator = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportTickets", x => x.Hash);
                    table.ForeignKey(
                        name: "FK_SupportTickets_SupportGrants_GrantId",
                        column: x => x.GrantId,
                        principalTable: "SupportGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_GrantId",
                table: "Sessions",
                column: "GrantId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_OperatorId",
                table: "AspNetUsers",
                column: "OperatorId",
                unique: true,
                filter: "\"OperatorId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupportGrantEvents_AccountId_At",
                table: "SupportGrantEvents",
                columns: new[] { "AccountId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportGrants_AccountId_EndsAt",
                table: "SupportGrants",
                columns: new[] { "AccountId", "EndsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportGrants_OpenedBy",
                table: "SupportGrants",
                column: "OpenedBy");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_GrantId",
                table: "SupportTickets",
                column: "GrantId");

            migrationBuilder.AddForeignKey(
                name: "FK_Sessions_SupportGrants_GrantId",
                table: "Sessions",
                column: "GrantId",
                principalTable: "SupportGrants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // En dernier, pour que chaque mois reçoive l'index. La durée de conservation est réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(
                    p_parent_table := 'public.SupportGrantEvents', p_control := 'At',
                    p_interval := '1 month', p_premake := 4);
                """);

            // L'administration voit les accès et leurs traces, et n'ajoute que des tickets, pour un accès ouvert à
            // cet instant : la règle est dans la base. La fonction lit l'accès avec les droits de Kiwibi, que
            // l'administration n'a pas sur la table.
            migrationBuilder.Sql("""
                CREATE VIEW support."Grants" AS
                SELECT g."Id", g."AccountId", g."OpenedAt", g."EndsAt", g."ClosedAt", g."Reason", g."Photos", g."Changes"
                FROM "SupportGrants" g;

                CREATE VIEW support."GrantEvents" AS
                SELECT e."Id", e."At", e."AccountId", e."GrantId", e."Kind", e."By", e."Subject"
                FROM "SupportGrantEvents" e;

                GRANT SELECT ON support."Grants", support."GrantEvents" TO kiwibi_admin;

                CREATE FUNCTION support.grant_is_open(grant_id uuid) RETURNS boolean
                LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public AS $$
                    SELECT EXISTS (SELECT 1 FROM "SupportGrants" g
                                   WHERE g."Id" = grant_id AND g."ClosedAt" IS NULL AND g."EndsAt" > now())
                $$;
                REVOKE ALL ON FUNCTION support.grant_is_open(uuid) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION support.grant_is_open(uuid) TO kiwibi_admin;

                GRANT INSERT ("Hash", "GrantId", "OperatorId", "Operator", "ExpiresAt") ON "SupportTickets" TO kiwibi_admin;
                ALTER TABLE "SupportTickets" ENABLE ROW LEVEL SECURITY;
                CREATE POLICY admin_add ON "SupportTickets" FOR INSERT TO kiwibi_admin
                    WITH CHECK (support.grant_is_open("GrantId") AND "ExpiresAt" <= now() + interval '2 minutes');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP VIEW support."GrantEvents";
                DROP VIEW support."Grants";
                DROP FUNCTION support.grant_is_open(uuid);
                DELETE FROM partman.part_config WHERE parent_table = 'public.SupportGrantEvents';
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Sessions_SupportGrants_GrantId",
                table: "Sessions");

            migrationBuilder.DropTable(
                name: "SupportGrantEvents");

            migrationBuilder.DropTable(
                name: "SupportTickets");

            migrationBuilder.DropTable(
                name: "SupportGrants");

            migrationBuilder.DropIndex(
                name: "IX_Sessions_GrantId",
                table: "Sessions");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_OperatorId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "GrantId",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "OperatorId",
                table: "AspNetUsers");
        }
    }
}
