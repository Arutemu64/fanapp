# syntax=docker/dockerfile:1@sha256:4edf897a3ffa55b89f906fc8cc78afdb3f1834cc9c7083565e611a8a7d5fe99e

FROM mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:2a660309f71c98a08ed4f643fa97af262918c1ceb692121c05b08ad9b5e36e01 AS build
WORKDIR /src
COPY global.json Directory.*.props ./
COPY FanFan.Api/FanFan.Api.csproj FanFan.Api/
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet restore FanFan.Api -p:Configuration=Release
COPY .editorconfig ./
COPY FanFan.Api/ FanFan.Api/
# CI runs Roslyn analyzers and code-style checks; skip them here for faster image builds.
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish FanFan.Api --no-restore -c Release -p:RunAnalyzers=false -p:EnforceCodeStyleInBuild=false -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1@sha256:5cc5fe85eb117efd296c76547c44d24ff2aea1e90000a881f0a1c15748efda60
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "FanFan.Api.dll"]
