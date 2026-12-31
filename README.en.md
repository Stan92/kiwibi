<p align="center">
  <img src=".github/kiwibi-en.jpg" alt="Kiwibi: your connected devices, finally together.">
</p>

<p align="center">
  🇬🇧 English · 🇫🇷 <a href="README.md">Français</a> · 🌐 <a href="https://kiwibi.com/en">kiwibi.com</a> · 📘 <a href="../../wiki">Wiki</a>
</p>


https://github.com/user-attachments/assets/d40b9a46-54e9-4b1d-9cfa-f325920172b2


---

## Kiwibi at a glance

Kiwibi connects boards and sensors (ESP32 and others) to a web and mobile app. Their readings are stored, displayed and watched; you send them commands from anywhere; and Kiwa, an assistant, answers from your own data.

Everyone creates their own account, places and devices, and invites their family or team.

### What Kiwibi does

- **Dashboard and favorites**: the whole house at a glance, the most useful controls one tap away.
- **Map of places**: home, office, greenhouse, cabin… and their devices.
- **A page for each device**: charts, commands (including for a limited time), photos, log.
- **Kiwa, the assistant**: answers from the readings, suggests commands and rules, prepares an Excel file, emails you. Uses the account's own AI key (OpenAI or Claude).
- **Alerts**: thresholds, outages, events, lasting states (a door left open); by push notification and email, with quiet hours.
- **Automations**: scheduled commands, calendar, "if… then" scenarios.
- **Everywhere**: installs on a phone like an app, wall display for a tablet, English and French.
- **Secure**: two-factor authentication, passkeys, an encrypted link for each board, each account's data walled off on every read and every write.
- **Open**: boards describe themselves ([SDK](https://github.com/Stan92/kiwibi-esp-idf)), outgoing webhooks, an MCP server to connect Kiwibi to an AI app.
- **Administration**: a separate app for the team running Kiwibi (accounts, fleet, catalog, help requests).

### Documentation

The [wiki](../../wiki) has four parts, each in English and French: **User guide**, **Architecture**, **Development** and **Installation**.

To build a board that talks to Kiwibi: the [kiwibi-esp-idf](https://github.com/Stan92/kiwibi-esp-idf) SDK (ESP-IDF, with Python, .NET and MicroPython examples).

### Technologies

.NET 10 (Minimal API, EF Core, SignalR) · Angular 22, Bootstrap 5 · PostgreSQL (pg_partman) · Mosquitto (encrypted MQTT) · Redis · Grafana, Loki, Prometheus · Docker.

### The repository

| Folder | Contents |
|---|---|
| `src/Kiwibi.Core` | the rules, with no network or disk access |
| `src/Kiwibi.Application` | entities, use cases, database, messaging |
| `src/Kiwibi.Cloud` | Kiwibi: the API and the live link with the pages |
| `src/Kiwibi.Admin` | the administration |
| `src/Kiwibi.Sandbox` | the sandbox (virtual boards to try Kiwibi) |
| `web` | the Angular front ends: Kiwibi, `admin`, `sandbox` |
| `tools/Kiwibi.Simulator`, `tools/Kiwibi.Demo` | simulated boards, for development and demos |
| `tests/Kiwibi.Tests` | the .NET tests; end-to-end tests are in `web/e2e` |
| `deploy`, `docker`, `compose.*.yaml` | services and deployment |

### Getting started on your PC

Requirements: .NET 10 SDK, Node.js 24 and Docker.

```
docker compose -f compose.infrastructure.yaml up -d --build --wait
dotnet run --project src/Kiwibi.Cloud        # http://localhost:5140
cd web && npm install && npm start           # http://localhost:4200
```

Before the first run: a `.env` file (service passwords), the `Kiwibi.Cloud` user secrets (`dotnet user-secrets`) and a copy of `appsettings.Development.example.json`. Step by step: the **Development** part of the wiki. Hosting on a server: [deploy/README.md](deploy/README.md) and the **Installation** part.

Tests: `dotnet test` (with the services running), then `npx ng test --watch=false` and `npm run e2e` in `web`.

## License

Kiwibi is released under the [MIT license](LICENSE).

---

## 🍹 Buy me a Caipi

This project is free and open, but Caipirinhas are not!

If you like my work or find this project useful, feel free to buy me a Caipi to support its development.

[![Buy me a Caipi](https://img.shields.io/badge/🍹_Buy_me_a_Caipi-A3E635?style=for-the-badge)](https://ko-fi.com/stan92200)

Thank you for your support, and cheers! 💚
