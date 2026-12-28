# syntax=docker/dockerfile:1@sha256:4edf897a3ffa55b89f906fc8cc78afdb3f1834cc9c7083565e611a8a7d5fe99e
FROM node:26.15.1-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33 AS base

ENV PNPM_HOME=/pnpm
ENV PATH=/pnpm:$PATH
WORKDIR /app

COPY frontend/package.json ./
# packageManager supplies the exact npm install spec.
# hadolint ignore=DL3016
RUN npm install -g "$(node -p 'require("./package.json").packageManager.split("+")[0]')"

COPY frontend/pnpm-lock.yaml frontend/pnpm-workspace.yaml ./

FROM base AS dependencies

# prepare needs the message catalog and SvelteKit configuration.
COPY frontend/ .

RUN --mount=type=cache,target=/pnpm/store \
	pnpm install --frozen-lockfile

FROM dependencies AS dev
ENV NODE_ENV=development

EXPOSE 3000

CMD ["sh", "-c", "pnpm exec svelte-kit sync && pnpm dev --host 0.0.0.0"]

FROM dependencies AS client

ARG SENTRY_URL
ARG SENTRY_ORG
ARG SENTRY_PROJECT
ENV SENTRY_URL=$SENTRY_URL \
	SENTRY_ORG=$SENTRY_ORG \
	SENTRY_PROJECT=$SENTRY_PROJECT

ARG APP_VERSION
ARG APP_BUILD

RUN --mount=type=secret,id=sentry_auth_token,env=SENTRY_AUTH_TOKEN \
	pnpm exec svelte-kit sync && pnpm build && mv build/200.html build/service-worker.js ./

FROM mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:2a660309f71c98a08ed4f643fa97af262918c1ceb692121c05b08ad9b5e36e01 AS build
WORKDIR /src
COPY backend/global.json backend/Directory.*.props ./
COPY backend/FanFan.Api/FanFan.Api.csproj FanFan.Api/
# Keep packages in the restore layer so registry cache hits work on fresh runners.
RUN dotnet restore FanFan.Api -p:Configuration=Release
COPY backend/.editorconfig ./
COPY backend/FanFan.Api/ FanFan.Api/
# CI runs Roslyn analyzers and code-style checks; skip them here for faster image builds.
RUN dotnet publish FanFan.Api --no-restore -c Release -p:RunAnalyzers=false -p:EnforceCodeStyleInBuild=false -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1@sha256:5cc5fe85eb117efd296c76547c44d24ff2aea1e90000a881f0a1c15748efda60 AS backend
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "FanFan.Api.dll"]

FROM backend AS prod
COPY --from=client /app/build/ /app/wwwroot/
COPY --from=client /app/200.html /app/service-worker.js /app/
