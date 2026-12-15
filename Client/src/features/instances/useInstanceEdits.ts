// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useMemo, useState, useSyncExternalStore } from 'react'
import { QueryClient, useQueryClient } from '@tanstack/react-query'
import { notify } from '../progress/progressBoard'
import { InstancesService, InstanceService_Api_Dto_Request_InstanceUpdate as InstanceUpdate } from '../../services/instance'
import { graphWrites } from '../graphWrites/graphWrites'
import { INSTANCES_PER_REQUEST } from '../graphWrites/trackedWrites'

/** Field key that carries the instance name instead of a guideline property. */
export const INSTANCE_NAME_FIELD = 'InstanceName'

/** Buffered values per instance id and field. */
type PendingEdits = Record<string, Record<string, string>>

/** Queries holding instance values, to be refreshed after a write and when changes are announced. */
export const INSTANCE_QUERY_KEYS = [
	'nodesGraph',
	'filteredNodesGraph',
	'nodesMetaData',
	'nodeMetaData',
	'archivedInstances',
	'stillEditTogether',
	// The instance with its neighbours, as the properties viewer shows it.
	'instanceNeighbourhood',
	// The lists and counts of the navigation view.
	'navBrowse',
	'navRelationCounts',
	'navClassificationCounts',
]

/** Stands in for an instance without buffered fields, stable enough to be a dependency. */
const NO_EDITS: Record<string, string> = {}

/**
 * The buffer holds strings, while the property editors of the dialog hand over numbers as
 * well. A cleared number field yields NaN, which must not reach a cell as "NaN".
 */
export const normalizeEditValue = (value: unknown): string => {
	if (value === undefined || value === null) return ''
	if (typeof value === 'number') return Number.isFinite(value) ? String(value) : ''
	return String(value)
}

export interface InstanceEdits {
	/** The buffered value of a field, or undefined when it was not edited. */
	getEdit: (instanceId: string, field: string) => string | undefined
	/** Buffers a value; nothing is sent to the server yet. */
	setEdit: (instanceId: string, field: string, value: unknown) => void
	/** Drops one buffered field, for a value that was edited back to the stored one. */
	clearEdit: (instanceId: string, field: string) => void
	/** Every buffered field of one instance, empty while it was not edited. */
	getInstanceEdits: (instanceId: string) => Record<string, string>
	/** Drops every buffered field of one instance. */
	discardInstance: (instanceId: string) => void
	/** Ids of the instances holding buffered fields, to mark them in the views. */
	editedInstanceIds: Set<string>
	/** Number of buffered field values. */
	pendingCount: number
	isSaving: boolean
	/** Sends one request per edited instance. */
	save: () => Promise<void>
	discard: () => void
}

const withoutInstance = (current: PendingEdits, instanceId: string): PendingEdits => {
	if (!current[instanceId]) return current

	const next = { ...current }
	delete next[instanceId]
	return next
}

/** Drops one field, and with its last field the instance as well. */
const withoutField = (current: PendingEdits, instanceId: string, field: string): PendingEdits => {
	const fields = current[instanceId]
	if (!fields || fields[field] === undefined) return current

	const remaining = Object.entries(fields).filter(([name]) => name !== field)
	if (remaining.length === 0) return withoutInstance(current, instanceId)

	return { ...current, [instanceId]: Object.fromEntries(remaining) }
}

/**
 * The version of an instance as some view already loaded it: the edit dialog, the tables or
 * the graph. Undefined when none holds the instance.
 */
export const loadedVersion = (queryClient: QueryClient, instanceId: string): number | undefined => {
	for (const key of INSTANCE_QUERY_KEYS) {
		for (const [, data] of queryClient.getQueriesData<unknown>({ queryKey: [key] })) {
			const candidates: unknown[] = Array.isArray(data)
				? data
				: data && typeof data === 'object' && 'instances' in data && Array.isArray(data.instances)
					? data.instances
					: [data]
			const found = candidates.find(
				(candidate): candidate is { id: string; version?: number } =>
					!!candidate && typeof candidate === 'object' && 'id' in candidate && candidate.id === instanceId,
			)
			if (typeof found?.version === 'number') return found.version
		}
	}
	return undefined
}

