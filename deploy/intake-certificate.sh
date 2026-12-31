#!/bin/bash
# Donne à la porte des capteurs une copie de son certificat public. À lancer par certbot après chaque renouvellement
# (« --deploy-hook »), en root : la porte ne lit que ces deux fichiers, et les relit seule en une minute, sans couper
# les capteurs déjà reliés.
#   certbot donne RENEWED_LINEAGE ; à la main : intake-certificate.sh /etc/letsencrypt/live/capteurs.example.com
set -euo pipefail
from=${1:-${RENEWED_LINEAGE:?dossier du certificat attendu}}
to=$(dirname "$(readlink -f "$0")")/docker/intake/certificates
reader=1654   # l'utilisateur des images .NET
install -d -m 750 -o root -g "$reader" "$to"
# La clé d'abord : si la porte lit entre les deux, la paire ne va pas ensemble et elle garde l'ancienne.
install -m 640 -o root -g "$reader" "$from/privkey.pem" "$to/privkey.pem.new"
install -m 640 -o root -g "$reader" "$from/fullchain.pem" "$to/fullchain.pem.new"
mv "$to/privkey.pem.new" "$to/privkey.pem"
mv "$to/fullchain.pem.new" "$to/fullchain.pem"
