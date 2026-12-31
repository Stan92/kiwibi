using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScenarioModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "DeviceId",
                table: "Scenarios",
                type: "character varying(20)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20)");

            migrationBuilder.AddColumn<string>(
                name: "Modes",
                table: "Scenarios",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<Guid>(
                name: "PlaceId",
                table: "Scenarios",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Scenarios_PlaceId",
                table: "Scenarios",
                column: "PlaceId");

            migrationBuilder.AddForeignKey(
                name: "FK_Scenarios_Places_PlaceId",
                table: "Scenarios",
                column: "PlaceId",
                principalTable: "Places",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Scenarios_Places_PlaceId",
                table: "Scenarios");

            migrationBuilder.DropIndex(
                name: "IX_Scenarios_PlaceId",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "Modes",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "PlaceId",
                table: "Scenarios");

            migrationBuilder.AlterColumn<string>(
                name: "DeviceId",
                table: "Scenarios",
                type: "character varying(20)",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldNullable: true);
        }
    }
}
