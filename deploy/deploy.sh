#!/bin/bash
# Met Kiwibi, son administration, son bac à sable ou la porte des capteurs à jour. Lancé par GitHub Actions, dont la clé SSH ne peut rien faire d'autre.
#   arguments : [kiwibi|admin|sandbox|intake] commit, en arguments ou dans la commande SSH ; sans le premier, Kiwibi
#   entrée    : un jeton qui permet de lire l'image, sur une ligne ; vide si l'image est déjà là
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"

read -r -a words <<<"${*:-${SSH_ORIGINAL_COMMAND:-}}"
[ ${#words[@]} -eq 1 ] && words=(kiwibi "${words[0]}")
target=${words[0]:-}; version=${words[1]:-}
case $target in
  kiwibi) prefix=KIWIBI; service=kiwibi ;;
  admin) prefix=KIWIBI_ADMIN; service=admin ;;
  sandbox) prefix=KIWIBI_SANDBOX; service=sandbox ;;
  intake) prefix=KIWIBI_INTAKE; service=intake ;;
  *) echo "Cible attendue : kiwibi, admin, sandbox ou intake." >&2; exit 2 ;;
esac
[[ $version =~ ^[0-9a-f]{40}$ ]] || { echo "Version attendue : les 40 caractères d'un commit." >&2; exit 2; }
exec 9>.deploy.lock
flock -w 600 9 || { echo "Une autre mise à jour est en cours." >&2; exit 1; }

setting() { sed -n "s/^$1=//p" .env; }
image=$(setting ${prefix}_IMAGE)
[ -n "$image" ] || { echo "${prefix}_IMAGE manque dans .env." >&2; exit 2; }
previous=$(setting ${prefix}_VERSION)
use() { sed -i "s/^${prefix}_VERSION=.*/${prefix}_VERSION=$1/" .env; }
# Mettre à jour l'un ne redémarre pas les autres. Kiwibi part avec tout ce dont il a besoin ; l'administration
# (profil « admin »), le bac à sable (« sandbox ») et la porte des capteurs (« intake ») seuls, Kiwibi devant déjà tourner.
up() {
  if [ "$service" = kiwibi ]; then
    docker compose up -d --wait --wait-timeout 300 $(docker compose config --services | grep -vxE 'admin|sandbox|intake')
  else
    docker compose --profile "$service" up -d --wait --wait-timeout 300 --no-deps "$service"
  fi
}

# Le proxy en conteneur (COMPOSE_PROFILES=proxy) n'est fait que pour un serveur sans autre serveur web : s'il ne tourne
# pas encore et que les ports 80 ou 443 sont pris (nginx, Apache…), rien n'est changé.
if [ "$service" = kiwibi ] && docker compose config --services | grep -qx proxy \
  && [ -z "$(docker compose ps --status running -q proxy 2>/dev/null)" ] \
  && ss -Hltn '( sport = :80 or sport = :443 )' | grep -q .; then
  echo "Les ports 80 ou 443 sont déjà pris sur ce serveur : le proxy en conteneur n'y a pas sa place." >&2
  echo "Retirer « proxy » de COMPOSE_PROFILES dans .env, ou libérer ces ports (voir README.md)." >&2
  exit 2
fi

IFS= read -r -t 10 token || true
if [ -n "${token:-}" ]; then
  # Le jeton n'est gardé nulle part : il est dans un dossier effacé à la fin.
  DOCKER_CONFIG=$(mktemp -d); export DOCKER_CONFIG
  trap 'rm -rf "$DOCKER_CONFIG"' EXIT
  docker login "${image%%/*}" -u kiwibi --password-stdin <<<"$token" >/dev/null 2>&1
  docker pull -q "$image:$version"
  rm -rf "$DOCKER_CONFIG"; unset DOCKER_CONFIG; trap - EXIT
fi

# La nouvelle version peut modifier la base : on garde celle d'avant.
if [ -n "$(docker compose ps --status running -q postgres 2>/dev/null)" ]; then ./backup.sh --recent 15; fi

use "$version"
if up; then
  echo "$target $version est en ligne."
  docker image ls "$image" --format '{{.Repository}}:{{.Tag}}' | grep -vE ":($version|$previous)$" | xargs -r docker image rm >/dev/null 2>&1 || true
else
  docker compose logs --tail 40 "$service" >&2 || true
  if docker image inspect "$image:$previous" >/dev/null 2>&1; then
    echo "Échec : retour à $previous." >&2
    use "$previous"
    up
  fi
  exit 1
fi
