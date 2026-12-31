#!/bin/bash
# Sauvegarde la base, les clés de chiffrement (Kiwibi et administration), les accès des cartes et le certificat.
# Sans les clés, une base restaurée a perdu ses photos, ses cartes et les clés d'IA : les garder ensemble.
# Durée de conservation : KIWIBI_BACKUP_DAYS, de l'environnement ou de .env ; 14 jours sinon.
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
umask 077

keep=${KIWIBI_BACKUP_DAYS:-$(sed -n 's/^KIWIBI_BACKUP_DAYS=//p' .env 2>/dev/null | tail -1 | tr -d "\"'")}
keep=${keep:-14}
[[ $keep =~ ^[0-9]+$ ]] || { echo "KIWIBI_BACKUP_DAYS attend un nombre de jours." >&2; exit 2; }
mkdir -p backups
target=backups/$(date +%Y%m%d-%H%M%S)
trap 'rm -rf "$target.tmp"' EXIT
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
echo "Sauvegarde : $target ($(du -sh "$target" | cut -f1))"
