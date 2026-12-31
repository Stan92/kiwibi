#!/bin/sh
# Crée une fois le certificat de Mosquitto, pour que les cartes lui parlent en chiffré : une autorité privée (ca.crt),
# que Kiwibi glisse dans le code de connexion de chaque carte, et le certificat du serveur qu'elle a signé.
# Avec un certificat public (Let's Encrypt…) : déposer server.crt (chaîne complète) et server.key (lisible par
# l'utilisateur 1883, celui de Mosquitto) avant le premier démarrage, sans ca.crt, et mettre KIWIBI_DEVICE_CERTIFICATE= (vide) dans .env ; les cartes reconnaissent alors le
# serveur avec les autorités publiques qu'elles connaissent. Le renouveler reste à faire soi-même. Une carte reliée
# avec l'autorité privée ne reconnaît pas un certificat public : il faut lui redonner une clé.
set -e
cd /certificates
[ -f server.crt ] && exit 0

key() { openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$1"; }

key /tmp/ca.key
openssl req -x509 -new -key /tmp/ca.key -sha256 -days 3650 -subj "/CN=Kiwibi" -out /tmp/ca.crt \
  -addext "basicConstraints=critical,CA:TRUE,pathlen:0" -addext "keyUsage=critical,keyCertSign"
key server.key
printf 'basicConstraints=CA:FALSE\nkeyUsage=digitalSignature\nextendedKeyUsage=serverAuth\nsubjectAltName=DNS:kiwibi\n' > /tmp/server.ext
openssl req -new -key server.key -subj "/CN=kiwibi" |
  openssl x509 -req -sha256 -days 3650 -CA /tmp/ca.crt -CAkey /tmp/ca.key -CAcreateserial -extfile /tmp/server.ext -out /tmp/server.crt

# L'utilisateur « mosquitto » du conteneur. La clé de l'autorité n'est pas gardée : personne ne peut
# signer un second certificat que les cartes accepteraient.
chown 1883 server.key && chmod 600 server.key
cp /tmp/ca.crt ca.crt
cp /tmp/server.crt server.crt
chmod 644 ca.crt server.crt
