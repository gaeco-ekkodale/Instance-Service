# Navigation view

The navigation view walks through the data one element at a time, the way you would walk through
a building: from the site to the building, to a storey, to a room and its doors. Choose
`Navigation` in the switch at the top. It opens on the element selected in the graph or the table.

## Start page

Without an element, the view starts with two tabs:

- **Favorites**: the classifications you marked with the star, and your bookmarks. Favorites and
  bookmarks are kept per user and use case in your browser.
- **Classifications**: every classification you may read in the use case, grouped by guideline,
  with the number of its elements. A click lists all its elements.

## An element and its tabs

The page of an element shows its name and classification, then the tab **Info** and one tab per
classification of related elements, e.g. `Door (12)`. Tabs of elements the element belongs to
(its parents, such as the storey of a room) come first and carry an arrow up; tabs of elements
that belong to it carry an arrow down. More than six tabs go under `More`; `+` offers the
classifications the ontology allows but that have no elements yet, to link or create one.

**Info** lists the values by property set. A value you may not read is not shown; a missing value
reads *not recorded*, and open mandatory fields are named at the top. Next to each value you see
where it comes from, e.g. `from app-excel-importer/Rooms.xlsx`, or `from core-instance` for a value entered
in this module.

## Lists

A tab lists the related elements, or all elements of a classification from the start page:

- search names and values, filter by any property you may read (the value lists show how often
  each value occurs), group by type or by a value list, and add columns;
- a click shows the element in the preview on the right, a double click or `Open` opens it;
- the bookmark icon keeps path, tab, filters and grouping as a bookmark.

Keyboard: arrow left and right switch tabs, arrow down or `Enter` enter the list, arrow up and down
move the preview, `Enter` opens, `Backspace` goes one step back.

The breadcrumb at the top shows the walk. Each step returns to it when clicked; its arrow lists
the siblings along the same relation, e.g. the other storeys of the building.

## Editing

All changes of a page form one draft, shown in the bar at the bottom with `Save` and `Discard`:

- `Edit` in the list or in Info edits values; with several rows selected, `Set value` writes one
  value into all of them;
- `Create` adds a new element already related to the element of the page;
- `Link` relates existing elements, by default those along the current path, optionally from the
  whole use case; `Unlink` removes relations;
- `Delete` deletes elements with their relations; those another source still delivers stay, see
  [Saving, Conflicts and Deleting](02-creating-and-editing.md#saving-conflicts-and-deleting).

`Save` sends what your rights allow. What could not be sent stays in the draft, marked with the
reason. Saved values are shown as pending until they are applied. Leaving the page with unsaved
changes asks whether to save, discard or stay.

While you change an element, it is locked for you for 15 minutes; every further change extends
the lock, and the bar shows how long it lasts. Others see who edits it and cannot change it in
this module meanwhile. An admin can release a lock. Changes from imports and other apps are not
held back by it: they meet yours in the event router, which merges them.
