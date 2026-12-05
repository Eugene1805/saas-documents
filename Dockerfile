FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Saas.Documents.slnx ./
COPY src/Saas.Documents.Domain/Saas.Documents.Domain.csproj src/Saas.Documents.Domain/
COPY src/Saas.Documents.Application/Saas.Documents.Application.csproj src/Saas.Documents.Application/
COPY src/Saas.Documents.Infrastructure/Saas.Documents.Infrastructure.csproj src/Saas.Documents.Infrastructure/
COPY src/Saas.Documents.Api/Saas.Documents.Api.csproj src/Saas.Documents.Api/
COPY tests/Saas.Documents.UnitTests/Saas.Documents.UnitTests.csproj tests/Saas.Documents.UnitTests/
COPY tests/Saas.Documents.IntegrationTests/Saas.Documents.IntegrationTests.csproj tests/Saas.Documents.IntegrationTests/

RUN dotnet restore Saas.Documents.slnx

COPY protos/ protos/
COPY src/ src/
COPY tests/ tests/

RUN dotnet build Saas.Documents.slnx -c Release --no-restore

FROM build AS test
RUN dotnet test tests/Saas.Documents.UnitTests/Saas.Documents.UnitTests.csproj -c Release --no-build --verbosity normal

FROM build AS publish
RUN dotnet publish src/Saas.Documents.Api/Saas.Documents.Api.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=
EXPOSE 8080

COPY --from=publish /app/publish .
USER $APP_UID

ENTRYPOINT ["dotnet", "Saas.Documents.Api.dll"]
