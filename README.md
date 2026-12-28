# FAN FAN companion app

[![CI](https://img.shields.io/github/actions/workflow/status/Arutemu64/fanapp/ci.yml?branch=main&label=CI)](https://github.com/Arutemu64/fanapp/actions/workflows/ci.yml?query=branch%3Amain)
[![License: MIT](https://img.shields.io/github/license/Arutemu64/fanapp)](#license)

FAN FAN is a mobile-first companion web app for a Russian anime convention.
Attendees can follow the live schedule, vote, get notifications, find their way
around the venue, and link their tickets. Organizers manage the event from the
same app. The interface is in Russian.

![FAN FAN home during the festival, showing the current act and what comes next on desktop and mobile](docs/assets/readme-header.webp)

## Features

- **Festival day** shows the countdown before doors open, the current and next acts during the festival, and a feedback link afterwards. The festival guide and searchable floor plans help attendees find their way around.
- **Schedule and voting** update live. Attendees can subscribe to scheduled acts and vote in cosplay nominations synced from Cosplay2.
- **Accounts and tickets** support email codes, credentials, and deployment-specific VK ID and Telegram sign-in. Attendees can link TicketsCloud tickets and receive in-app and Web Push notifications.
- **Installable web app** keeps previously loaded schedules, notifications, and profile data [readable offline](docs/offline.md) in production builds.
- **Staff tools** let organizers import schedules and sync ticket and cosplay data. In the optional quest, volunteers award points by scanning attendees’ QR codes, and attendees can check the leaderboard.

### Screenshots

The gallery shows the Spring 2027 edition with sample festival data. Select a
screenshot to view it at full size.

[<img src="docs/assets/readme-gallery/schedule.webp" width="150" alt="Schedule with the current performance highlighted and a shortcut to jump to it" />](docs/assets/readme-gallery/schedule.webp)
[<img src="docs/assets/readme-gallery/voting.webp" width="150" alt="Voting screen showing participants, vote counts, and the user's choice" />](docs/assets/readme-gallery/voting.webp)
[<img src="docs/assets/readme-gallery/notifications.webp" width="150" alt="Notifications for a subscribed act, an on-stage announcement, and organizer broadcasts" />](docs/assets/readme-gallery/notifications.webp)
[<img src="docs/assets/readme-gallery/map.webp" width="150" alt="Festival floor plan with the main entrance highlighted and a searchable list of places" />](docs/assets/readme-gallery/map.webp)
[<img src="docs/assets/readme-gallery/profile.webp" width="150" alt="Profile showing a linked ticket, quest balance, notification status, and the theme switch" />](docs/assets/readme-gallery/profile.webp)
[<img src="docs/assets/readme-gallery/quest.webp" width="150" alt="Quest screen with the attendee's QR code, points, rank, and the top of the leaderboard" />](docs/assets/readme-gallery/quest.webp)

## Getting started

### Prerequisites

Install Docker with [Compose Watch](https://docs.docker.com/compose/how-tos/file-watch/).
Run `docker compose version` to check your installation. The development
configuration was validated with Compose v5.8.1.

Install the tools pinned in [`mise.toml`](mise.toml)
and [`global.json`](global.json). If you use mise, follow its
[shell activation guide](https://mise.jdx.dev/getting-started.html), then
review the project configuration before [trusting it](https://mise.jdx.dev/cli/trust.html).
Run `mise install` from the repository root to install the pinned tools, including
the .NET SDK. Repository checks also need Python 3.11 or newer.

Development is supported on Linux, macOS, and WSL. In WSL, clone into the Linux filesystem.

### Run locally

Run this command from the repository root.

```sh
just dev
```

On first use, `just dev` runs the .NET bootstrap command to create a private
`.env` and VAPID key. It starts PostgreSQL, the API and the frontend in Docker.
The API applies database migrations. If you have an older database volume,
follow the [upgrade procedure](docs/deployment/backups.md#move-an-older-installation-to-a-restricted-database-owner).

Use `just doctor` to diagnose configuration problems. Run `just setup` to
install host dependencies for editing and testing.

Once the stack is ready, open a second terminal at the repository root.
Use the following command only with a local development database. It adds
a sample programme if the schedule is empty. Every run updates the demo
voting data and resets the voting window to the next 24 hours.

```sh
just demo
```

Open the [local schedule](http://localhost:3000/schedule) to see the sample
acts. To sign in, choose email login and read the code in the API output from
`just dev`. The local setup works without external credentials.

To test offline access, use a production build and open the app online first.
The development server skips service worker caching. See the
[offline guide](docs/offline/worker.md#service-worker--app-shell) for details.

### Advanced: run app processes on the host

See [host development](CONTRIBUTING.md#run-app-processes-on-the-host) for running
the API and frontend outside Docker. The contributor guide also covers
[local configuration](CONTRIBUTING.md#local-configuration).

## Repository layout

- [`backend/`](backend/) contains the ASP.NET Core API, EF Core migrations and Wolverine background jobs.
- [`frontend/`](frontend/) contains the SvelteKit app with TanStack Query, shadcn-svelte, and Tailwind CSS.
- [`shared/`](shared/) contains the OpenAPI contract. See [API integration](docs/api.md) for how to regenerate the client after changing the API.

## Documentation

[Find a guide by task](docs/README.md) or start with the [verification matrix](docs/testing.md#verification-matrix).

- [Backend architecture](docs/backend.md) and [frontend conventions](docs/frontend.md)
- [Testing](docs/testing.md) and [dependency pins](docs/dependencies.md)
- [Architecture decision records](docs/adr/README.md) and [repository guidelines](AGENTS.md)

## Deployment

See the [deployment guide](docs/deployment.md) for runtime configuration,
publishing and deploying the application image, and rolling back. Use [`just smoke`](docs/deployment/images.md#test-a-production-build) to exercise a disposable production stack locally.

### Running this for your own event

Fork the repository, replace the [festival assets](NOTICE.md#festival-branding-and-artwork), and publish your own
image. The application bundles festival branding. Configure the public origin,
error reporting and analytics when deploying. Follow the [deployment steps for a fork](docs/deployment.md#reusing-this-for-another-event).

## Contributing

[@Arutemu64](https://github.com/Arutemu64) maintains FAN FAN.
See [CONTRIBUTING.md](CONTRIBUTING.md) for setup, checks, and pull requests.
Run `just --list` for the full command list. Ask questions and report bugs in
[GitHub Issues](https://github.com/Arutemu64/fanapp/issues).

## Security

Report vulnerabilities privately using [SECURITY.md](SECURITY.md). Use the local
stack for security testing.

## Project history

> [!NOTE]
> **This project is built with AI.** It started as a
> [Telegram bot](https://github.com/Arutemu64/fanfan-bot), written entirely by hand
> in Python, and later grew into a full-stack PWA. I don't write frontend, so the
> Svelte 5 / SvelteKit side is largely AI-generated; the backend is now written with
> heavy AI assistance too, as are most of the docs. The architecture, data model and
> requirements are mine, and I review everything before it lands.

## License

The source code is licensed under the [MIT License](LICENSE) © Arutemu64.
The grant excludes festival branding, artwork, photography, and vendored
third-party agent skills. See [NOTICE.md](NOTICE.md) for the affected files
and their terms.
