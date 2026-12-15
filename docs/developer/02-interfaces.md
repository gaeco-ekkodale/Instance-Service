# Interfaces

## REST API

All endpoints need a Keycloak token for the client `core-instance` (the PluginHost exchanges the
user's token for it). The caller's groups come from the `groups` claim, resolved against the access
projection. Swagger: `/swagger`. Health: `/health`.

| Route | What |
|---|---|
| `GET /{useCaseId}/Instances/graph` | the whole graph of the use case, filtered by rights, read from ArcadeDB in pages of up to 5,000 instances and streamed |
| `POST /{useCaseId}/Instances/graph/part` | up to 1,000 instances with every relation at them, after a change notification |
| `GET /{useCaseId}/Instances/filteredGraph?query=` | the graph filtered by a query, see [Query](06-query.md) |
| `GET …/graph/overview`, `…/graph/classes`, `…/graph/search` | overview, classes and name search |
| `POST /{useCaseId}/Instances/cards` | up to 200 instances: filled properties and up to three values for the graph cards |
| `GET`/`PUT /{useCaseId}/Instances/graph/positions/{board}` | places of the nodes on a board (`hierarchy`, `class`, `guideline`) |
| `GET`, `POST`, `PUT`, `DELETE /{useCaseId}/Instances…` | read, metadata, create, update (one or many), delete, restore, archived list, neighbourhood |
| `POST /{useCaseId}/Instances/relation(s)`, `…/relations/changes`, `DELETE …/relation(s)` | create and delete relations |
| `/{useCaseId}/Navigation/…` | `browse`, `classificationCounts`, `{instanceId}/relationCounts`, `schemas`, `locks`, `locks/query`, `locks/release` |
| `GET /api/Classifications/usecase/{useCaseId}…` | classifications of a use case with the caller's rights |
| `GET /Ontology/{objectUri}` | the relations the ontologies allow for a class, with super- and subclasses |
| `GET /api/UseCases` | the assigned use cases the caller may work in |
| `/api/admin/deactivated-classifications…` | admins: list deactivated classifications, purge their instances |

Admin endpoints need the role `admin` of the client `core-instance`
(`resource_access.core-instance.roles`, `Keycloak:AdminRole`).

## SignalR hubs

Both hubs are anonymous: they carry ids and counts, never names or values.

- `/hubs/graph`: a client calls `Subscribe(useCaseId)`. `GraphChanged(useCaseId, changes, causedBy)`
  is sent at most once a second per use case, with the upserted and deleted node ids (`null` beyond
  500, then the client reads the whole graph). `PositionsChanged` follows every save of places;
  `BatchApplied` announces imports.
- `/hubs/progress`: `ProgressChanged` every 500 ms on a change, for the streams `guidelines`,
  `ontologies`, `accessRights`, `useCases`, `graphChanges` and `graphOutbox`.

## Kafka

The service logs in to Kafka with its Keycloak client `core-instance` (OAUTHBEARER, scope `kafka`).
Consumer groups and the transactional id are `core-instance.*`.

| Topic | Direction | Kept by |
|---|---|---|
| `ekkodale.gaeco.graph.public.{useCaseId}.current` | read | `GraphChangesConsumer` into ArcadeDB and PostgreSQL (group `core-instance.graph-current`) |
| `ekkodale.gaeco.graph.inbox.core-instance` | write | `GraphOutboxWorker`, transactional producer `core-instance.graph-inbox` |
| `ekkodale.gaeco.core-guideline.public.guidelines` | read | `Gaeco.Guideline.Projection`, tables `guideline_*` |
| `ekkodale.gaeco.core-ontology.public.ontologies` | read | `Gaeco.Ontology.Projection`, tables `ontology_*` |
| `ekkodale.gaeco.core-access.public.classificationrights`, `…usergroups` | read | `Gaeco.Access.Projection`, tables `access_*` |
| `ekkodale.gaeco.core-use-case.public.usecases` | read | `Gaeco.UseCase.Projection`, tables `usecase_*` |

The event contract is the package `Gaeco.Graph.Contracts`; its rules are in
[core-event-router](https://github.com/gaeco-ekkodale/core-event-router). The projection packages
describe their rules in their READMEs.

How the state topics are read and the inbox is written: [Data flow](01-architecture.md#data-flow).
