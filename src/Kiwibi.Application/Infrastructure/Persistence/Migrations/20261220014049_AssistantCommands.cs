using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistantCommands : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Rule",
                table: "AiProposals",
                type: "jsonb",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "jsonb");

            migrationBuilder.AddColumn<string>(
                name: "Command",
                table: "AiProposals",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CommandId",
                table: "AiProposals",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Command",
                table: "AiProposals");

            migrationBuilder.DropColumn(
                name: "CommandId",
                table: "AiProposals");

            migrationBuilder.AlterColumn<string>(
                name: "Rule",
                table: "AiProposals",
                type: "jsonb",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldNullable: true);
        }
    }
}
