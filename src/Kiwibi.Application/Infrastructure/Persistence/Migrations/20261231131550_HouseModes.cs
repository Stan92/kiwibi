using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HouseModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Modes",
                table: "AlertRules",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité ModeChange.
            migrationBuilder.Sql("""
                CREATE TABLE "ModeChanges" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "PlaceId" uuid NOT NULL,
                    "From" character varying(20) NOT NULL,
                    "To" character varying(20) NOT NULL,
                    "Origin" character varying(20) NOT NULL,
                    "By" uuid,
                    CONSTRAINT "PK_ModeChanges" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_ModeChanges_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ModeChanges_Places_PlaceId" FOREIGN KEY ("PlaceId")
                        REFERENCES "Places" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateTable(
                name: "PlaceModes",
                columns: table => new
                {
                    PlaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NightFrom = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    NightTo = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Scenes = table.Column<string>(type: "jsonb", nullable: false),
                    ForAssistant = table.Column<bool>(type: "boolean", nullable: false),
                    SettledBy = table.Column<Guid>(type: "uuid", nullable: false),
                    SettledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlaceModes", x => x.PlaceId);
                    table.ForeignKey(
                        name: "FK_PlaceModes_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlaceModes_Places_PlaceId",
                        column: x => x.PlaceId,
                        principalTable: "Places",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ModeChanges_AccountId",
                table: "ModeChanges",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ModeChanges_PlaceId_At",
                table: "ModeChanges",
                columns: new[] { "PlaceId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_PlaceModes_AccountId",
                table: "PlaceModes",
                column: "AccountId");

            // En dernier, pour que chaque mois reçoive les index. pg_partman crée les mois à l'avance et efface
            // les mois plus anciens que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.ModeChanges', p_control := 'At', p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.ModeChanges';""");
            migrationBuilder.DropTable(
                name: "ModeChanges");

            migrationBuilder.DropTable(
                name: "PlaceModes");

            migrationBuilder.DropColumn(
                name: "Modes",
                table: "AlertRules");
        }
    }
}