/** The changed fields of one instance, with the version the edit is based on. */
export interface InstanceChanges {
	instanceId: string
	/** The new values per field; the name under INSTANCE_NAME_FIELD. */
	changes: Record<string, string>
	/** The version the user saw when starting to edit; the stored one when not given. */
	version: number | undefined
}

const toUpdate = ({ instanceId, changes, version }: InstanceChanges): InstanceUpdate => {
	const properties: Record<string, string> = {}
	let name: string | undefined
	Object.entries(changes).forEach(([field, value]) => {
		if (field === INSTANCE_NAME_FIELD) name = value
		else properties[field] = value
	})
	return { id: instanceId, name, properties, version }
}

/**
 * Sends only the given fields of the instances, each based on the version the user saw when
 * starting to edit: a value someone else changed meanwhile is not overwritten but kept as a
 * conflict in the event router. Several instances are a change batch per INSTANCES_PER_REQUEST,
 * which the event router applies as a whole or not at all. The server records the changes and
 * answers at once; they are handled once the graph hub names them as the cause of a change.
 *
 * @returns The instances whose changes could not be sent, and whether anything was recorded.
 */
export const sendInstancesChanges = async (useCaseId: string, edits: readonly InstanceChanges[]) => {
	const failed: string[] = []
	let recorded = false
	for (let start = 0; start < edits.length; start += INSTANCES_PER_REQUEST) {
		const chunk = edits.slice(start, start + INSTANCES_PER_REQUEST)
		const instanceIds = chunk.map(edit => edit.instanceId)
		try {
			const response = await InstancesService.updateInstances(useCaseId, chunk.map(toUpdate))
			graphWrites.track(response, { instanceIds })
			recorded ||= (response.eventIds?.length ?? 0) > 0
		} catch {
			failed.push(...instanceIds)
		}
	}
	return { failed, recorded }
}

/** The buffer of one use case and whether it is being saved. */
interface EditsState {
	useCaseId: string | null | undefined
	pending: PendingEdits
	isSaving: boolean
}

/**
 * Holds the buffered edits outside of a component, so that they outlive it: the properties
 * viewer is unmounted whenever the host closes its bar, and keeps its edits in a store of the
 * module. Writing in another use case than the buffered one starts an empty buffer, as values
 * of one use case must not be written into another.
 */
export interface EditsStore {
	state: () => EditsState
	subscribe: (listener: () => void) => () => void
	/** Changes the buffer of the use case, dropping the one of another use case. */
	update: (useCaseId: string | null | undefined, change: (pending: PendingEdits) => PendingEdits) => void
	setSaving: (isSaving: boolean) => void
	/** The version of each edited instance when its first field was edited: what the edit is based on. */
	basedOn: Map<string, number>
}

export const createEditsStore = (): EditsStore => {
	let state: EditsState = { useCaseId: undefined, pending: {}, isSaving: false }
	const listeners = new Set<() => void>()
	const basedOn = new Map<string, number>()
	const set = (next: EditsState) => {
		if (next === state) return
		state = next
		listeners.forEach(listener => listener())
	}
	return {
		state: () => state,
		subscribe: listener => {
			listeners.add(listener)
			return () => listeners.delete(listener)
		},
		update: (useCaseId, change) => {
			const current = state.useCaseId === useCaseId ? state.pending : {}
			if (state.useCaseId !== useCaseId) basedOn.clear()
			const pending = change(current)
			if (pending !== state.pending || useCaseId !== state.useCaseId) set({ ...state, useCaseId, pending })
		},
		setSaving: isSaving => set({ ...state, isSaving }),
		basedOn,
	}
}

const NO_PENDING: PendingEdits = {}

/**
 * Buffers instance edits until they are saved together. Both tables and the edit dialog write
 * into it, so there is a single place that talks to the server and a single set of unsaved
 * values, whichever view or editor produced them. Without a store, the buffer lives as long as
 * the component; the buffer of another use case than the given one is not shown.
 */
