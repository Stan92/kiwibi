using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// L'accès de l'administration (Kiwibi.Admin). Elle se connecte avec son propre rôle, qui ne peut rien lire des
    /// tables des clients : seulement ce que des vues et des fonctions lui ouvrent, ajoutées au fil des étapes. Elle a
    /// son propre schéma, « admin », où elle crée elle-même ses tables (exploitants, sessions).
    /// </summary>
    public partial class AdminAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Le rôle est commun à toutes les bases du serveur PostgreSQL : il peut déjà exister, ou être créé au même
            // moment pour une autre base (les essais en préparent plusieurs à la fois). Sans mot de passe, il ne peut
            // pas se connecter : Kiwibi.Cloud lui en donne un au démarrage (Kiwibi:AdminDatabasePassword).
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    CREATE ROLE kiwibi_admin NOLOGIN;
                EXCEPTION WHEN duplicate_object OR unique_violation THEN
                    NULL;
                END
                $$;
                CREATE SCHEMA admin AUTHORIZATION kiwibi_admin;
                """);

            // Le journal des exploitants. Écrit à la main : EF Core ne sait pas créer une table découpée par mois.
            // L'administration peut seulement y ajouter et y lire : ni modifier ni effacer.
            migrationBuilder.Sql("""
                CREATE TABLE "OperatorActions" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "OperatorId" uuid,
                    "Operator" character varying(256) NOT NULL,
                    "Kind" character varying(40) NOT NULL,
                    "Target" character varying(200),
                    "Detail" character varying(2000),
                    "Address" character varying(45),
                    CONSTRAINT "PK_OperatorActions" PRIMARY KEY ("Id", "At")
                ) PARTITION BY RANGE ("At");
                CREATE INDEX "IX_OperatorActions_At" ON "OperatorActions" ("At");
                GRANT SELECT, INSERT ON "OperatorActions" TO kiwibi_admin;
                SELECT partman.create_parent(
                    p_parent_table := 'public.OperatorActions', p_control := 'At',
                    p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM partman.part_config WHERE parent_table = 'public.OperatorActions';
                DROP TABLE "OperatorActions";
                DROP SCHEMA admin CASCADE;
                """);
        }
    }
}
