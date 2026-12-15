// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMemo } from 'react'
import { useGetRelations } from '../../../hooks'
import { InstanceService_Domain_Models_Navigation_RelationDirection as RelationDirection } from '../../../services/instance'
import { useClassificationCounts, useRelationCounts } from './navigationApi'
import { classTabKey, INFO_TAB } from './navigationState'
import type { Hierarchy } from './useHierarchy'

/** A relation the elements of a tab are reached by. */
export interface TabRelation {
	/** Stable key of relation and direction, e.g. for the relation filter of the list. */
	key: string
	predicateUri: string
	direction: RelationDirection
	/** The name of the relation, read from the element towards the listed one. */
	label: string
	/** How many related elements the user may read along it. */
	count: number
}

/** A tab of an element page: Info, or the related elements of one classification. */
export interface ElementTab {
	key: string
	kind: 'info' | 'class'
	label: string
	/** The related elements the user may read; undefined for Info. */
	count?: number
	/** For class tabs: the classification listed. */
	classificationId?: string
	/** For class tabs: every relation that leads from the element to the classification. */
	relations?: TabRelation[]
	/**
	 * For filled class tabs, the level of its elements in the hierarchy the graph view groups by:
	 * `partOf` one level up (the storey of a space), `contains` one level down (the spaces of a
	 * storey), `linked` beside it (the data points about it).
	 */
	group?: TabGroup
}

/** Where the elements of a tab stand relative to the element. */
export type TabGroup = 'partOf' | 'contains' | 'linked'

/** Without the hierarchy: elements reached only along outgoing relations count as contained. */
const onlyOutgoing = (relations: TabRelation[]) => {
	const used = relations.filter(relation => relation.count > 0)
	return used.length > 0 && used.every(relation => relation.direction !== RelationDirection.Incoming)
}

const lastSegment = (uri: string) => uri.split(/[/#]/).filter(Boolean).pop() ?? uri
export const tabRelationKey = (direction: RelationDirection, predicateUri: string) => `${direction}|${predicateUri}`

/**
 * The tabs of an element: Info, then one tab per classification of related elements, named after
 * the classification, whatever relation leads there. Classifications with related elements are
 * tabs; those the ontology allows but that have none yet are offered to link or create (`empty`).
 * The level above comes first, then the contained elements and the linked ones, each by number.
 */
export function useElementTabs(
	useCaseId: string | null,
	instanceId: string | null,
	classificationId: string | null,
	classificationName: (id: string) => string,
	hierarchy?: Hierarchy,
) {
	const { data: ontologyRelations, isLoading: ontologyLoading } = useGetRelations(classificationId ? encodeURIComponent(classificationId) : undefined)
	const { data: counts, isLoading: countsLoading } = useRelationCounts(useCaseId, instanceId)
	const { data: readableCounts } = useClassificationCounts(useCaseId)

	const { tabs, empty } = useMemo(() => {
		if (!classificationId) return { tabs: [] as ElementTab[], empty: [] as ElementTab[] }
		const readable = new Set((readableCounts ?? []).map(count => count.classificationId ?? ''))

		const byClass = new Map<string, ElementTab>()
		const add = (direction: RelationDirection, predicateUri: string, target: string, label?: string | null) => {
			if (!readable.has(target)) return undefined
			const tab = byClass.get(target) ?? {
				key: classTabKey(target),
				kind: 'class' as const,
				label: classificationName(target),
				classificationId: target,
				relations: [] as TabRelation[],
				count: 0,
			}
			const key = tabRelationKey(direction, predicateUri)
			if (!tab.relations!.some(relation => relation.key === key))
				tab.relations!.push({ key, predicateUri, direction, label: `${direction === RelationDirection.Incoming ? '← ' : ''}${label || lastSegment(predicateUri)}`, count: 0 })
			byClass.set(target, tab)
			return tab
		}

		for (const relation of ontologyRelations ?? []) {
			if (!relation.predicateId) continue
			if (relation.subjectId === classificationId && relation.objectId)
				add(RelationDirection.Outgoing, relation.predicateId, relation.objectId, relation.label)
			if (relation.objectId === classificationId && relation.subjectId)
				add(RelationDirection.Incoming, relation.predicateId, relation.subjectId, relation.label)
		}

		// Relations the data has although the ontology does not name them still count.
		for (const count of counts ?? []) {
			if (!count.predicateUri || !count.classificationId || !count.direction || !count.count) continue
			const tab = add(count.direction, count.predicateUri, count.classificationId, count.label)
			if (!tab) continue
			tab.count = (tab.count ?? 0) + count.count
			const relation = tab.relations!.find(candidate => candidate.key === tabRelationKey(count.direction!, count.predicateUri!))
			if (relation) relation.count += count.count
		}

		const children = hierarchy && instanceId ? hierarchy.childClassificationsOf(instanceId) : undefined
		const parent = hierarchy && instanceId ? hierarchy.parentOf(instanceId) : undefined
		const parentClassification = parent ? hierarchy?.classificationOf(parent.id) : undefined
		const all = [...byClass.values()]
		for (const tab of all)
			tab.group = tab.classificationId === parentClassification
				? 'partOf'
				: (children ? children.has(tab.classificationId!) : onlyOutgoing(tab.relations ?? []))
					? 'contains'
					: 'linked'
		const byNumber = (a: ElementTab, b: ElementTab) => (b.count ?? 0) - (a.count ?? 0) || a.label.localeCompare(b.label)
		const filled = all.filter(tab => (tab.count ?? 0) > 0)
		const inGroup = (group: TabGroup) => filled.filter(tab => tab.group === group).sort(byNumber)
		const unfilled = all.filter(tab => !tab.count).sort((a, b) => a.label.localeCompare(b.label))

		return {
			tabs: [{ key: INFO_TAB, kind: 'info' as const, label: 'Info' }, ...inGroup('partOf'), ...inGroup('contains'), ...inGroup('linked')],
			empty: unfilled,
		}
	}, [classificationId, instanceId, ontologyRelations, counts, readableCounts, classificationName, hierarchy])

	return { tabs, empty, isLoading: ontologyLoading || countsLoading }
}
