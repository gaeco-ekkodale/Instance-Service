# Creating and editing

## Create a Node

First, select a Use Case using the Use Case Dropdown.

The dropdown lists only the use cases assigned to this app (`core-instance`) in PlatformConfig in which one of your user groups has an access right. If it lists none, an admin assigns a use case to the app in PlatformConfig, or grants your user groups rights in one. Choose one, ideally with at least one property of a classification set to `write`.

With a UseCase selected, its part of the graph is loaded. A UseCase that has no data yet says so,
and points at the control that creates the first instance.

If the canvas stays empty although instances exist, the access rights of your user group are what
decides that — see [Nodes with Different Access Rights](01-basics.md#nodes-with-different-access-rights).

In the graph, choose **Create**, the first of the tools on the left, or press `N`, and click an empty spot. A menu opens there with the classes to add, one group per guideline, so that classes of the same name in different guidelines stay apart; the classes added last come first. It offers **only** the classes your user group has write access to in this UseCase — which is why the [Access Rights](https://github.com/gaeco-ekkodale/Access-Service) step is a prerequisite rather than an optional refinement. Type to search, move with the arrow keys and press `Enter`, or click a class.

The instance appears at once where you clicked, the view zooms in on it, and its name is typed right on it: `Enter` keeps the name, `Esc` keeps the name of its class. The panel at the top right shows it to be filled in. Click the next empty spot for the next one. The view still moves while creating: drag an empty spot, scroll to zoom; drag an instance to move it. `V` or a second `Esc` leaves the Create tool. Should the server refuse an instance, it disappears again and a message says so.

In the table, the `+` in the toolbar creates an instance through a dialog.

## Interact with Nodes

Hover over an instance to see its name and class; drag it to move it. Click it to select it and see its properties and relations in the panel at the top right, see [The instance panel](03-the-graph.md#the-instance-panel).

### Create Relations

In the Create tool, click the instance a relation starts from. A line follows the pointer, and every instance it may be related to, by the ontology and your access rights, turns orange. Then:

- Click an orange instance to choose the relation from what the ontology allows between the two, either way round; relations that exist already are greyed out.
- Or click an empty spot: the menu of what to add lists only the classes the ontology relates to the first instance, once per relation (`→ aggregates` points away from the first instance, `← aggregates` towards it). The one you pick is created there, related to the first one, and named on the canvas.

Click the first instance again or press `Esc` to stop drawing. A click on a line adds further relations between the two instances it joins, see [Click a relation](03-the-graph.md#click-a-relation).

### Delete Relations

Click the line between two instances and choose `Remove` next to the relation, or remove it in the Relations tab of the panel; see [Click a relation](03-the-graph.md#click-a-relation). Deleting an instance deletes all its relations with it.

Refer to this section for more information: ([Nodes with Different Access Rights](01-basics.md#nodes-with-different-access-rights)).

### Update Information

To update information, click an instance in the graph: the panel at the top right shows its properties, as described under [The instance panel](03-the-graph.md#the-instance-panel). In the table, double-click a cell or open the instance. Changes are collected until you click `Save` at the top.

Refer to this section for more information: ([Nodes with Different Access Rights](01-basics.md#nodes-with-different-access-rights)).

## Saving, Conflicts and Deleting

Saved changes are applied by the platform's event router, which keeps one data state for all departments. A saved instance is marked as *being applied* until the change has arrived in the graph, usually within a second or two.

- **Conflict**: if someone else, or an import, changed the same value after you opened the instance, that value keeps what they set, and the conflict is resolved in the event router; the rest of your change is applied.
- **Refused**: if the router refuses a change, e.g. because the use case does not release the classification, the instance shows what is in effect once the mark ends; the reasons are in the event router.
- **Delete**: `Delete` asks first, then deletes the instance with all its relations, for good. It cannot be undone. If another source still delivers the instance, e.g. an import, it stays: a notice says so and names the source where it is known. Delete it there, e.g. remove it from the import. An import that delivers a deleted instance again brings it back as a new instance.
- **Archive**: archived instances stay hidden from the graph, the tables and the search, and keep their values. This app does not archive; the archive button in the header lists the archived instances with who archived them, and *Restore* brings back one archived here. Restoring one another application archived by hand leaves it archived, with a conflict in the event router. An instance no import delivers any more returns when an import delivers it again.
