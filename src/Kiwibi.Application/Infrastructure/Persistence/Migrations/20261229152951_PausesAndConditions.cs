using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PausesAndConditions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Conditions",
                table: "Scenarios",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<Guid>(
                name: "PausedBy",
                table: "Places",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PausedUntil",
                table: "Places",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Conditions",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "PausedBy",
                table: "Places");

            migrationBuilder.DropColumn(
                name: "PausedUntil",
                table: "Places");
        }
    }
}
