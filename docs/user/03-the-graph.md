# The graph

The graph shows every instance of the use case at once, how many instances and relations there are written at its top left, each in a place of its own that stays where it is, like a whiteboard. Zoom out to take in the whole use case, zoom in to work on single instances: they grow as you come closer, their names appear once they fit - inside the instance once it is large enough - and relations get their names and arrow heads that show which way they point. A relation that exists both ways gets a head at both ends. Up close, an instance turns into a card with its class, its name, up to three of its values, the number of its relations, and how many of its properties are filled in, as a bar with the count. The values are the first ones filled in that fit a card; identifiers such as GUIDs are left out. They are read for the cards in view only, a moment after the view stops. Double-click zooms in step by step until the instance under the pointer is a card.

The graph's controls sit on the right of the header; each opens a menu, and every menu of the graph works the same way: type to search where there is a search, the arrow keys to move, `Enter` to choose, `Esc` or a click elsewhere to close.

- **Group** decides what lies together, drawn as circles with their names (keys `1`, `2`, `3`):
  - **Hierarchy**: what holds what - the spaces of a storey around it, the storeys of a building around that, the buildings of a portfolio around those. What holds what is read from how the instances are related, whatever the relations are called: an instance related to several of a class, each related only to it, holds them; of two instances related one to one, the one related to more classes is above. Everything at the top that holds something is a circle with its name, however small, so that a single building next to a portfolio of thousands is seen; within it, everything holding at least ten instances is a circle too, unless it holds nearly all of the circle around it. The outermost circles are dashed, and circles within them appear as you come closer. Instances with nothing above or below them share one circle per class. Circles grow with what you create or relate while the graph is open: a room related to a building lies in the building's circle, and a building with its first rooms gets a circle of its own; nothing else moves. A circle moves with the instance at its top when that is dragged, and disappears when everything in it is hidden; the number next to its name counts what is shown.
  - **Class**: one circle per class. Far out, every class is a bubble with its number of instances, and one line per pair of classes tells how many relations there are between them. Relations between classes are drawn only for a selected instance.
  - **Guideline**: one circle per guideline, its classes inside.
