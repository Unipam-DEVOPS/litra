FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Litra.Api/Litra.Api.csproj Litra.Api/
COPY Litra.Contracts/Litra.Contracts.csproj Litra.Contracts/
COPY litra/litra.csproj litra/
RUN dotnet restore Litra.Api/Litra.Api.csproj
COPY Litra.Api/*.cs Litra.Api/
COPY Litra.Api/Sql/Schema.sql Litra.Api/Sql/
COPY Litra.Contracts/*.cs Litra.Contracts/
COPY litra/FuelTank.cs litra/FuelMovement.cs litra/
COPY litra/Core/ litra/Core/
COPY litra/Validation/ litra/Validation/
RUN dotnet publish Litra.Api/Litra.Api.csproj --no-restore -c Release -p:UseAppHost=false -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out/ ./
COPY deploy/healthcheck.sh /app/healthcheck.sh
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
HEALTHCHECK --interval=15s --timeout=6s --start-period=25s --retries=4 CMD ["bash", "/app/healthcheck.sh"]
ENTRYPOINT ["dotnet", "Litra.Api.dll"]
