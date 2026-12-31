using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Webhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Webhooks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Kinds = table.Column<string[]>(type: "text[]", nullable: false),
                    PlaceIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    DeviceIds = table.Column<string[]>(type: "text[]", nullable: false),
                    EventCodes = table.Column<string[]>(type: "text[]", nullable: false),
                    Signals = table.Column<string[]>(type: "text[]", nullable: false),
                    MeasureMinutes = table.Column<int>(type: "integer", nullable: false),
                    Secret = table.Column<byte[]>(type: "bytea", nullable: false),
                    Token = table.Column<byte[]>(type: "bytea", nullable: true),
                    State = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    PausedBecause = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    LastSuccessAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailingSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Webhooks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Webhooks_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Webhooks_AspNetUsers_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WebhookDeliveries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WebhookId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WebhookDeliveries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WebhookDeliveries_Webhooks_WebhookId",
                        column: x => x.WebhookId,
                        principalTable: "Webhooks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes sont celles
            // de l'entité WebhookAttempt.
            migrationBuilder.Sql("""
                CREATE TABLE "WebhookAttempts" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "WebhookId" uuid NOT NULL,
                    "DeliveryId" uuid NOT NULL,
                    "Kind" character varying(30) NOT NULL,
                    "Number" integer NOT NULL,
                    "Status" integer,
                    "Error" character varying(300),
                    "DurationMs" integer NOT NULL,
                    "Result" character varying(10) NOT NULL,
                    "Body" text NOT NULL,
                    CONSTRAINT "PK_WebhookAttempts" PRIMARY KEY ("Id", "At")
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_WebhookAttempts_WebhookId_At",
                table: "WebhookAttempts",
                columns: new[] { "WebhookId", "At" });

            // En dernier, pour que chaque jour reçoive l'index. pg_partman crée les jours à l'avance et efface ceux plus
            // anciens que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(
                    p_parent_table := 'public.WebhookAttempts', p_control := 'At',
                    p_interval := '1 day', p_premake := 4);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_WebhookDeliveries_DueAt",
                table: "WebhookDeliveries",
                column: "DueAt");

            migrationBuilder.CreateIndex(
                name: "IX_WebhookDeliveries_WebhookId",
                table: "WebhookDeliveries",
                column: "WebhookId");

            migrationBuilder.CreateIndex(
                name: "IX_Webhooks_AccountId",
                table: "Webhooks",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Webhooks_CreatedBy",
                table: "Webhooks",
                column: "CreatedBy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.WebhookAttempts';""");
            migrationBuilder.DropTable(
                name: "WebhookAttempts");

            migrationBuilder.DropTable(
                name: "WebhookDeliveries");

            migrationBuilder.DropTable(
                name: "Webhooks");
        }
    }
}
