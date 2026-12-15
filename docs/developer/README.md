# Instance Service: developer documentation

The Instance Service (`core-instance`) shows and edits the building data of a use case. It reads the
graph from the event router's state topics into ArcadeDB and PostgreSQL and sends every edit to its
inbox for the event router; it never writes the shared graph directly. Its client shows a use case
as a graph, a table and a navigation view, and offers the **Properties** viewer.

- [Architecture](01-architecture.md): parts, assigned use cases, reading the state topics, writing, rules in the service, the client
- [Interfaces](02-interfaces.md): REST API, SignalR hubs, Kafka topics and packages
- [Data model](03-data-model.md): ArcadeDB and PostgreSQL
- [Configuration](04-configuration.md): environment variables, settings, labels
- [Development](05-development.md): run locally, the server from the IDE, the standalone client, tests, troubleshooting
- [Query](06-query.md): the query language of the filtered graph
- [Memory](07-memory.md): what the process holds, the runtime settings
