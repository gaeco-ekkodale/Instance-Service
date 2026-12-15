// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { QueryClient } from '@tanstack/react-query'
import {
	InstanceService_Api_Dto_Graph as Graph,
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
	InstancesService,
} from '../../services/instance'
import { INSTANCE_QUERY_KEYS } from './useInstanceEdits'

/**
 * Keeps the graph of a use case up to date by what changed in it: the instances named are read
 * again with their relations (`graph/part`) and merged into the graph held, instead of reading the
 * whole graph. Everything unchanged keeps its object, so that views comparing by identity see
 * only what changed.
 */

/** The nodes that changed, as `GraphChanged` names them. */
export interface GraphChanges {
	/** Written, or a relation of theirs was written or deleted: read again with their relations. */
	upserted: readonly string[]
	/** Deleted, with their relations. */
	deleted: readonly string[]
}

/** The most instance IDs one `graph/part` request takes, as the server allows. */
const MAX_PART_IDS = 1000

/** The most instance IDs read in parts; with more, the whole graph is read again. */
export const MAX_CHANGED_IDS = 5000

/** The key of the graph of a use case, as useGetGraph reads it. */
const graphKey = (useCaseId: string) => ['nodesGraph', useCaseId] as const

const relationKey = (relation: InstanceRelation) =>
	`${relation.subjectId ?? ''}\n${relation.predicateUri ?? ''}\n${relation.objectId ?? ''}`

/** Equal in every field, a missing field being equal to null. */
const sameValues = <T extends object>(a: T, b: T) => {
	for (const key in a) if ((a[key] ?? null) !== (b[key] ?? null)) return false
	for (const key in b) if (!(key in a) && (b[key] ?? null) !== null) return false
	return true
}

/** Graphs mergeGraphPart returned, which keep every unchanged object already. */
const merged = new WeakSet<Graph>()

/**
 * The items read, each equal to one held as the one held; the list held when nothing changed. Looked
 * for at the same place first, where the server mostly keeps them, and by key only from where the
 * lists differ.
 */
const shareItems = <T extends object>(held: readonly T[], read: readonly T[], keyOf: (item: T) => string): T[] => {
	let byKey: Map<string, T> | undefined
	let same = held.length === read.length
	const items = read.map((item, at) => {
		if (at < held.length && sameValues(held[at], item)) return held[at]
		same = false
		byKey ??= new Map(held.map(heldItem => [keyOf(heldItem), heldItem]))
		const previous = byKey.get(keyOf(item))
		return previous && sameValues(previous, item) ? previous : item
	})
	return same ? (held as T[]) : items
}

/**
 * The structural sharing of the graph query: a graph read in full keeps every instance and relation
 * equal to one held, matched by ID rather than by place in the list, which the server does not keep,
 * and is the graph held when nothing changed. Views comparing by identity then take over only what
 * changed instead of the whole graph.
 *
 * @param held - The graph held, if any.
 * @param read - The graph read.
 */
export const shareGraph = (held: Graph | undefined, read: Graph): Graph => {
	if (!held || held === read || merged.has(read)) return read
	const instances = shareItems(held.instances ?? [], read.instances ?? [], instance => instance.id ?? '')
	const relations = shareItems(held.relations ?? [], read.relations ?? [], relationKey)
	return instances === held.instances && relations === held.relations ? held : { ...read, instances, relations }
}

/**
 * The graph with a part read again merged in: the changed instances replaced by those of the part,
 * or dropped when the part does not have them; the relations touching a changed instance replaced
 * by those of the part. An instance or relation equal to the one held keeps the object held, and a
 * graph in which nothing changed is returned as it is.
 *
 * @param graph - The graph held.
 * @param part - The changed instances read again, with every relation touching them.
 * @param changedIds - Every instance that changed: those read again and those deleted.
 */
