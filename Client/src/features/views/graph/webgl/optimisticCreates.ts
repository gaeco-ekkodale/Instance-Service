// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useMemo } from 'react'
import { Mutation, MutationStatus, useMutationState, useQueryClient } from '@tanstack/react-query'
import {
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
	InstanceService_Api_Dto_Request_CreateInstance as CreateInstance,
	InstanceService_Api_Dto_Request_CreateRelation as CreateRelation,
	InstanceService_Domain_Models_Enums_Accessibility as Accessibility,
	InstanceService_Domain_Models_Enums_Direction as Direction,
} from '../../../../services/instance'
import { createInstanceKey, createRelationKey } from '../../../instanceEditor/hooks'

/**
 * Instances and relations being created are shown at once, before the server has them: read from
 * the mutations that create them, until the graph from the server holds them. An instance is drawn
 * above the graph until the server has given it an id, and only then put into it. A create that
 * fails, or that the event router does not apply, leaves the graph again. Once the server's graph holds what was created, its mutation is taken
 * out of the cache, so that it is never shown in place of the server's data again.
 */

interface Create<T> {
	mutation: Mutation<unknown, unknown, unknown>
	status: MutationStatus
	variables: T | undefined
	data: unknown
}

const shown = (status: MutationStatus) => status === 'pending' || status === 'success'

/** The id an instance is drawn under until the server has given it one. */
const standInId = (mutation: Mutation<unknown, unknown, unknown>) => `creating:${mutation.mutationId}`

const sameRelation = (a: InstanceRelation, b: CreateRelation) =>
	a.subjectId === b.subjectId && a.objectId === b.objectId && a.predicateUri === b.predicateUri

export interface OptimisticGraph {
	/** The server's instances and relations, with what was created and is not among them yet. */
	instances: readonly Instance[]
	relations: readonly InstanceRelation[]
	/** Instances without an id from the server yet, with their relations, under stand-in ids. */
	creating: { instances: readonly Instance[]; relations: readonly InstanceRelation[] }
	/** Instances the server has just named, by their id, with the stand-in id they were drawn under. */
	standIns: ReadonlyMap<string, string>
}

export const useOptimisticCreates = (
	useCaseId: string,
	instances: readonly Instance[],
	relations: readonly InstanceRelation[],
): OptimisticGraph => {
	const queryClient = useQueryClient()
	const select = <T,>(mutation: Mutation<unknown, unknown, unknown>): Create<T> => ({
		mutation,
		status: mutation.state.status,
		variables: mutation.state.variables as T | undefined,
		data: mutation.state.data,
	})
	const instanceCreates = useMutationState({ filters: { mutationKey: createInstanceKey(useCaseId) }, select: select<CreateInstance> })
	const relationCreates = useMutationState({ filters: { mutationKey: createRelationKey(useCaseId) }, select: select<CreateRelation> })

	const { graph, confirmed } = useMemo(() => {
		const done: Mutation<unknown, unknown, unknown>[] = []
		const extraInstances: Instance[] = []
		const extraRelations: InstanceRelation[] = []
		const creating: OptimisticGraph['creating'] = { instances: [], relations: [] }
		const standIns = new Map<string, string>()
		instanceCreates.forEach(({ mutation, status, variables, data }) => {
			if (!shown(status) || !variables) return
			const created = typeof data === 'string' ? data : undefined
			if (created && instances.some(instance => instance.id === created)) {
				done.push(mutation)
				return
			}
			const id = created ?? standInId(mutation)
			if (created) standIns.set(created, standInId(mutation))
			const like = instances.find(instance => instance.classificationId === variables.classificationId)
			const into = created ? { instances: extraInstances, relations: extraRelations } : creating
			;(into.instances as Instance[]).push({
				id,
				name: variables.name,
				classificationId: variables.classificationId,
				classificationName: like?.classificationName,
				guidelineName: like?.guidelineName,
				accessibility: Accessibility.FullControl,
			})
			const related = variables.relation
			if (!related?.instanceId) return
			const from = related.direction !== Direction.To
			;(into.relations as InstanceRelation[]).push({
				subjectId: from ? related.instanceId : id,
				objectId: from ? id : related.instanceId,
				predicateUri: related.predicateUri,
			})
		})
		relationCreates.forEach(({ mutation, status, variables }) => {
			if (!shown(status) || !variables) return
			if (status === 'success' && relations.some(relation => sameRelation(relation, variables))) done.push(mutation)
			else extraRelations.push({ subjectId: variables.subjectId, objectId: variables.objectId, predicateUri: variables.predicateUri })
		})
		return {
			graph: {
				instances: extraInstances.length > 0 ? [...instances, ...extraInstances] : instances,
				relations: extraRelations.length > 0 ? [...relations, ...extraRelations] : relations,
				creating,
				standIns,
			},
			confirmed: done,
		}
	}, [instanceCreates, relationCreates, instances, relations])

	useEffect(() => {
		confirmed.forEach(mutation => queryClient.getMutationCache().remove(mutation))
	}, [confirmed, queryClient])

	return graph
}
