# One Dockerfile, two images. Pick one with --target:
#   docker build --target api    -t payrail-api .
#   docker build --target worker -t payrail-worker .

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/PayRail.Api/PayRail.Api.csproj       -c Release -o /app/api \
 && dotnet publish src/PayRail.Worker/PayRail.Worker.csproj -c Release -o /app/worker

# Web API: HTTP only, writes batches and the outbox.
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS api
WORKDIR /app
COPY --from=build /app/api .
RUN mkdir -p /data/storage && chown "$APP_UID" /data/storage
USER $APP_UID
ENTRYPOINT ["dotnet", "PayRail.Api.dll"]

# Background worker: ingestion, outbox, saga consumers, reconciliation, finalizer. No HTTP.
FROM mcr.microsoft.com/dotnet/runtime:11.0 AS worker
WORKDIR /app
COPY --from=build /app/worker .
RUN mkdir -p /data/storage && chown "$APP_UID" /data/storage
USER $APP_UID
ENTRYPOINT ["dotnet", "PayRail.Worker.dll"]
