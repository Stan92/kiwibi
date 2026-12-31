# PostgreSQL, avec pg_partman pour découper l'historique des mesures par mois.
FROM postgres:18
RUN apt-get update \
 && apt-get install -y --no-install-recommends postgresql-18-partman \
 && rm -rf /var/lib/apt/lists/*
