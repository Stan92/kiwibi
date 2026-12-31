using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scenarios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Scenarios",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    DeviceId = table.Column<string>(type: "character varying(20)", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Signal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Comparison = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Threshold = table.Column<double>(type: "double precision", nullable: true),
                    Minutes = table.Column<int>(type: "integer", nullable: false),
                    Days = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    From = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    To = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Steps = table.Column<string>(type: "jsonb", nullable: false),
                    ReturnThreshold = table.Column<double>(type: "double precision", nullable: true),
                    ReturnStep = table.Column<string>(type: "jsonb", nullable: true),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Suspended = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    RestartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Fired = table.Column<bool>(type: "boolean", nullable: false),
                    Engaged = table.Column<bool>(type: "boolean", nullable: false),
                    DepartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EventCursor = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Scenarios", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Scenarios_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Scenarios_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité ScenarioRun.
            migrationBuilder.Sql("""
                CREATE TABLE "ScenarioRuns" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "ScenarioId" uuid NOT NULL,
                    "Back" boolean NOT NULL,
                    "Result" character varying(20) NOT NULL,
                    "Steps" jsonb NOT NULL,
                    CONSTRAINT "PK_ScenarioRuns" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_ScenarioRuns_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ScenarioRuns_Scenarios_ScenarioId" FOREIGN KEY ("ScenarioId")
                        REFERENCES "Scenarios" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ScenarioRuns_AccountId",
                table: "ScenarioRuns",
                column: "AccountId",
                filter: "\"Result\" = 'Sent'");

            migrationBuilder.CreateIndex(
                name: "IX_ScenarioRuns_ScenarioId_At",
                table: "ScenarioRuns",
                columns: new[] { "ScenarioId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Scenarios_AccountId",
                table: "Scenarios",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Scenarios_DeviceId",
                table: "Scenarios",
                column: "DeviceId");

            // En dernier : les index déjà posés valent alors pour chaque mois.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.ScenarioRuns', p_control := 'At', p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.ScenarioRuns';""");
            migrationBuilder.DropTable(
                name: "ScenarioRuns");

            migrationBuilder.DropTable(
                name: "Scenarios");
        }
    }
}
