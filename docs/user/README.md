# Instances

The Instance client shows the building data of a use case: instances of the classifications of the
guidelines, related as the ontologies allow, e.g. a portfolio with its buildings, storeys, rooms,
doors and equipment. It shows them as a graph, a table and a navigation view. What you see and change
is decided by the access rights of your user groups in the use case.

Before data can be worked on, an admin uploads guidelines and ontologies, creates a use case,
assigns it to the app `core-instance` and grants rights; see the platform's
[user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user).

- [Basics](01-basics.md): the toolbar, instances, relations, the colours of the access rights, the built-in tour
- [Creating and editing](02-creating-and-editing.md): creating nodes and relations, updating, saving, conflicts, deleting
- [The graph](03-the-graph.md): grouping, colours, tools and keys, selecting, the instance panel, search and filter
- [Table view](04-table-view.md): properties as columns, editing, filtering, exporting
- [Navigation view](05-navigation-view.md): walking through the data element by element, lists, editing, locks
- [Viewers of other apps](06-viewers.md): viewers in the PluginHost's viewer bar

## Related documentation

- [Filtering the graph with a query](../developer/06-query.md)
- [PlatformConfig](https://github.com/gaeco-ekkodale/PlatformConfig): the guidelines and ontologies
  that decide what can exist and what can be connected, and the use cases assigned to the app
- [Access-Service](https://github.com/gaeco-ekkodale/Access-Service): which classifications and
  properties are offered here
