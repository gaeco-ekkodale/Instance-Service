# Instance Service

Shows and edits the building data of a use case: nodes, their properties and their relations, as a
graph, a table and a navigation view. Reads the graph from the event router and sends every edit to
its inbox.

- **instance-server**: the API, reached through Traefik at `INSTANCE_SERVER_HOSTNAME`.
- **instance-client**: the App *Instances* in the menu, mounted at `MOUNT_ROUTE`.
- **instance-properties-viewer**: the viewer *Properties* in the viewer bar: name, properties and
  relations of the selected instance, edited and saved there. Same image as `instance-client`.
- **instance-postgres**: PostgreSQL for values, memberships, projections and the outbox.
- **instance-arcadedb**: ArcadeDB with the Gremlin server, for vertices and edges.

After the install, an admin assigns use cases to the app `core-instance` (Platform Config) and gives
user groups rights on classifications in them (Access rights). The role `admin` of the client
`core-instance` may see deactivated classifications and delete their instances.
