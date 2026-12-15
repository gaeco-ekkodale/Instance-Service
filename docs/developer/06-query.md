# Filtering the graph with a query

`GET /{useCaseId}/Instances/filteredGraph?query=…` returns the part of a use case's graph that fits a
query in a small Cypher-like syntax (`CypherToLinqTranslator`). The client runs it when its URL
carries `textQuery=…`. The result is filtered by the caller's rights like every graph read.

A query has three clauses.

**`MATCH`** declares the variables: always the pattern `(a)-[r]->(b)`, nodes in round brackets,
the relation in square brackets. The arrow may point the other way, `(a)<-[r]-(b)`, and a node may
carry a label, `(instance:Instance)`.

**`WHERE`** filters with:

- `CONTAINS`, `STARTS WITH`, `ENDS WITH` on strings
- `=`, `!=`, `NOT EQUAL`
- `AND`, `OR`, `NOT`

**`RETURN`** lists the variables to return, separated by commas.

Nodes have `Id`, `Name`, `ClassificationId` and `Properties`; a property is `variable.Properties.Name`.
Relations have `SubjectId`, `ObjectId`, `PredicateUri` and `Label`. Strings are quoted with `'` or `"`; all
comparisons are of strings. A query fails if it reads a property that one of the filtered
instances does not have.

## Examples

Every instance a relation whose label contains `Building` points to:

```text
MATCH (a)-[r]->(b)
WHERE r.Label CONTAINS 'Building'
RETURN b
```

Every `Address` in Germany or Switzerland:

```text
MATCH (instance:Instance)-[r]->(b)
WHERE instance.ClassificationId CONTAINS 'Address'
   AND instance.Properties.Country = 'Deutschland'
   OR  instance.ClassificationId CONTAINS 'Address'
   AND instance.Properties.Country = 'Schweiz'
RETURN instance
```
