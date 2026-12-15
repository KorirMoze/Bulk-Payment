FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/PayRail.Api/PayRail.Api.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app/publish .
RUN mkdir -p /data/storage && chown "$APP_UID" /data/storage
USER $APP_UID
ENTRYPOINT ["dotnet", "PayRail.Api.dll"]
