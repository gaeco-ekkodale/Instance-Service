# Architecture

The event router keeps one graph for the whole platform. This service reads what each use case may
see of it into its own databases, serves it to its client, and sends the client's edits to the
router. How the graph, use cases and rights work on the platform is described in the
[modules guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/developer/modules).

## Parts

| Part | What |
|---|---|
| `Server/Api` (`Gaeco.Instance.Api`) | FastEndpoints endpoints (`Endpoints/<Feature>/`, one per file), the application services they call (`Services/`), the Kafka consumers and the outbox (`Messaging/`), the SignalR hubs (`Hubs/`) |
| `Server/Domain` | models (`Models/`) and repository interfaces (`Repositories/`) |
| `Server/Infrastructure` | `InstanceServiceDbContext` with its migrations, the ArcadeDB schema, the Gremlin and SQL repositories |
| `Server/Api.Tests`, `Server/Infrastructure.Tests` | unit and integration tests (Testcontainers) |
| `Client` | React micro-frontend: the App (`./App`) and the viewer `./PropertiesViewer`, one image, two containers |

The endpoints hold no logic: each calls the service of its feature and maps the result. Errors are
exceptions, turned into problem documents by `ExceptionHandlingMiddleware` (403 for a refused right,
404 for a missing instance, 499 for an aborted request, 500 otherwise).

The endpoints, hubs and topics are listed in [Interfaces](02-interfaces.md), the databases in
[Data model](03-data-model.md).

## Data flow

### Assigned use cases

A use case is assigned to the app when PlatformConfig grants the Kafka client `core-instance` Read on
its state topic. The broker lists only the topics a client may read, so `AssignedUseCases` asks the
broker's metadata on demand and keeps the answer for 10 seconds. A request whose route names a use
case that is not assigned is refused with 403 (`AssignedUseCaseCheck`). `GET /api/UseCases` lists the
assigned use cases in which the caller's groups have a right.

### Reading the state topics

`GraphChangesConsumer` assigns partition 0 of the state topic of every assigned use case itself
(`read_committed`, no group rebalance) and hands batches of up to 2,000 messages to
`GraphChangesHandler`. Each message is decoded with `GraphJson.ReadState` by its key (`node/{id}`,
`rel/{s}/{p}/{o}`, `batch/{batchId}`) and `ce_type` header; a message without a body is a tombstone.
A message that cannot be decoded is logged and skipped.

| Message | Effect |
|---|---|
| `NodeUpserted` (`NodeState`) | The use case holds the node; vertex and metadata row are upserted. A state in an older or the stored version is skipped unless it brings values the stored state lacks. Archiving and restoring change only the status. |
| `RelationUpserted` (`RelationState`) | Draws the edge once both ends exist, otherwise parks it in `pending_relation`. |
| Tombstone of a node or relation | The use case lets go of it; once no use case holds it, it is deleted (a node with its edges). |
| `BatchApplied` | Its batch id is announced as a cause; a batch of another module is announced on the graph hub. |

The writes of a batch are staged and flushed together: SQL over ArcadeDB's HTTP API in transactions
of up to 1,000 elements (not Gremlin, which writes one element per step), then PostgreSQL with one
statement per 5,000 rows. The writes are upserts, so a batch applied again ends in the same state.
The read position is stored after the batch.

The position lives in PostgreSQL (`consumer_checkpoint`: topic, partition, offset, topic id,
generation). When a topic is read and its id differs, the offset lies outside the partition, or
unread messages are older than the topic's `delete.retention.ms`, the use case is rebuilt by mark and
sweep: the topic is read again under a new generation while the use case stays as it is, and at the
end what was not delivered again is removed. An empty topic never replaces data. Saves are
conditional on the position the reader saw, so there is one reader per database.

### Writing

An edit through the API is checked against the caller's rights, stored as one row of
`outbox_message` in the request's transaction, and answered at once with `202` and the event id (or
batch id). `GraphOutboxWorker` publishes each row to the inbox in one Kafka transaction and deletes
it after the commit; replicas take turns with a PostgreSQL advisory lock.

| Edit | Event | `BasedOn` |
|---|---|---|
| create | `NodeUpserted`, plus `RelationUpserted` for an initial relation | none for the new node |
| update | `NodeUpserted` with the changed values; `null` empties a value | the version the client loaded |
| relations | `RelationUpserted` / `RelationDeleted` | the subject's version |
| delete | `NodeDeleted`: this service withdraws that it knows the node | none |
| restore | `NodeUpserted` with `Status: Active` | the version the client loaded |

Several changes of one request are a change batch ending with `BatchCompleted { Mode: Changes }`.
The body carries `UseCaseId`, `Actor` (the `sub` of the token) and `BasedOn`; the router takes the
source from the inbox, so the effective source is `core-instance`. The router echoes every change on
the state topic with its event or batch id as `CausedBy`; that ends the client's *being applied*
mark. A delete answers with the other sources that set values of the node, so the client can name
them if the node stays.

## Rules in the service

- **Rights**: what a caller reads and writes is decided per user group from the access projection.
  A request reads only the rights it decides on; the accessibility per classification is counted in
  PostgreSQL. Full control on a classification needs `Write` on every property.
- **Deactivated classifications**: when no guideline defines a classification any more, its
  instances are kept but hidden (`deactivated_classification`), decided once the guideline
  projection is caught up. They come back when a guideline defines it again; only an admin purges
  them.
- **Deleted use cases**: the use case lets go of its instances and relations; what no other use case
  holds is deleted in steps of 500 instances and 2,000 relations (`UseCaseCleanup`).
- **Edit locks**: while a user edits an element in the navigation view, it is locked for other users
  of this service (`instance_lock`, `InstanceLocks:Minutes`, 15 by default); updates and deletes by
  others get 409. Other modules are not bound by it.
- **Places on the graph** are this service's own data (`node_position`, `position_board`), shared by
  everyone looking at a use case; they never go through Kafka. The last write of a node wins.
- **Reads and deletions** of ArcadeDB records are kept apart in the process (`ConcurrentDeletes`), so
  a read does not step onto a record deleted meanwhile.

## Client

`Client/src/features/instances` holds the shared state of the three views: the graph
(`views/graph`, drawn with sigma/WebGL, laid out once in a web worker with d3), the table
(`views/table`) and the navigation view (`views/navigation`, paged from the `Navigation`
endpoints). `features/graphWrites` and `instances/graphChanges.ts` merge the hub's changes into the
cached graph and show pending creations ahead of the router. The PluginHost passes `selection`,
`select` and `viewers` (`features/host`); the views report the selected instance and follow a
selection made elsewhere. `src/features/progress/` is the progress snackbar shared by the gaeco
clients.
