using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HelpThreads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Text",
                table: "SupportRequests",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ThreadId",
                table: "SupportRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HelpThreads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Subject = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    DeviceId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Context = table.Column<string>(type: "jsonb", nullable: false),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HelpThreads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HelpThreads_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HelpThreads_AspNetUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HelpThreads_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "HelpMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ThreadId = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FromSupport = table.Column<bool>(type: "boolean", nullable: false),
                    AuthorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Image = table.Column<byte[]>(type: "bytea", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HelpMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HelpMessages_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HelpMessages_HelpThreads_ThreadId",
                        column: x => x.ThreadId,
                        principalTable: "HelpThreads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HelpMessages_AccountId",
                table: "HelpMessages",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_HelpMessages_ThreadId_At",
                table: "HelpMessages",
                columns: new[] { "ThreadId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_HelpThreads_AccountId_AuthorId_LastAt",
                table: "HelpThreads",
                columns: new[] { "AccountId", "AuthorId", "LastAt" });

            migrationBuilder.CreateIndex(
                name: "IX_HelpThreads_AuthorId",
                table: "HelpThreads",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_HelpThreads_DeviceId",
                table: "HelpThreads",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_HelpThreads_State_LastAt",
                table: "HelpThreads",
                columns: new[] { "State", "LastAt" });

            // L'administration lit les demandes et leurs messages, la capture d'écran à part (elle ne la charge qu'à
            // l'ouverture). Elle y répond par une demande à Kiwibi : la réponse et la demande d'aide visée.
            migrationBuilder.Sql("""
                CREATE VIEW support."HelpThreads" AS
                SELECT t."Id", t."AccountId", t."AuthorName", t."Subject", t."DeviceId", t."Context", t."State",
                       t."CreatedAt", t."LastAt", t."ClosedAt"
                FROM "HelpThreads" t;

                CREATE VIEW support."HelpMessages" AS
                SELECT m."Id", m."AccountId", m."ThreadId", m."At", m."FromSupport", m."AuthorName", m."Text",
                       m."Image" IS NOT NULL AS "HasImage"
                FROM "HelpMessages" m;

                CREATE VIEW support."HelpImages" AS
                SELECT m."Id", m."Image" FROM "HelpMessages" m WHERE m."Image" IS NOT NULL;

                GRANT SELECT ON support."HelpThreads", support."HelpMessages", support."HelpImages" TO kiwibi_admin;
                GRANT INSERT ("ThreadId", "Text") ON "SupportRequests" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                REVOKE INSERT ("ThreadId", "Text") ON "SupportRequests" FROM kiwibi_admin;
                DROP VIEW support."HelpImages";
                DROP VIEW support."HelpMessages";
                DROP VIEW support."HelpThreads";
                """);

            migrationBuilder.DropTable(
                name: "HelpMessages");

            migrationBuilder.DropTable(
                name: "HelpThreads");

            migrationBuilder.DropColumn(
                name: "Text",
                table: "SupportRequests");

            migrationBuilder.DropColumn(
                name: "ThreadId",
                table: "SupportRequests");
        }
    }
}
