FROM --platform=$BUILDPLATFORM node:24-bookworm-slim AS web-build
WORKDIR /src/apps/web
COPY apps/web/package.json apps/web/package-lock.json ./
RUN npm ci
COPY apps/web/ ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
WORKDIR /src/apps/api
COPY apps/api/StoneFree.Api.csproj ./
RUN dotnet restore
COPY apps/api/ ./
RUN dotnet publish --configuration Release --no-restore -p:UseAppHost=false --output /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=api-build /out/ ./
COPY --from=web-build /src/apps/web/dist/ ./web/dist/
ENV WebDist=/app/web/dist
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "StoneFree.Api.dll"]
