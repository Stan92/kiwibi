using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WaitingScenarios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ScenarioRuns_AccountId",
                table: "ScenarioRuns");

            migrationBuilder.AddColumn<string>(
                name: "HeldBy",
                table: "Scenarios",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Count",
                table: "ScenarioRuns",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastAt",
                table: "ScenarioRuns",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextAt",
                table: "ScenarioRuns",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Rest",
                table: "ScenarioRuns",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Why",
                table: "ScenarioRuns",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScenarioRuns_AccountId",
                table: "ScenarioRuns",
                column: "AccountId",
                filter: "\"Result\" IN ('Sent', 'Waiting')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ScenarioRuns_AccountId",
                table: "ScenarioRuns");

            migrationBuilder.DropColumn(
                name: "HeldBy",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "Count",
                table: "ScenarioRuns");

            migrationBuilder.DropColumn(
                name: "LastAt",
                table: "ScenarioRuns");

            migrationBuilder.DropColumn(
                name: "NextAt",
                table: "ScenarioRuns");

            migrationBuilder.DropColumn(
                name: "Rest",
                table: "ScenarioRuns");

            migrationBuilder.DropColumn(
                name: "Why",
                table: "ScenarioRuns");

            migrationBuilder.CreateIndex(
                name: "IX_ScenarioRuns_AccountId",
                table: "ScenarioRuns",
                column: "AccountId",
                filter: "\"Result\" = 'Sent'");
        }
    }
}
