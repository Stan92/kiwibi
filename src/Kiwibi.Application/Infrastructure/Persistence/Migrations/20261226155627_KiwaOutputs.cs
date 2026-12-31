using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <summary>Les fichiers Excel et les e-mails remis par Kiwa sous ses réponses, dans Kiwibi et dans l'administration.</summary>
    public partial class KiwaOutputs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AiOutputs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    File = table.Column<byte[]>(type: "bytea", nullable: true),
                    Rows = table.Column<int>(type: "integer", nullable: false),
                    SentTo = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Sent = table.Column<bool>(type: "boolean", nullable: false),
                    Attached = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiOutputs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiOutputs_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AiOutputs_AiConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "AiConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiOutputs_AccountId",
                table: "AiOutputs",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AiOutputs_ConversationId_CreatedAt",
                table: "AiOutputs",
                columns: new[] { "ConversationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiOutputs_CreatedAt",
                table: "AiOutputs",
                column: "CreatedAt",
                filter: "\"File\" IS NOT NULL");

            // Les mêmes, pour Kiwa dans l'administration : la table est créée ici, comme ses conversations.
            // L'administration écrit et lit ; Kiwibi efface les fichiers d'un jour (Cleaner).
            migrationBuilder.Sql("""
                CREATE TABLE "OperatorAiOutputs" (
                    "Id" uuid NOT NULL,
                    "ConversationId" uuid NOT NULL,
                    "MessageId" uuid NOT NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "Kind" character varying(10) NOT NULL,
                    "Name" character varying(160) NOT NULL,
                    "File" bytea,
                    "Rows" integer NOT NULL,
                    "SentTo" character varying(256),
                    "Sent" boolean NOT NULL,
                    "Attached" boolean NOT NULL,
                    CONSTRAINT "PK_OperatorAiOutputs" PRIMARY KEY ("Id"),
                    CONSTRAINT "FK_OperatorAiOutputs_OperatorAiConversations_ConversationId" FOREIGN KEY ("ConversationId")
                        REFERENCES "OperatorAiConversations" ("Id") ON DELETE CASCADE
                );
                CREATE INDEX "IX_OperatorAiOutputs_ConversationId_CreatedAt" ON "OperatorAiOutputs" ("ConversationId", "CreatedAt");
                CREATE INDEX "IX_OperatorAiOutputs_CreatedAt" ON "OperatorAiOutputs" ("CreatedAt") WHERE "File" IS NOT NULL;
                GRANT SELECT, INSERT ON "OperatorAiOutputs" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TABLE "OperatorAiOutputs";""");

            migrationBuilder.DropTable(
                name: "AiOutputs");
        }
    }
}
