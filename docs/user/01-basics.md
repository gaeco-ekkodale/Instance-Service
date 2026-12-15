# Basics

## The Toolbar

Everything that is not the canvas itself sits in one bar at the top: the name of the module, the UseCase selector, the switch
between the graph, the table and the navigation view, the controls of the
graph on the right — search, `Group`, `Colour` and `Filter` — and `Save` and `Discard` for the
changes not saved yet.

The graph's controls are offered while the graph is shown — the table filters itself.

## Instances

A node of the graph is an *instance* of a classification of the guidelines.

When no guideline defines a classification any more, e.g. because its guideline was deleted, its instances are kept but hidden: nobody sees or edits them until a guideline defines the classification again, and then they are back with all their values and relations. Only an admin can delete them for good.

## Relations

Relations are offered as the ontologies allow them between the classes of two instances.
A relation always connects two different nodes; a node cannot be related to itself.

## Nodes with Different Access Rights

Instances are coloured by your access rights:

- **Green** indicates `FullControl`:
  - The node can be edited fully.
  - Its relations can be created and removed, and it can be deleted.

- **Yellow** indicates `ReadWrite`:
  - The node data can be edited.
  - Relation management and deletion are not available.

- **Red** indicates `ReadOnly`:
  - The node can be viewed, but not edited.
  - Relation management and deletion are not available.

- **Very light nodes** indicate that no relevant access rights are available for the current user.

## The Built-in Tour

The help button replays the module's own walkthrough at any time — finding your way on the graph,
its controls, creating instances, drawing relationships, moving and arranging, the table, and what
to check when something is not offered.
