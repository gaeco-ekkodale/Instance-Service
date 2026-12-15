// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {
	InstanceService_Api_Dto_GraphWriteResponse as GraphWriteResponse,
	InstanceService_Api_Dto_Instance,
	InstanceService_Api_Dto_Request_CreateRelation as CreateRelation,
	InstancesService,
	RelationsService,
} from '../../services/instance'
import { notify } from '../progress/progressBoard'
import { graphWrites, REMOVED_RELATION_TIMEOUT_MS } from './graphWrites'

/**
 * Graph writes that are tracked until the event router handled them: each change is based on the
 * version the caller loaded, a delete on none, and is answered at once.
 */

/** The ends and the predicate of a relation. */
export type RelationKey = Pick<CreateRelation, 'subjectId' | 'objectId' | 'predicateUri'>

interface WriteOptions {
	/** Called once the change is handled, e.g. to stop showing what was shown ahead of the event router. */
	onSettled?: () => void
}

/** Relates two instances, based on the version of the subject the caller loaded. */
export const createRelationTracked = async (
	useCaseId: string,
	relation: CreateRelation,
	{ onSettled }: WriteOptions = {},
) => {
	const response = await RelationsService.createRelation(useCaseId, relation)
	graphWrites.track(response, { instanceIds: [relation.subjectId], onSettled })
	return response
}

/** Removes a relation, based on the version of the subject the caller loaded. */
export const deleteRelationTracked = async (
	useCaseId: string,
	{ subjectId, objectId, predicateUri }: RelationKey,
	subjectVersion: number | undefined,
	{ onSettled }: WriteOptions = {},
) => {
	const response = await RelationsService.deleteRelation(useCaseId, subjectId, objectId, predicateUri, subjectVersion)
	graphWrites.track(response, { instanceIds: [subjectId], timeoutMs: REMOVED_RELATION_TIMEOUT_MS, onSettled })
	return response
}

/** The most instances one request deletes or updates; the server takes up to 500. */
export const INSTANCES_PER_REQUEST = 200

/**
 * Deletes an instance (NodeDeleted). The event router deletes it for good once no source knows it
 * any more; while another source does, e.g. an import, it stays. Once the delete is handled,
 * reportDeleted tells which. Throws what the server refused.
 */
export const deleteInstanceTracked = async (useCaseId: string, instanceId: string) => {
	const response = await InstancesService.deleteInstance(useCaseId, instanceId)
	trackDelete(useCaseId, [instanceId], response)
	return response
}

/**
 * Deletes the instances as deleteInstanceTracked does one, a change batch per INSTANCES_PER_REQUEST,
 * which the event router applies as a whole. Returns the ids of those that could not be sent.
 */
export const deleteInstancesTracked = async (useCaseId: string, instanceIds: readonly string[]) => {
	const failed: string[] = []
	for (let start = 0; start < instanceIds.length; start += INSTANCES_PER_REQUEST) {
		const chunk = instanceIds.slice(start, start + INSTANCES_PER_REQUEST)
		try {
			const response = await InstancesService.deleteInstances(useCaseId, chunk.map(id => ({ id })))
			trackDelete(useCaseId, chunk, response)
		} catch {
			failed.push(...chunk)
		}
	}
	return failed
}

/** Marks the instances until the delete is handled, then reports how it ended. */
const trackDelete = (useCaseId: string, instanceIds: readonly string[], response: GraphWriteResponse) =>
	graphWrites.track(response, {
		instanceIds,
		deletes: true,
		onSettled: handled => {
			if (handled) void reportDeleted(useCaseId, instanceIds, response.otherSources ?? {})
		},
	})

/**
 * Tells the user how a handled delete ended: the instances gone, or a hint for those still there
 * because another source still delivers them, naming the other sources of their values the server
 * named. They can only be deleted in that source.
 */
const reportDeleted = async (
	useCaseId: string,
	instanceIds: readonly string[],
	otherSources: Record<string, string[]>,
) => {
	let remaining: InstanceService_Api_Dto_Instance[]
	try {
		remaining = (await InstancesService.getGraphPart(useCaseId, [...instanceIds])).instances ?? []
	} catch {
		return
	}
	const total = instanceIds.length
	if (remaining.length === 0) {
		notify({ severity: 'success', title: total === 1 ? 'Instance deleted' : `${total} instances deleted` })
		return
	}
	const names = remaining.map(instance => instance.name || instance.id || '')
	const sources = [...new Set(remaining.flatMap(instance => otherSources[instance.id ?? ''] ?? []))]
	notify({ severity: 'warning', closeAfterMs: Infinity, ...stillDeliveredNotice(names, total, sources) })
}

/**
 * The hint for instances a delete left because another source still delivers them.
 *
 * @param names - The names of the instances still there.
 * @param total - How many were deleted.
 * @param sources - The other sources of their values, as the event router names them; empty when unknown.
 */
const stillDeliveredNotice = (names: readonly string[], total: number, sources: readonly string[]) => {
	const one = names.length === 1
	const by = sources.length > 0 ? sources.join(', ') : 'another source (e.g. an import)'
	return {
		title:
			one && total === 1
				? `"${names[0]}" was not deleted`
				: `${names.length} of ${total} instances were not deleted`,
		detail:
			`${one ? 'It is' : 'They are'} still delivered by ${by} and cannot be deleted here. ` +
			`Delete ${one ? 'it' : 'them'} there.`,
	}
}