export const mergeGraphPart = (graph: Graph, part: Graph, changedIds: ReadonlySet<string>): Graph => {
	let changed = false

	const fresh = new Map((part.instances ?? []).map(instance => [instance.id ?? '', instance]))
	const instances: Instance[] = []
	for (const instance of graph.instances ?? []) {
		const id = instance.id ?? ''
		if (!changedIds.has(id)) {
			instances.push(instance)
			continue
		}
		const next = fresh.get(id)
		fresh.delete(id)
		if (!next) changed = true
		else if (sameValues(instance, next)) instances.push(instance)
		else {
			instances.push(next)
			changed = true
		}
	}
	for (const next of fresh.values()) {
		instances.push(next)
		changed = true
	}

	const touches = (relation: InstanceRelation) =>
		changedIds.has(relation.subjectId ?? '') || changedIds.has(relation.objectId ?? '')
	const held = new Map<string, InstanceRelation>()
	const relations: InstanceRelation[] = []
	for (const relation of graph.relations ?? []) {
		if (touches(relation)) held.set(relationKey(relation), relation)
		else relations.push(relation)
	}
	const kept = new Set<string>()
	for (const relation of part.relations ?? []) {
		const key = relationKey(relation)
		if (kept.has(key)) continue
		kept.add(key)
		const previous = held.get(key)
		if (previous && sameValues(previous, relation)) relations.push(previous)
		else {
			relations.push(relation)
			changed = true
		}
	}
	if ([...held.keys()].some(key => !kept.has(key))) changed = true

	if (!changed) return graph
	const next = { ...graph, instances, relations }
	merged.add(next)
	return next
}

/** Per use case, the change being applied; the next one waits for it, so that parts land in order. */
const applying = new Map<string, Promise<void>>()

/**
 * Brings what changed into the graph of a use case: reads the upserted instances again and merges
 * them, drops the deleted ones, and refreshes the other queries that show instances. Reads the
 * whole graph again instead when there are more than MAX_CHANGED_IDS. A graph that is
 * not held is left alone; it is read in full once it is needed.
 *
 * @param queryClient - The query client holding the graph.
 * @param useCaseId - The use case.
 * @param changes - The nodes that changed.
 * @returns A promise that resolves once the graph holds the change.
 */
export const applyGraphChanges = (queryClient: QueryClient, useCaseId: string, changes: GraphChanges): Promise<void> => {
	const previous = applying.get(useCaseId) ?? Promise.resolve()
	const next = previous.then(() => apply(queryClient, useCaseId, changes))
	const settled = next.catch(() => undefined)
	applying.set(useCaseId, settled)
	void settled.then(() => {
		if (applying.get(useCaseId) === settled) applying.delete(useCaseId)
	})
	return next
}

const refreshOthers = (queryClient: QueryClient) =>
	Promise.all(
		INSTANCE_QUERY_KEYS.filter(key => key !== 'nodesGraph').map(key =>
			queryClient.invalidateQueries({ queryKey: [key] }, { cancelRefetch: false }),
		),
	)

const apply = async (queryClient: QueryClient, useCaseId: string, changes: GraphChanges) => {
	const deleted = new Set(changes.deleted)
	const upserted = [...new Set(changes.upserted)].filter(id => !deleted.has(id))
	const changedIds = new Set([...upserted, ...deleted])
	if (changedIds.size === 0) return

	const others = refreshOthers(queryClient)
	const key = graphKey(useCaseId)
	if (upserted.length > MAX_CHANGED_IDS) {
		await Promise.all([queryClient.invalidateQueries({ queryKey: key }, { cancelRefetch: false }), others])
		return
	}

	// A read of the whole graph under way may have started before the change; the part is read
	// after it, so that it lands last.
	const query = queryClient.getQueryCache().find<Graph>({ queryKey: key, exact: true })
	if (query?.state.fetchStatus === 'fetching') await query.promise?.catch(() => undefined)
	if (!queryClient.getQueryData<Graph>(key)) {
		await others
		return
	}

	const parts = await Promise.all(
		Array.from({ length: Math.ceil(upserted.length / MAX_PART_IDS) }, (_, at) =>
			InstancesService.getGraphPart(useCaseId, upserted.slice(at * MAX_PART_IDS, (at + 1) * MAX_PART_IDS)),
		),
	)
	const part: Graph = {
		instances: parts.flatMap(read => read.instances ?? []),
		relations: parts.flatMap(read => read.relations ?? []),
	}
	queryClient.setQueryData<Graph>(key, graph => (graph ? mergeGraphPart(graph, part, changedIds) : graph))
	await others
}