export const useInstanceEdits = (useCaseId?: string | null, store?: EditsStore): InstanceEdits => {
	const queryClient = useQueryClient()
	const [ownStore] = useState(createEditsStore)
	const edits = store ?? ownStore
	const state = useSyncExternalStore(edits.subscribe, edits.state)
	const pendingEdits = state.useCaseId === useCaseId ? state.pending : NO_PENDING
	const { isSaving } = state

	// The buffer of a use case left behind is dropped, not kept for a return to it.
	useEffect(() => {
		if (state.useCaseId !== useCaseId && !state.isSaving) edits.update(useCaseId, () => NO_PENDING)
	}, [edits, state.useCaseId, state.isSaving, useCaseId])

	// Kept apart from the buffer below: the graph marks whole instances, so it must not rebuild
	// its nodes for every field that is typed into one already marked. Instance ids are GUIDs,
	// so a comma separates them without ever occurring inside one.
	const idsKey = Object.keys(pendingEdits).sort().join(',')
	const editedInstanceIds = useMemo(() => new Set(idsKey ? idsKey.split(',') : []), [idsKey])

	// One object per state of the buffer, so the views rebuild exactly when an edit lands.
	return useMemo(() => {
		const basedOn = edits.basedOn
		const save = async () => {
			if (!useCaseId) {
				notify({ severity: 'error', title: 'No UseCase found, make sure to select one first.' })
				return
			}

			const editedInstances = Object.entries(pendingEdits)
			if (editedInstances.length === 0) return

			edits.setSaving(true)

			const { failed: failedIds, recorded } = await sendInstancesChanges(
				useCaseId,
				editedInstances.map(([instanceId, changes]) => ({ instanceId, changes, version: basedOn.get(instanceId) })),
			)

			// What could not be saved stays in the buffer, so nothing typed is lost; what was
			// typed while saving stays as well.
			const failed = new Set(failedIds)
			editedInstances.forEach(([instanceId]) => {
				if (!failed.has(instanceId)) basedOn.delete(instanceId)
			})
			const sent = Object.fromEntries(editedInstances)
			edits.update(useCaseId, current => {
				const kept: PendingEdits = {}
				Object.entries(current).forEach(([instanceId, fields]) => {
					if (failed.has(instanceId) || !sent[instanceId]) {
						kept[instanceId] = fields
						return
					}
					const newer = Object.entries(fields).filter(([field, value]) => sent[instanceId][field] !== value)
					if (newer.length > 0) kept[instanceId] = Object.fromEntries(newer)
				})
				return kept
			})
			edits.setSaving(false)
			INSTANCE_QUERY_KEYS.forEach(key => queryClient.invalidateQueries({ queryKey: [key] }))

			if (failed.size > 0) {
				notify({
					severity: 'error',
					title: `${failed.size} of ${editedInstances.length} instances could not be saved`,
				})
			} else if (recorded) {
				// Recorded, not applied yet: the instances stay marked until the router has handled it.
				notify({
					severity: 'info',
					title:
						editedInstances.length === 1
							? 'Change saved, being applied'
							: `${editedInstances.length} instances saved, being applied`,
				})
			} else {
				notify({ severity: 'info', title: 'Nothing changed' })
			}
		}

		return {
			getEdit: (instanceId, field) => pendingEdits[instanceId]?.[field],
			setEdit: (instanceId, field, value) => {
				edits.update(useCaseId, current => {
					if (!basedOn.has(instanceId)) {
						const version = loadedVersion(queryClient, instanceId)
						if (version !== undefined) basedOn.set(instanceId, version)
					}
					return { ...current, [instanceId]: { ...current[instanceId], [field]: normalizeEditValue(value) } }
				})
			},
			clearEdit: (instanceId, field) => edits.update(useCaseId, current => withoutField(current, instanceId, field)),
			getInstanceEdits: instanceId => pendingEdits[instanceId] ?? NO_EDITS,
			discardInstance: instanceId => {
				basedOn.delete(instanceId)
				edits.update(useCaseId, current => withoutInstance(current, instanceId))
			},
			editedInstanceIds,
			pendingCount: Object.values(pendingEdits).reduce(
				(count, fields) => count + Object.keys(fields).length,
				0,
			),
			isSaving,
			save,
			discard: () => {
				basedOn.clear()
				edits.update(useCaseId, () => ({}))
			},
		}
	}, [pendingEdits, editedInstanceIds, isSaving, useCaseId, queryClient, edits])
}
