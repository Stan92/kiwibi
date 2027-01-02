# Trois machines simulées

Une chambre froide, un compteur électrique et une pompe, qui parlent Modbus comme de vraies machines. Elles servent à montrer Kiwibi, ou à l'apprendre, sans matériel. **Dans Kiwibi, donnez-leur un nom qui le dit**, par exemple « Chambre froide (simulée) ».

## Les mettre en route

1. Dans Kiwibi, ajoutez une carte nommée « Boîtier de démonstration », et copiez son code de connexion.
2. Dans ce dossier, préparez l'image de Kiwibi, qui contient les machines :
   - sur le serveur où Kiwibi tourne déjà : `grep -E '^KIWIBI_(IMAGE|VERSION)=' /opt/kiwibi/.env > .env` ;
   - ailleurs, à la racine du dépôt : `docker build -t kiwibi .`.
3. Ajoutez au fichier `.env` la ligne `KIWIBI_CODE='le code copié'`.
4. Lancez `docker compose up -d`. Le boîtier passe en ligne dans Kiwibi.
5. « Ajouter », « Une machine Modbus », choisissez la ligne de la machine, puis « Décrire la machine », « J'ai la notice ».

Toutes ont l'adresse 1. Voici leurs notices.

## Chambre froide : `machines:5021`

| Numéro | Ce que c'est | Comment le lire |
|---|---|---|
| 30001 | Température | divisée par 10, en °C |
| 30002 | Humidité | divisée par 10, en % |
| 0 | Porte ouverte | un état |
| 1 | Groupe froid en marche | un état |
| 40001 | **Température voulue** (à commander) | divisée par 10, de 2 à 8 °C |
| 0 | **Simuler : la porte reste ouverte** (à commander) | marche ou arrêt |

La porte ouverte, la température monte en quelques minutes : de quoi déclencher une alerte devant quelqu'un.

## Compteur électrique : `machines:5022`

| Numéro | Ce que c'est | Comment le lire |
|---|---|---|
| 30001 | Tension | nombre à virgule, sur deux cases, en V |
| 30003 | Courant | nombre à virgule, sur deux cases, en A |
| 30005 | Puissance | nombre à virgule, sur deux cases, en W |
| 30007 | Énergie | nombre à virgule, sur deux cases, en kWh |
| 0 | **Simuler : un gros appareil en marche** (à commander) | marche ou arrêt |

## Pompe : `machines:5023`

| Numéro | Ce que c'est | Comment le lire |
|---|---|---|
| 30001 | Pression | divisée par 100, en bar |
| 30002 | Débit | tel quel, en l/min |
| 30003 | Heures de marche | grand nombre, sur deux cases, en h |
| 0 | En marche | un état |
| 1 | En défaut | un état |
| 0 | **Marche** (à commander) | marche ou arrêt |
| 40001 | **Vitesse** (à commander) | tel quel, de 30 à 100 % |
| 1 | **Simuler : une panne** (à commander) | marche ou arrêt |
