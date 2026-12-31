using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Les conversations des exploitants avec l'assistant de l'administration. Seul leur auteur les lit ; les messages
    /// sont découpés par mois et gardés un an, comme ceux des clients.
    /// </summary>
    public partial class OperatorConversations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Sans clé étrangère vers les exploitants, créés plus tard par l'administration dans son schéma : elle
            // efface elle-même les conversations d'un exploitant retiré.
            migrationBuilder.Sql("""
                CREATE TABLE "OperatorAiConversations" (
                    "Id" uuid NOT NULL,
                    "OperatorId" uuid NOT NULL,
                    "Title" character varying(80) NOT NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "LastAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_OperatorAiConversations" PRIMARY KEY ("Id")
                );
                CREATE INDEX "IX_OperatorAiConversations_OperatorId_LastAt" ON "OperatorAiConversations" ("OperatorId", "LastAt");
                GRANT SELECT, INSERT, UPDATE, DELETE ON "OperatorAiConversations" TO kiwibi_admin;

                CREATE TABLE "OperatorAiMessages" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "ConversationId" uuid NOT NULL,
                    "Text" text NOT NULL,
                    "Provider" character varying(20),
                    CONSTRAINT "PK_OperatorAiMessages" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_OperatorAiMessages_OperatorAiConversations_ConversationId" FOREIGN KEY ("ConversationId")
                        REFERENCES "OperatorAiConversations" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                CREATE INDEX "IX_OperatorAiMessages_ConversationId_At" ON "OperatorAiMessages" ("ConversationId", "At");
                GRANT SELECT, INSERT ON "OperatorAiMessages" TO kiwibi_admin;
                SELECT partman.create_parent(
                    p_parent_table := 'public.OperatorAiMessages', p_control := 'At',
                    p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM partman.part_config WHERE parent_table = 'public.OperatorAiMessages';
                DROP TABLE "OperatorAiMessages";
                DROP TABLE "OperatorAiConversations";
                """);
        }
    }
}
