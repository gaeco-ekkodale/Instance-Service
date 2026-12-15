# Data model

**ArcadeDB** (database `InstanceServiceGremlin`): vertices of type `Instance` (`Id`, `Name`,
`ClassificationId`, status, version), edges typed by the predicate IRI. Read with Gremlin
(Gremlin.Net), written with SQL over the HTTP API. `ArcadeDbSchemaInitializer` creates a unique index
on `Instance[Id]` and one on `Instance[ClassificationId]`. ArcadeDB's Gremlin uses an index for
equality only: `P.Within(...)` scans; look up known ids with one `eq` each.

**PostgreSQL** (database `InstanceServiceDB`), one EF Core migration `InitialCreate`:

| Table | What |
|---|---|
| `InstanceMetadata` | one row per node: name, classification, values (the union of what the use cases' topics delivered for the current version), the source of each value, version, status, archive info |
| `instance_membership` | use case, node, generation: what a use case holds |
| `relation_membership` | use case, subject, predicate, object, generation |
| `pending_relation` | relations waiting for an end |
| `consumer_checkpoint` | read positions of the state topics |
| `outbox_message` | edits not yet published |
| `instance_lock` | edit locks |
| `node_position`, `position_board` | places on the graph and the write sequence per board |
| `deactivated_classification` | classifications no guideline defines |
| `deleted_use_case` | deleted use cases and their cleanup |
| `guideline_*`, `ontology_*`, `access_*`, `usecase_*` | the projections, written by the packages only |

Which use cases hold a node is known only from the state topics, so an empty PostgreSQL reads them
from the start; `OrphanedGraphCleaner` empties ArcadeDB at startup while PostgreSQL holds no
instance.
