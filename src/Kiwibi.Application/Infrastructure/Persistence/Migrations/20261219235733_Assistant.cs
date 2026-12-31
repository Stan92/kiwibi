using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Assistant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RefusedAt",
                table: "AiKeys",
                type: "timestamp with time zone",
                nullable: true);

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité AiCall.
            migrationBuilder.Sql("""
                CREATE TABLE "AiCalls" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "UserId" uuid,
                    "Need" character varying(20) NOT NULL,
                    "Provider" character varying(20) NOT NULL,
                    "Model" character varying(100) NOT NULL,
                    "InputTokens" bigint NOT NULL,
                    "OutputTokens" bigint NOT NULL,
                    "DurationMs" integer NOT NULL,
                    "Outcome" character varying(20) NOT NULL,
                    CONSTRAINT "PK_AiCalls" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_AiCalls_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_AiCalls_AspNetUsers_UserId" FOREIGN KEY ("UserId")
                        REFERENCES "AspNetUsers" ("Id") ON DELETE SET NULL
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateTable(
                name: "AiConversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiConversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiConversations_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AiConversations_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // De même pour l'entité AiMessage.
            migrationBuilder.Sql("""
                CREATE TABLE "AiMessages" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "ConversationId" uuid NOT NULL,
                    "Text" text NOT NULL,
                    "Provider" character varying(20),
                    "Sources" jsonb NOT NULL,
                    CONSTRAINT "PK_AiMessages" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_AiMessages_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_AiMessages_AiConversations_ConversationId" FOREIGN KEY ("ConversationId")
                        REFERENCES "AiConversations" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_AiCalls_AccountId_At",
                table: "AiCalls",
                columns: new[] { "AccountId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_AiCalls_UserId",
                table: "AiCalls",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AiConversations_AccountId",
                table: "AiConversations",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AiConversations_UserId_LastAt",
                table: "AiConversations",
                columns: new[] { "UserId", "LastAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiMessages_AccountId",
                table: "AiMessages",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AiMessages_ConversationId_At",
                table: "AiMessages",
                columns: new[] { "ConversationId", "At" });

            // En dernier, pour que chaque mois reçoive les index. pg_partman crée les mois à l'avance et efface
            // les mois plus anciens que la durée de conservation, réglée au démarrage.
            foreach (var table in new[] { "AiCalls", "AiMessages" })
                migrationBuilder.Sql($"""
                    SELECT partman.create_parent(
                        p_parent_table := 'public.{table}', p_control := 'At',
                        p_interval := '1 month', p_premake := 4);
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table IN ('public.AiCalls', 'public.AiMessages');""");
            migrationBuilder.DropTable(
                name: "AiCalls");

            migrationBuilder.DropTable(
                name: "AiMessages");

            migrationBuilder.DropTable(
                name: "AiConversations");

            migrationBuilder.DropColumn(
                name: "RefusedAt",
                table: "AiKeys");
        }
    }
}
