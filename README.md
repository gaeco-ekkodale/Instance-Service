<div align="center">
  <img src="https://raw.githubusercontent.com/gaeco-ekkodale/.github/main/assets/gaeco_logo_horizontal_color.png" width="200" alt="gaeco logo">

  # Instance-Service

  <em>Manages the building data graph - nodes, properties and relationships - validated against Guideline and Ontology.</em>

  [![License](https://img.shields.io/badge/license-fair--code-blue.svg)](LICENSE.md)
  [![Version](https://img.shields.io/github/v/release/gaeco-ekkodale/Instance-Service)](../../releases)

  [gaeco-ekkodale Organization](https://github.com/gaeco-ekkodale) · [All Repos](https://github.com/orgs/gaeco-ekkodale/repositories)
</div>

---

gaeco (Graphs for Architecture, Engineering, Construction, Operations) is an event-driven microservice platform for BIM data management. It translates external building-industry standards (IFC, IBPDI, Brick Schema, ASHRAE 223 and others) into a shared, versioned classification and relationship model (Guideline + Ontology) and exposes consistent, graph-based building data (Instance) across use cases and departments — without forcing every consumer onto one rigid schema. Built for organizations managing building/portfolio data across disconnected departmental systems (construction, facilities management, leasing, accounting) that need automatic, reliable data propagation instead of manual, error-prone hand-offs.

> This project is licensed under the [Source Available](LICENSE.md). Source code is viewable and usable; commercial use is restricted.

# Instance Service

The Instance Service (`core-instance`) shows and edits the building data of a use case: its nodes,
their properties and their relations. It reads the graph from the event router's state topics into
ArcadeDB (vertices and edges) and PostgreSQL (values, memberships and its own data), and sends every
edit to its inbox for the event router; it never writes the shared graph directly. The client shows a
use case as a graph, a table and a navigation view, and offers the **Properties** viewer in the
PluginHost's viewer bar.

## Running it

The service is part of the gaeco platform and runs as the package `core-instance`, installed by the
AppOrchestrator. To run the platform, follow the
[quick start](https://github.com/gaeco-ekkodale/gaeco).

## Develop locally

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

## Documentation

- [docs/user/](docs/user/README.md): working with the graph, the table and the navigation view
- [docs/developer/](docs/developer/README.md): parts, topics, API, storage, data model,
  configuration, development
- [Query](docs/developer/06-query.md): the query language of the filtered graph
- Platform: [user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user),
  [writing an app](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/developer/modules)

## License

[Source Available](LICENSE.md). Report vulnerabilities as described in [SECURITY.md](SECURITY.md).
