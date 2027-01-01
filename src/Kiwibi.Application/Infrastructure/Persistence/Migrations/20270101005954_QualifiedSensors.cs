using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class QualifiedSensors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "QualifiedAt",
                table: "Sensors",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "QualifiedCount",
                table: "Sensors",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "ReadCount",
                table: "Sensors",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "Rule",
                table: "Sensors",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SilentMinutes",
                table: "Sensors",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UsualMinutes",
                table: "Sensors",
                type: "integer",
                nullable: false,
                defaultValue: 1440);

            migrationBuilder.AddColumn<long>(
                name: "Number",
                table: "SensorMessages",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "Bought",
                table: "Devices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Un capteur du commerce n'a pas de clé, et n'est pas « délié » pour autant. À la corbeille, il n'entre plus par la porte.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW support."Devices" AS
                SELECT d."Id", d."AccountId", d."PlaceId", d."Contract" ->> 'model' AS "Model", d."Contract" ->> 'maker' AS "Maker",
                    COALESCE(d."Contract" ->> 'category', d."Category") AS "Category", d."Version", d."Sdk",
                    d."Online", (d."ProtectedSecret" IS NOT NULL OR d."Bought") AS "Linked", d."CreatedAt", d."FirstSeenAt", d."LastSeenAt",
                    d."Hardware", d."Sensors"
                FROM "Devices" d
                WHERE d."DeletedAt" IS NULL;

                CREATE OR REPLACE VIEW support."OfflineFacts" AS
                SELECT d."Id", d."AccountId", (d."ProtectedSecret" IS NOT NULL OR d."Bought") AS "Linked", d."LastSeenAt",
                    COALESCE(r."Refused", 0)::int AS "Refused", r."LastRefusedAt",
                    (SELECT max(c."CreatedAt") FROM "Commands" c
                     WHERE c."DeviceId" = d."Id" AND c."Type" = 'shutdown' AND c."CreatedAt" >= d."LastSeenAt" - interval '10 minutes') AS "TurnedOffAt",
                    (SELECT max(c."CreatedAt") FROM "Commands" c
                     WHERE c."DeviceId" = d."Id" AND c."Type" = 'reboot' AND c."CreatedAt" >= d."LastSeenAt" - interval '10 minutes') AS "RestartAskedAt",
                    (SELECT l."Value" FROM "LatestValues" l WHERE l."DeviceId" = d."Id" AND l."Metric" = 'battery') AS "Battery",
                    (SELECT e."Data" ->> 'reason' FROM "Events" e
                     WHERE e."DeviceId" = d."Id" AND e."Type" = 'Reported' AND e."Signal" = 'restarted'
                       AND e."At" >= d."LastSeenAt" - interval '24 hours'
                     ORDER BY e."At" DESC LIMIT 1) AS "LastRestartReason",
                    d."WifiSignal" AS "Wifi",
                    d."LastErrorCode", d."LastErrorCount", d."LastErrorAt"
                FROM "Devices" d
                LEFT JOIN LATERAL (
                    SELECT sum(x."Count") AS "Refused", max(x."LastAt") AS "LastRefusedAt" FROM "ConnectionRefusals" x
                    WHERE x."DeviceId" = d."Id" AND x."LastAt" > COALESCE(d."LastSeenAt", d."CreatedAt")
                ) r ON true
                WHERE NOT d."Online";

                CREATE OR REPLACE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);
                """);

            // Chaque message reçoit son rang. Un capteur qualifié a plus de place par jour (20 000 messages, 40 Mo) : ses messages
            // sont lus aussitôt, et Kiwibi ne garde ensuite que les derniers.
            migrationBuilder.Sql("""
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // D'abord ce qui se sert des colonnes qui partent.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW support."Devices" AS
                SELECT d."Id", d."AccountId", d."PlaceId", d."Contract" ->> 'model' AS "Model", d."Contract" ->> 'maker' AS "Maker",
                    COALESCE(d."Contract" ->> 'category', d."Category") AS "Category", d."Version", d."Sdk",
                    d."Online", d."ProtectedSecret" IS NOT NULL AS "Linked", d."CreatedAt", d."FirstSeenAt", d."LastSeenAt",
                    d."Hardware", d."Sensors"
                FROM "Devices" d
                WHERE d."DeletedAt" IS NULL;

                CREATE OR REPLACE VIEW support."OfflineFacts" AS
                SELECT d."Id", d."AccountId", d."ProtectedSecret" IS NOT NULL AS "Linked", d."LastSeenAt",
                    COALESCE(r."Refused", 0)::int AS "Refused", r."LastRefusedAt",
                    (SELECT max(c."CreatedAt") FROM "Commands" c
                     WHERE c."DeviceId" = d."Id" AND c."Type" = 'shutdown' AND c."CreatedAt" >= d."LastSeenAt" - interval '10 minutes') AS "TurnedOffAt",
                    (SELECT max(c."CreatedAt") FROM "Commands" c
                     WHERE c."DeviceId" = d."Id" AND c."Type" = 'reboot' AND c."CreatedAt" >= d."LastSeenAt" - interval '10 minutes') AS "RestartAskedAt",
                    (SELECT l."Value" FROM "LatestValues" l WHERE l."DeviceId" = d."Id" AND l."Metric" = 'battery') AS "Battery",
                    (SELECT e."Data" ->> 'reason' FROM "Events" e
                     WHERE e."DeviceId" = d."Id" AND e."Type" = 'Reported' AND e."Signal" = 'restarted'
                       AND e."At" >= d."LastSeenAt" - interval '24 hours'
                     ORDER BY e."At" DESC LIMIT 1) AS "LastRestartReason",
                    d."WifiSignal" AS "Wifi",
                    d."LastErrorCode", d."LastErrorCount", d."LastErrorAt"
                FROM "Devices" d
                LEFT JOIN LATERAL (
                    SELECT sum(x."Count") AS "Refused", max(x."LastAt") AS "LastRefusedAt" FROM "ConnectionRefusals" x
                    WHERE x."DeviceId" = d."Id" AND x."LastAt" > COALESCE(d."LastSeenAt", d."CreatedAt")
                ) r ON true
                WHERE NOT d."Online";

                CREATE OR REPLACE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL;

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
                    IF found_sensor."KeptCount" <= 1440 AND found_sensor."KeptBytes" <= 2097152 THEN
                        INSERT INTO public."SensorMessages" ("Id", "At", "AccountId", "SensorId", "Topic", "Client", "Payload", "Pasted")
                        VALUES (gen_random_uuid(), received, found_sensor."AccountId", sensor, left(topic, 500), left(client, 200), payload, false);
                    ELSE
                        UPDATE public."Sensors" s SET "SkippedAt" = received WHERE s."Id" = sensor;
                    END IF;
                    PERFORM pg_notify('kiwibi_sensor_messages', found_sensor."AccountId" || '/' || found_sensor."PlaceId" || '/' || sensor);
                    RETURN true;
                END
                $$;
                """);

            migrationBuilder.DropColumn(
                name: "QualifiedAt",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "QualifiedCount",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "ReadCount",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "Rule",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "SilentMinutes",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "UsualMinutes",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "SensorMessages");

            migrationBuilder.DropColumn(
                name: "Bought",
                table: "Devices");
        }
    }
}