- **Colour** by access rights, as described under [Nodes with Different Access Rights](01-basics.md#nodes-with-different-access-rights), by class, or by guideline, so that classes of the same name in different guidelines are told apart; coloured by guideline, the panel shows each guideline's colour next to its name.
- **Size**, in the `Colour` menu, by the layout, or by **Relations**: instances with many relations grow, those with few shrink. Nothing moves when the size changes.
- **Search** (`Ctrl+K`) finds instances and classes by name, see [Search for Nodes](#search-for-nodes); **Filter** hides access rights and classes, see [Filter the Graph](#filter-the-graph).
- **Zoom** in and out, **Fit** (`F`), which shows everything, and **Arrange everything anew** sit at the bottom left. Arranging lays everything out anew for everyone looking at the use case in that grouping, and gives up the places set by hand; it is offered to those who may write in the use case. Instances added while the graph is open, as by an import, are only put next to what they are related to; once they are many, the button is highlighted. It is in the `Group` menu too.

## Tools

The tools run down the left edge of the canvas; each has a key:

| Tool | Key | Dragging … |
| --- | --- | --- |
| Select | `V` | an instance moves it; on an empty spot moves the view; with `Shift` held draws a lasso |
| Pan | `H` | anywhere moves the view |
| Lasso | `L` | draws a line round the instances to select |
| Create | `N` | an instance moves it, on an empty spot moves the view; a click creates or relates, see [Create a Node](02-creating-and-editing.md#create-a-node) |

Below the tools, **Undo** (`Ctrl+Z`) and **Redo** (`Ctrl+Y`) take back moves, renames, new relations and edits made together. The history lasts as long as the graph is open; deleting cannot be undone, see [Saving, Conflicts and Deleting](02-creating-and-editing.md#saving-conflicts-and-deleting).

Keys of the graph:

| Key | Does |
| --- | --- |
| `V` `H` `L` `N` | Select, Pan, Lasso, Create |
| `Space` held | moves the view in any tool |
| `Enter` | renames the selected instance |
| `R` | starts a relation from the selected instance, in Create |
| `Delete` | deletes the selection, after asking |
| `Ctrl+Z` / `Ctrl+Y` | undo, redo |
| `Ctrl+K` | search instances and classes |
| `F` | shows everything |
| `1` `2` `3` | group by hierarchy, class, guideline |
| `Esc` | closes a menu, stops a relation, leaves Create, then clears the selection |

## Select instances

Click an instance to select it and light up its neighbours; everything else fades. The panel at the top right shows it, see below. `Shift`-click adds an instance to the selection or takes it out again. Draw a lasso to select every instance whose centre lies inside it; with `Shift` held, the lasso adds to the selection. Click an empty spot or press `Esc` to let everything shine again. Right-click an instance to delete it or to show its neighbours.

Drag an instance to move it. Grouped by hierarchy, everything it holds moves with it: a storey takes its spaces along. An instance holding nearly all of what the one above it holds moves that one too, as they share one circle: dragging the IFC model of a building moves the building with its address and certificates. Where you drop an instance is saved for the use case, one place per grouping, and everyone who opens it sees it there; others looking at it at the same time see it move there once you let go. Instances added since, as by an import, are put next to what they are related to, and kept there too. Moving needs the right to write in the use case; with read rights only, the places can be looked at but not changed. Undoing and redoing a move save the place they lead to.

## The instance panel

The panel floats at the top right of the graph while instances are selected: with one, it shows that instance; with several, the properties they have in common (see below). Hiding access rights and classes is done with `Filter` in the header. The arrow in its header collapses it to free the graph beneath, `Esc` or the cross closes it. While the help is open, the panel stays collapsed.

For one instance, the panel has two tabs:

- **Properties**: the name, then one group per property set, closed at first, with how many of its properties have a value; a complete set turns green. Above them, how many of all properties are filled. `All`, `Editable` and `Empty` list every property, only those you may change, or only those without a value; a property you fill stays listed until you choose again. The search opens the sets with matching properties; the arrows next to it open or close all sets. A lock marks what you may only read. Values you change are marked until they are saved with `Save` at the top, and `Reset` at the bottom drops them; `Delete` deletes the instance after asking. While a saved change is applied, the panel marks the instance *Being applied*.
- **Relations**: the instances it is related to, by direction and relation. Click one to select it and bring it into view; the crossed link next to it removes that relation. With many, the search narrows them down.

## Click a relation

Click a line between two instances to see the relations it stands for: one line joins two instances however many relations there are between them, either way round. The line is marked, and a list where you clicked names both instances and every relation, the arrow pointing from the instance it starts at. `Remove` takes one of them away, and the message that follows offers `Undo`, as `Ctrl+Z` does; `Add another relation between them` offers what the ontology allows besides. Where you may change neither instance, the list only shows. If the selected instance is one end of the line, its Relations tab marks the relations to the other end. Lines are clicked once you are close enough to tell instances apart.

## Rename an instance

Double-click a card, or select an instance and press `Enter`, to type its name right on the canvas. `Enter` saves the name, `Esc` keeps the old one. Instances you may only read cannot be renamed.

## Relate two instances

Relations are drawn with the Create tool: click one instance, then another, as described under [Create Relations](02-creating-and-editing.md#create-relations).

## Work on many instances at once

With more than one instance selected, the panel shows how many they are and the properties they all have, grouped and filtered as for one instance. When they belong to several classes, a chip per class selects only those.

- Where their values differ, a field shows `Mixed`. Only the fields you change are written, with `Apply`, to every selected instance that may take them; locked fields cannot be changed on any of them, and the panel says when a field may be changed on only part of them. `Ctrl+Z` takes the change back. At most 200 instances are loaded and changed at once; the panel says so when more are selected.
- **Delete** asks before deleting the instances with all their relations. Instances you may not delete - without write access, or holding read-only values - stay, and the dialog tells how many. At most 200 are deleted at once. `Delete` on the keyboard does the same. Instances another source still delivers stay; see [Saving, Conflicts and Deleting](02-creating-and-editing.md#saving-conflicts-and-deleting).

## Create instances

Choose Create in the tools on the left, or press `N`, as described under [Create a Node](02-creating-and-editing.md#create-a-node). A new instance or relation shows on the graph as soon as you create it, before the server has saved it.

## The instance menu

Right-click an instance for its menu: `Rename` types its name on it, `Relate to…` starts a relation from it in the Create tool, `Show neighbours` selects it and brings it into view with the instances it is related to, and `Delete` asks before deleting it with all its relations; instances you may not change or that hold read-only values stay.

## Search for Nodes

Click the search in the header, or press `Ctrl+K`, and type two letters or more of a name. The list below the field shows the instances of that name, the largest on the graph first, with their class and guideline, and the classes; the arrow keys and `Enter` choose: choose an instance to jump to it, selected, or a class to select all of its shown instances.

## Filter the Graph

`Filter` in the header lists the access rights and the classes, the classes grouped by guideline, each with how many instances it has. Click one to hide its instances or show them again; the button tells how many are hidden, and `Show all` shows everything again. Circles in which nothing is shown any more disappear.
