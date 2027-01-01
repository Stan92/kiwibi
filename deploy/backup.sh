#!/bin/bash
# Sauvegarde la base, les clés de chiffrement (Kiwibi et administration), les accès des cartes et le certificat.
# Sans les clés, une base restaurée a perdu ses photos, ses cartes et les clés d'IA : les garder ensemble.
# Avec « --recent MINUTES », rien n'est fait si une sauvegarde réussie est plus jeune : une mise en ligne en suit une autre.
# Le résultat est noté dans la base, où l'administration le lit (page « État du service ») : une date et deux tailles.
# Durée de conservation : KIWIBI_BACKUP_DAYS, de l'environnement ou de .env ; 14 jours sinon.
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
umask 077

keep=${KIWIBI_BACKUP_DAYS:-$(sed -n 's/^KIWIBI_BACKUP_DAYS=//p' .env 2>/dev/null | tail -1 | tr -d "\"'")}
keep=${keep:-14}
[[ $keep =~ ^[0-9]+$ ]] || { echo "KIWIBI_BACKUP_DAYS attend un nombre de jours." >&2; exit 2; }
mkdir -p backups

if [ "${1:-}" = --recent ]; then
  [[ ${2:-} =~ ^[0-9]+$ ]] || { echo "--recent attend un nombre de minutes." >&2; exit 2; }
  recent=$(find backups -mindepth 1 -maxdepth 1 -type d ! -name '*.tmp' -mmin "-$2" | sort | tail -1)
  if [ -n "$recent" ]; then echo "Sauvegarde récente gardée : $recent"; exit 0; fi
fi

# Une ligne par jour. Ne pas pouvoir le noter (base arrêtée, version sans cette table) ne fait pas échouer la sauvegarde.
#   arguments : la colonne de l'heure, puis pour une réussite la taille de cette sauvegarde et celle de toutes, en octets
note() {
  docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -q -U kiwibi -d kiwibi >/dev/null 2>&1 <<SQL || echo "Résultat non noté dans la base." >&2
INSERT INTO "BackupDays" ("Day", "$1", "Bytes", "TotalBytes") VALUES ('$(date +%F)', now(), ${2:-NULL}, ${3:-NULL})
ON CONFLICT ("Day") DO UPDATE SET "$1" = now(), "Bytes" = COALESCE(EXCLUDED."Bytes", "BackupDays"."Bytes"),
  "TotalBytes" = COALESCE(EXCLUDED."TotalBytes", "BackupDays"."TotalBytes");
SQL
}
target=backups/$(date +%Y%m%d-%H%M%S)
trap 'code=$?; rm -rf "$target.tmp"; [ $code -eq 0 ] || note FailedAt' EXIT
mkdir "$target.tmp"

docker compose exec -T postgres pg_dump -U kiwibi -d kiwibi -Fc > "$target.tmp/kiwibi.dump"
# Un conteneur, car ces fichiers appartiennent à d'autres utilisateurs.
project=$(docker compose config --format json | sed -n 's/^  "name": "\(.*\)",$/\1/p')
volumes=(-v "${project}_keys:/from/keys:ro" -v "${project}_mosquitto:/from/mosquitto:ro")
# Les clés de l'administration, si elle est installée : elles chiffrent sa clé d'IA.
if docker volume inspect "${project}_admin-keys" >/dev/null 2>&1; then
  volumes+=(-v "${project}_admin-keys:/from/admin-keys:ro")
fi
docker run --rm --network none "${volumes[@]}" \
  -v "$PWD/docker/mosquitto/certificates:/from/certificates:ro" \
  kiwibi-postgres:18 tar -C /from -cz . > "$target.tmp/files.tar.gz"
mv "$target.tmp" "$target"

find backups -mindepth 1 -maxdepth 1 -type d -mtime "+$keep" -exec rm -rf {} +
note DoneAt "$(du -sb "$target" | cut -f1)" "$(du -sb backups | cut -f1)"
echo "Sauvegarde : $target ($(du -sh "$target" | cut -f1))"
