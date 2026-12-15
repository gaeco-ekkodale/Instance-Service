// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useState } from 'react'
import {
	InstanceService_Domain_Models_Navigation_RelationDirection as RelationDirection,
	type InstanceService_Api_Dto_Graph as Graph,
} from '../../../services/instance'
import type { HierarchyRequest, HierarchyResponse } from './hierarchy.worker'
import HierarchyWorker from './hierarchy.worker?worker&inline'

/** Where an instance hangs: the instance above it and the relation from there to it. */
export interface HierarchyParent {
	id: string
	predicateUri: string
	/** Read from the parent: outgoing when the parent is the subject of the relation. */
	direction: RelationDirection
	label: string
}

/** The hierarchy the graph view groups by (see stillHierarchy), for the path of the navigation view. */
export interface Hierarchy {
	parentOf: (instanceId: string) => HierarchyParent | undefined
	classificationOf: (instanceId: string) => string | undefined
	/** The classifications of the instances that hang under the instance. */
	childClassificationsOf: (instanceId: string) => ReadonlySet<string>
	/** How many instances hang directly under the instance. */
	childCountOf: (instanceId: string) => number
}

/** Worked out once per graph read; the graph keeps its identity while nothing changed (see shareGraph). */
const cache = new WeakMap<Graph, Hierarchy>()

const lastSegment = (uri: string) => uri.split(/[/#]/).filter(Boolean).pop() ?? uri

const toRequest = (graph: Graph): HierarchyRequest => {
	const instances = graph.instances ?? []
	const ids = instances.map(instance => instance.id ?? '')
	const index = new Map(ids.map((id, at) => [id, at]))
	const predicateUris: string[] = []
	const predicateIndex = new Map<string, number>()
	const subjects: number[] = []
	const objects: number[] = []
	const predicates: number[] = []
	for (const relation of graph.relations ?? []) {
		const subject = relation.subjectId ? index.get(relation.subjectId) : undefined
		const object = relation.objectId ? index.get(relation.objectId) : undefined
		if (subject === undefined || object === undefined) continue
		const uri = relation.predicateUri ?? ''
		let predicate = predicateIndex.get(uri)
		if (predicate === undefined) {
			predicate = predicateUris.length
			predicateIndex.set(uri, predicate)
			predicateUris.push(uri)
		}
		subjects.push(subject)
		objects.push(object)
		predicates.push(predicate)
	}
	return {
		ids,
		classKeys: instances.map(instance => instance.classificationId ?? instance.classificationName ?? ''),
		subjects: Int32Array.from(subjects),
		objects: Int32Array.from(objects),
		predicates: Int32Array.from(predicates),
		predicateUris,
	}
}

const toHierarchy = (graph: Graph, request: HierarchyRequest, { parents, via }: HierarchyResponse): Hierarchy => {
	const { ids, subjects, predicates, predicateUris } = request
	const instances = graph.instances ?? []
	const relations = graph.relations ?? []
	const index = new Map(ids.map((id, at) => [id, at]))
	// The labels of the predicates, as the service resolved them.
	const labels = new Map(relations.flatMap(relation => (relation.predicateUri && relation.label ? [[relation.predicateUri, relation.label] as const] : [])))
	// Worked out on the first question: one pass over all instances.
	let childClassifications: Map<string, Set<string>> | undefined
	let childCounts: Int32Array | undefined
	const none: ReadonlySet<string> = new Set()
	return {
		parentOf: instanceId => {
			const at = index.get(instanceId)
			if (at === undefined || parents[at] < 0) return undefined
			const parent = parents[at]
			const relation = via[at]
			const predicateUri = relation < 0 ? '' : predicateUris[predicates[relation]]
			const direction = relation >= 0 && subjects[relation] === parent ? RelationDirection.Outgoing : RelationDirection.Incoming
			const label = labels.get(predicateUri) || lastSegment(predicateUri)
			return { id: ids[parent], predicateUri, direction, label: `${direction === RelationDirection.Incoming ? '← ' : ''}${label}` }
		},
		classificationOf: instanceId => {
			const at = index.get(instanceId)
			return at === undefined ? undefined : (instances[at]?.classificationId ?? undefined)
		},
		childClassificationsOf: instanceId => {
			if (!childClassifications) {
				childClassifications = new Map()
				parents.forEach((parent, at) => {
					const classificationId = instances[at]?.classificationId
					if (parent < 0 || !classificationId) return
					const parentId = ids[parent]
					const set = childClassifications!.get(parentId) ?? new Set<string>()
					set.add(classificationId)
					childClassifications!.set(parentId, set)
				})
			}
			return childClassifications.get(instanceId) ?? none
		},
		childCountOf: instanceId => {
			if (!childCounts) {
				const counts = new Int32Array(ids.length)
				parents.forEach(parent => {
					if (parent >= 0) counts[parent]++
				})
				childCounts = counts
			}
			const at = index.get(instanceId)
			return at === undefined ? 0 : childCounts[at]
		},
	}
}

/**
 * The hierarchy of the graph, worked out in a worker; undefined until the graph is read and the first
 * hierarchy is known. While a changed graph is worked out, the previous hierarchy stays.
 */
export function useHierarchy(graph: Graph | undefined): Hierarchy | undefined {
	const [state, setState] = useState<{ graph: Graph; hierarchy: Hierarchy } | undefined>(() =>
		graph && cache.has(graph) ? { graph, hierarchy: cache.get(graph)! } : undefined,
	)
	const known = graph ? cache.get(graph) : undefined
	if (graph && known && state?.graph !== graph) setState({ graph, hierarchy: known })

	useEffect(() => {
		if (!graph?.instances || cache.has(graph)) return
		const worker = new HierarchyWorker()
		const request = toRequest(graph)
		worker.onmessage = (event: MessageEvent<HierarchyResponse>) => {
			const hierarchy = toHierarchy(graph, request, event.data)
			cache.set(graph, hierarchy)
			setState({ graph, hierarchy })
			worker.terminate()
		}
		// Copied rather than transferred: the relations are read again for the path.
		worker.postMessage(request)
		return () => worker.terminate()
	}, [graph])

	return state?.hierarchy
}
