FROM mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:2a660309f71c98a08ed4f643fa97af262918c1ceb692121c05b08ad9b5e36e01 AS build
WORKDIR /src
COPY global.json Directory.*.props ./
COPY FanFan.Api/FanFan.Api.csproj FanFan.Api/
RUN dotnet restore FanFan.Api
COPY .editorconfig ./
COPY FanFan.Api/ FanFan.Api/
RUN dotnet publish FanFan.Api --no-restore -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1@sha256:5cc5fe85eb117efd296c76547c44d24ff2aea1e90000a881f0a1c15748efda60
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "FanFan.Api.dll"]
