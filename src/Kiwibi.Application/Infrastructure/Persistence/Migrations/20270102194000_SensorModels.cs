using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SensorModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Announced",
                table: "Sensors",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "AutoModels",
                table: "Sensors",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AutoToldAt",
                table: "Sensors",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AutoUntold",
                table: "Sensors",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // La même que celle d'avant, avec le modèle que le serveur donne au capteur. Celle d'avant reste : la porte de la version
            // précédente s'en sert encore pendant une mise à jour.
            migrationBuilder.Sql("""
                CREATE FUNCTION intake.keep(sensor text, received timestamptz, client text, topic text, payload bytea,
                    measured timestamptz, send_number text, serial text, given_name text, model text)
                RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    became text := intake.keep(sensor, received, client, topic, payload, measured, send_number, serial, given_name);
                BEGIN
                    IF model IS NOT NULL AND became <> 'gone' THEN
                        UPDATE public."Sensors" s SET "Announced" = left(model, 60)
                            WHERE s."SourceId" = sensor AND s."Serial" = serial AND s."Announced" IS DISTINCT FROM left(model, 60);
                    END IF;
                    RETURN became;
                END $$;
                REVOKE ALL ON FUNCTION intake.keep(text, timestamptz, text, text, bytea, timestamptz, text, text, text, text) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION intake.keep(text, timestamptz, text, text, bytea, timestamptz, text, text, text, text) TO kiwibi_intake;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION intake.keep(text, timestamptz, text, text, bytea, timestamptz, text, text, text, text);");

            migrationBuilder.DropColumn(
                name: "Announced",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "AutoModels",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "AutoToldAt",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "AutoUntold",
                table: "Sensors");
        }
    }
}
