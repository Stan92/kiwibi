# Kiwibi.Cloud et son front, dans une seule image.
FROM node:24-slim AS node

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
# Node compile Angular pendant « dotnet publish ».
COPY --from=node /usr/local/ /usr/local/
WORKDIR /kiwibi
COPY web/package.json web/package-lock.json web/.npmrc web/
RUN cd web && npm ci
COPY . .
RUN dotnet publish src/Kiwibi.Cloud -c Release -o /published
# Les cartes virtuelles du compte de démonstration (service « demo », facultatif), dans la même image.
RUN dotnet publish tools/Kiwibi.Demo -c Release -o /published/demo

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /published .
# Les clés de chiffrement : à garder sur un volume, sinon photos et accès des cartes deviennent illisibles.
RUN mkdir /keys && chown $APP_UID /keys
VOLUME /keys
ENV Kiwibi__KeysDirectory=/keys
# La base des adresses IP, téléchargée chaque mois : la perdre ne coûte qu'un nouveau téléchargement.
RUN mkdir /geo && chown $APP_UID /geo
VOLUME /geo
ENV Kiwibi__Geolocation__Directory=/geo
# Le modèle qui donne un second avis sur les photos, téléchargé une fois : le perdre ne coûte qu'un nouveau téléchargement.
RUN mkdir /models && chown $APP_UID /models
VOLUME /models
ENV Kiwibi__Vision__Directory=/models
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Kiwibi.Cloud.dll"]
