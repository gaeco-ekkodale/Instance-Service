# Development

## Run locally

Requirements: Docker, the .NET 10 SDK, Node.js and the running platform (Keycloak, Kafka, the event
router and the other core services).

```bash
cd _docker
cp .env.example .env
docker compose up -d --build     # docker-compose.yml + docker-compose.override.yml
```

| Service | Host port (`127.0.0.1`) |
|---|---|
| `instance-server` (API, Swagger at `/swagger`) | 5024 |
| `instance-client` (App) | 5026 |
| `instance-postgres` | 5814 |
| `instance-arcadedb` (HTTP, binary, Gremlin) | 2480, 2424, 8182 |

Building the server image needs a nuget.config for the `Gaeco.*` packages (compose secret
`nugetconfig`, file `_docker/nuget.config`): copy
`_docker/nuget.config.example` to `_docker/nuget.config` and add a GitHub token with `read:packages`.

Server and client alone:

```bash
cd Server/Api && dotnet run          # http://localhost:5024, appsettings.Development.json
dotnet test Gaeco.Instance.sln       # integration tests use Testcontainers: Docker must run
cd Client && npm ci && npm run dev   # standalone on http://localhost:3000, settings in Client/.env
cd Client && npm run build && npm run lint
```

## Running the server from the IDE

`Server/Api/appsettings.Development.json` points at the local stack: PostgreSQL on 5814, ArcadeDB's
Gremlin on 8182, Kafka on `localhost:9092`, Keycloak on `localhost:9345`, the dev secret of
`core-instance`. Start the databases with `docker compose up -d instance-postgres instance-arcadedb`
in `_docker`, then `dotnet run` in `Server/Api` (profile `http`, port 5024).

## The standalone client

`npm run dev` serves `StandaloneApp` on port 3000, which logs in itself instead of the PluginHost.
Copy `Client/.env.example` to `Client/.env`:

| Variable | What |
|---|---|
| `VITE_INSTANCE_SERVER_URL` | the API, `http://localhost:5024` |
| `VITE_KEYCLOAK_AUTHORITY` | the realm, `http://localhost:9345/realms/gaeco` |
| `VITE_KEYCLOAK_CLIENT_ID` | a public client of its own, `core-instance-client`, created once in Keycloak |
| `VITE_MOUNT_PATH` | route prefix |

A token of that client carries its own roles, so it is not an admin of `core-instance`. How to create
the client: [own Keycloak client](https://github.com/gaeco-ekkodale/gaeco/blob/main/docs/developer/keycloak/own-keycloak-client.md).

`npm run generate-instance-client-local` regenerates `src/services/instance` from the running API's
Swagger document.

## Tests

```bash
dotnet test Gaeco.Instance.sln
dotnet test Gaeco.Instance.sln --filter "Category!=Integration"   # without Docker, as the pipeline does
```

The integration tests run Kafka and PostgreSQL with Testcontainers: the inbox transactions, the read
positions of the state topics, the projections, the stores and the repository's SQL.

## Troubleshooting

- **The use case selector is empty**: the app has no use case assigned in PlatformConfig, or the
  user's groups have no right in one. A request for an unassigned use case answers 403.
- **The graph stays empty although the use case has data**: the service reads the state topic only
  once the use case is assigned; the progress snackbar shows the topics still being read.
