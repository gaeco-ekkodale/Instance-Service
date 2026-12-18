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
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
	InstanceService_Api_Dto_Metadata as Metadata,
	InstanceService_Api_Dto_Ontology_RelationDTO as OntologyRelation,
	InstanceService_Api_Dto_Request_CreateRelation as CreateRelation,
	InstancesService,
	OntologyService,
} from '../../../../services/instance'
import {
	INSTANCE_NAME_FIELD,
	INSTANCE_QUERY_KEYS,
	type InstanceChanges,
	loadedVersion,
	sendInstancesChanges,
} from '../../../instances/useInstanceEdits'
import { hasWriteAccess } from '../../../../utils/relationRights'
import { endTakes, takesAnyClass } from '../../../../utils/ontologyClasses'
import { truncateUri } from '../utils/nodeStyle'
import type { StillGraph } from './stillGraph'
import type { HistoryStep } from './useStillHistory'
import { forgetRelationCreate } from '../../../instanceEditor/hooks'
import { graphWrites } from '../../../graphWrites/graphWrites'
import { deleteRelationTracked } from '../../../graphWrites/trackedWrites'

/**
 * What the workspace of the graph asks of the server: the existing endpoints, called for several
 * instances at once. Writes are recorded by the server and applied by the event router later
 * (see graphWrites); they arrive in the graph with the change notification.
 */

/** Instances loaded and changed at most at once, for editing together and deleting. */
export const MAX_BATCH = 200

/** The metadata of the instances, with their properties and values, in one request. */
export const loadMetadata = async (useCaseId: string, instanceIds: readonly string[]) =>
	instanceIds.length === 0 ? [] : InstancesService.getInstancesMetadata(useCaseId, [...instanceIds])

/** How often, and how far apart, the metadata of instances still being created is read again. */
const CREATED_RETRIES = 10
const CREATED_RETRY_MS = 1000

/**
 * The metadata of the instances, waiting a while for those whose create is still being applied:
 * an instance is named on the canvas right after it was placed, before the server has it.
 */
const loadMetadataOfCreated = async (useCaseId: string, instanceIds: readonly string[]) => {
	const found = new Map((await loadMetadata(useCaseId, instanceIds)).map(entry => [entry.id ?? '', entry]))
	for (let attempt = 0; attempt < CREATED_RETRIES; attempt++) {
		const applying = graphWrites.getSnapshot().applying
		const waiting = instanceIds.filter(id => !found.has(id) && applying.has(id))
		if (waiting.length === 0) break
		await new Promise(resolve => setTimeout(resolve, CREATED_RETRY_MS))
		const read = await loadMetadata(useCaseId, waiting)
		read.forEach(entry => found.set(entry.id ?? '', entry))
	}
	return found
}

/** Refreshes everything that shows instance values, and waits for the graph to arrive. */
export const refreshInstances = (queryClient: QueryClient) =>
	Promise.all(INSTANCE_QUERY_KEYS.map(key => queryClient.invalidateQueries({ queryKey: [key] })))

/** Values per instance and field; the name under INSTANCE_NAME_FIELD. */
export type FieldValues = Map<string, Record<string, string>>

const valueOf = (metadata: Metadata, field: string) =>
	field === INSTANCE_NAME_FIELD ? (metadata.name ?? '') : (metadata.properties?.find(p => p.name === field)?.value ?? '')

/**
 * Writes the fields of each instance, only those, based on the version the graph shows, as one
 * change batch: the event router applies all or none. Returns the values the fields had before, for
 * undoing, and the instances that could not be sent.
 */
export const writeFields = async (queryClient: QueryClient, useCaseId: string, changes: FieldValues) => {
	const ids = [...changes.keys()]
	const metadata = await loadMetadataOfCreated(useCaseId, ids)
	const previous: FieldValues = new Map()
	const edits: InstanceChanges[] = []
	const missing: string[] = []
	for (const id of ids) {
		const current = metadata.get(id)
		const fields = changes.get(id)!
		if (!current) {
			missing.push(id)
			continue
		}
		previous.set(id, Object.fromEntries(Object.keys(fields).map(field => [field, valueOf(current, field)])))
		edits.push({ instanceId: id, changes: fields, version: loadedVersion(queryClient, id) ?? current.version ?? undefined })
	}
	const failed = [...missing, ...(await sendInstancesChanges(useCaseId, edits)).failed]
	failed.forEach(id => previous.delete(id))
	return { previous, failed }
}

/*
 * Steps of the history are made here, outside the component: a step holds only what it is given,
 * not the instances and relations of the render it was made in.
 */

/** Writes changed fields; undone, the values they had before. */
export const fieldsStep = (queryClient: QueryClient, useCaseId: string, before: FieldValues, after: FieldValues): HistoryStep => {
	const write = async (values: FieldValues) => {
		const { failed } = await writeFields(queryClient, useCaseId, values)
		if (failed.length > 0) throw new Error('Not all were written')
	}
	return { label: `Edit of ${before.size.toLocaleString()} instances`, undo: () => write(before), redo: () => write(after) }
}

