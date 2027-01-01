using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Zigbee2Mqtt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Home",
                table: "Sensors",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "HomeTopic",
                table: "Sensors",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HomeOrders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    HomeId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Topic = table.Column<string>(type: "text", nullable: false),
                    Payload = table.Column<string>(type: "text", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HomeOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HomeOrders_Sensors_HomeId",
                        column: x => x.HomeId,
                        principalTable: "Sensors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ZigbeeThings",
                columns: table => new
                {
                    HomeId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Ieee = table.Column<string>(type: "character varying(18)", maxLength: 18, nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Said = table.Column<string>(type: "jsonb", nullable: false),
                    Rule = table.Column<string>(type: "jsonb", nullable: true),
                    DeviceId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Gone = table.Column<bool>(type: "boolean", nullable: false),
                    Available = table.Column<bool>(type: "boolean", nullable: true),
                    Last = table.Column<byte[]>(type: "bytea", nullable: true),
                    LastAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ListedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ZigbeeThings", x => new { x.HomeId, x.Ieee });
                    table.ForeignKey(
                        name: "FK_ZigbeeThings_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ZigbeeThings_Sensors_HomeId",
                        column: x => x.HomeId,
                        principalTable: "Sensors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HomeOrders_HomeId",
                table: "HomeOrders",
                column: "HomeId");

            migrationBuilder.CreateIndex(
                name: "IX_ZigbeeThings_DeviceId",
                table: "ZigbeeThings",
                column: "DeviceId",
                unique: true);

            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash", s."Home"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);

                CREATE OR REPLACE FUNCTION intake.keep_message(sensor text, received timestamptz, client text, topic text, payload bytea)
                RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    today date := (received AT TIME ZONE 'UTC')::date;
                    found_sensor public."Sensors";
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = sensor) THEN
                        RETURN false;
                    END IF;
                    UPDATE public."Sensors" s SET
                        "LastMessageAt" = received, "MessageCount" = s."MessageCount" + 1, "KeptDay" = today,
                        "KeptCount" = CASE WHEN s."KeptDay" = today THEN s."KeptCount" ELSE 0 END + 1,
                        "KeptBytes" = CASE WHEN s."KeptDay" = today THEN least(s."KeptBytes", 1000000000) ELSE 0 END + octet_length(payload)
                    WHERE s."Id" = sensor RETURNING * INTO found_sensor;
                    IF NOT FOUND THEN
                        RETURN false;
                    END IF;
                    IF found_sensor."KeptCount" <= (CASE WHEN found_sensor."Home" THEN 500000 WHEN found_sensor."QualifiedAt" IS NULL THEN 1440 ELSE 20000 END)
                        AND found_sensor."KeptBytes" <= (CASE WHEN found_sensor."Home" THEN 419430400 WHEN found_sensor."QualifiedAt" IS NULL THEN 2097152 ELSE 41943040 END) THEN
                        INSERT INTO public."SensorMessages" ("Id", "At", "AccountId", "SensorId", "Topic", "Client", "Payload", "Pasted", "Number")
                        VALUES (gen_random_uuid(), received, found_sensor."AccountId", sensor, left(topic, 500), left(client, 200), payload, false, found_sensor."MessageCount");
                    ELSE
                        UPDATE public."Sensors" s SET "SkippedAt" = received WHERE s."Id" = sensor;
                    END IF;
                    PERFORM pg_notify('kiwibi_sensor_messages', found_sensor."AccountId" || '/' || found_sensor."PlaceId" || '/' || sensor);
                    RETURN true;
                END
                $$;

                -- La porte prend les commandes d'une maison et les efface : une commande ne part qu'une fois.
                CREATE FUNCTION intake.take_orders(home text)
                RETURNS TABLE (topic text, payload text) LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = home AND a."Home") THEN
                        RETURN;
                    END IF;
                    RETURN QUERY WITH taken AS (
                        DELETE FROM public."HomeOrders" o WHERE o."HomeId" = home RETURNING o."Id", o."Topic", o."Payload", o."ExpiresAt")
                    SELECT t."Topic", t."Payload" FROM taken t WHERE t."ExpiresAt" > now() ORDER BY t."Id";
                END
                $$;
                REVOKE ALL ON FUNCTION intake.take_orders(text) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION intake.take_orders(text) TO kiwibi_intake;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Une colonne ne se retire pas d'une vue : elle est refaite, et ce qui s'en sert garde son nom.
            migrationBuilder.Sql("""
                DROP FUNCTION intake.take_orders(text);
                DROP VIEW intake."SensorAccess";
                CREATE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);
                GRANT SELECT ON intake."SensorAccess" TO kiwibi_intake;

                CREATE OR REPLACE FUNCTION intake.keep_message(sensor text, received timestamptz, client text, topic text, payload bytea)
                RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    today date := (received AT TIME ZONE 'UTC')::date;
                    found_sensor public."Sensors";
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = sensor) THEN
                        RETURN false;
                    END IF;
                    UPDATE public."Sensors" s SET
                        "LastMessageAt" = received, "MessageCount" = s."MessageCount" + 1, "KeptDay" = today,
                        "KeptCount" = CASE WHEN s."KeptDay" = today THEN s."KeptCount" ELSE 0 END + 1,
                        "KeptBytes" = CASE WHEN s."KeptDay" = today THEN least(s."KeptBytes", 1000000000) ELSE 0 END + octet_length(payload)
                    WHERE s."Id" = sensor RETURNING * INTO found_sensor;
                    IF NOT FOUND THEN
                        RETURN false;
                    END IF;
                    IF found_sensor."KeptCount" <= (CASE WHEN found_sensor."QualifiedAt" IS NULL THEN 1440 ELSE 20000 END)
                        AND found_sensor."KeptBytes" <= (CASE WHEN found_sensor."QualifiedAt" IS NULL THEN 2097152 ELSE 41943040 END) THEN
                        INSERT INTO public."SensorMessages" ("Id", "At", "AccountId", "SensorId", "Topic", "Client", "Payload", "Pasted", "Number")
                        VALUES (gen_random_uuid(), received, found_sensor."AccountId", sensor, left(topic, 500), left(client, 200), payload, false, found_sensor."MessageCount");
                    ELSE
                        UPDATE public."Sensors" s SET "SkippedAt" = received WHERE s."Id" = sensor;
                    END IF;
                    PERFORM pg_notify('kiwibi_sensor_messages', found_sensor."AccountId" || '/' || found_sensor."PlaceId" || '/' || sensor);
                    RETURN true;
                END
                $$;
                """);

            migrationBuilder.DropTable(
                name: "HomeOrders");

            migrationBuilder.DropTable(
                name: "ZigbeeThings");

            migrationBuilder.DropColumn(
                name: "Home",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "HomeTopic",
                table: "Sensors");
        }
    }
}
