using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// L'accès du bac à sable (Kiwibi.Sandbox), comme celui de l'administration : son propre rôle, qui ne peut rien lire
    /// des tables des clients, et son propre schéma, « sandbox », où il crée ses tables. Il ne fait rien d'autre dans la
    /// base que garder ses espaces et écouter le canal « kiwibi_sandbox » ; le reste passe par l'adresse interne de Kiwibi.
    /// </summary>
    public partial class SandboxAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Commun à toutes les bases du serveur : il peut déjà exister. Sans mot de passe, il ne peut pas se connecter :
            // Kiwibi.Cloud lui en donne un au démarrage (Kiwibi:SandboxDatabasePassword).
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    CREATE ROLE kiwibi_sandbox NOLOGIN;
                EXCEPTION WHEN duplicate_object OR unique_violation THEN
                    NULL;
                END
                $$;
                CREATE SCHEMA sandbox AUTHORIZATION kiwibi_sandbox;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SCHEMA sandbox CASCADE;");
        }
    }
}