/**
 * Shows the new name at once and writes it; shows the name it had again when it cannot be sent.
 * When the event router does not apply it, the node read again shows the name in effect. Returns the
 * name the server had before.
 */
export const writeName = async (
	still: Pick<StillGraph, 'rename'>,
	queryClient: QueryClient,
	useCaseId: string,
	instanceId: string,
	shown: string,
	name: string,
) => {
	still.rename(instanceId, name)
	try {
		const { previous, failed } = await writeFields(queryClient, useCaseId, new Map([[instanceId, { [INSTANCE_NAME_FIELD]: name }]]))
		if (failed.length > 0) throw new Error('Not written')
		return previous.get(instanceId)?.[INSTANCE_NAME_FIELD] ?? shown
	} catch (error) {
		still.rename(instanceId, shown)
		throw error
	}
}

export const renameStep = (
	still: Pick<StillGraph, 'rename'>,
	queryClient: QueryClient,
	useCaseId: string,
	instanceId: string,
	before: string,
	after: string,
): HistoryStep => ({
	label: 'Rename',
	undo: async () => void (await writeName(still, queryClient, useCaseId, instanceId, after, before)),
	redo: async () => void (await writeName(still, queryClient, useCaseId, instanceId, before, after)),
})

/**
 * Creates the relation when redone, through a create mutation that shows it at once (see
 * optimisticCreates); removes it when undone. Both are based on the version of the subject the
 * graph shows.
 */
export const relationStep = (
	queryClient: QueryClient,
	useCaseId: string,
	choice: RelationChoice,
	create: (relation: CreateRelation) => Promise<unknown>,
): HistoryStep => {
	const { subjectId, objectId, predicateUri, label } = choice
	const relation = { subjectId, objectId, predicateUri }
	return {
		label: `Relation "${label}"`,
		undo: async () => {
			await deleteRelationTracked(useCaseId, relation, loadedVersion(queryClient, subjectId))
			forgetRelationCreate(queryClient, useCaseId, relation)
		},
		redo: async () => void (await create({ ...relation, subjectVersion: loadedVersion(queryClient, subjectId) })),
	}
}

/** Whether an instance may be deleted: it is writable and holds no read-only value. */
export const canDeleteInstance = (instance: Instance | undefined, metadata: Metadata | undefined) =>
	hasWriteAccess(instance) && !!metadata && !metadata.properties?.some(p => p.isReadOnly === true && !!p.value)


/** The relations the ontology knows for a class, cached like the canvas view caches them. */
export const ontologyRelationsOf = (queryClient: QueryClient, classificationId: string) => {
	const encoded = encodeURIComponent(classificationId)
	return queryClient.fetchQuery({
		queryKey: ['possibleRelations', encoded],
		queryFn: () => OntologyService.getRelations(encoded),
		staleTime: 5 * 60 * 1000,
	})
}

/** Whether a relation from this class may end at a class, by the ontology. */
export const connectableClasses = (relations: readonly OntologyRelation[], classificationId: string) => {
	const ids = new Set<string>()
	relations.forEach(relation => {
		if (relation.subjectId === classificationId && relation.objectId) ids.add(relation.objectId)
		if (relation.objectId === classificationId && relation.subjectId) ids.add(relation.subjectId)
	})
	const any = [...ids].some(takesAnyClass)
	return (other: string) => any || ids.has(other)
}

export interface RelationChoice {
	subjectId: string
	objectId: string
	predicateUri: string
	label: string
	/** Whether this relation exists already. */
	exists: boolean
}

/** The relations the ontology allows between two instances, either way round. */
export const relationChoices = (
	ontology: readonly OntologyRelation[],
	source: Instance,
	target: Instance,
	existing: readonly InstanceRelation[],
): RelationChoice[] => {
	const choices = new Map<string, RelationChoice>()
	const add = (subject: Instance, object: Instance) =>
		ontology.forEach(relation => {
			if (!endTakes(relation.subjectId, subject.classificationId) || !endTakes(relation.objectId, object.classificationId)) return
			if (!relation.predicateId || !subject.id || !object.id) return
			const key = `${subject.id}|${relation.predicateId}|${object.id}`
			if (choices.has(key)) return
			choices.set(key, {
				subjectId: subject.id,
				objectId: object.id,
				predicateUri: relation.predicateId,
				label: relation.label || truncateUri(relation.predicateId),
				exists: existing.some(
					r => r.subjectId === subject.id && r.objectId === object.id && r.predicateUri === relation.predicateId,
				),
			})
		})
	add(source, target)
	add(target, source)
	return [...choices.values()]
}
