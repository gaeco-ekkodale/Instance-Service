// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useSyncExternalStore } from 'react'
import type { InstanceService_Api_Dto_GraphWriteResponse as GraphWriteResponse } from '../../services/instance'

/**
 * An edit sent to the server. The server only records it (202); the event router handles it later
 * and sends nothing back. It echoes the state of the node on the state topic with the event id of
 * a single change as its cause, however the change ended: applied, unchanged, in conflict or
 * rejected. An edit of several changes is one batch, named by its batch id once it is applied.
 * GraphChanged names that cause, and the change counts as handled once the nodes have been read
 * again; otherwise its mark expires. Conflicts are resolved in the event router.
 */
export interface TrackedChange {
	/** The instances the change is about, to mark them while it is being applied. */
	instanceIds: readonly string[]
	/**
	 * How long the change is marked at most, in milliseconds; PENDING_TIMEOUT_MS when not given.
	 * Shorter for a change whose state may name no cause, as a removed relation, whose state is a
	 * tombstone.
	 */
	timeoutMs?: number
	/**
	 * A delete: also handled once all its instances are announced as deleted. A node deleted for good
	 * is a tombstone, which names no cause.
	 */
	deletes?: boolean
	/**
	 * Called once the change is handled (`handled`) or its mark expired, e.g. to stop showing what a
	 * view showed ahead of the event router; by then the graph read again shows what is in effect.
	 */
	onSettled?: (handled: boolean) => void
}

/**
 * How long a change is shown as being applied when no state names it, e.g. because the router is
 * down. The state on the graph shows the truth either way.
 */
export const PENDING_TIMEOUT_MS = 2 * 60 * 1000

/** How long a removed relation is shown as being applied at most: its state names no cause. */
export const REMOVED_RELATION_TIMEOUT_MS = 10 * 1000

interface Snapshot {
	/** The instances with a change being applied. */
	applying: ReadonlySet<string>
}

/**
 * The changes this browser sent and is waiting for, by event id. Module state rather than React
 * state: the hub connection delivers the causes outside of any component.
 */
const pending = new Map<string, { change: TrackedChange; timer: ReturnType<typeof setTimeout> }>()
/** The instances of each delete not announced as deleted yet; GraphChanged may name them over several announcements. */
const notDeletedYet = new WeakMap<TrackedChange, Set<string>>()
const listeners = new Set<() => void>()
let snapshot: Snapshot = { applying: new Set() }

const emit = () => {
	snapshot = { applying: new Set([...pending.values()].flatMap(entry => entry.change.instanceIds)) }
	listeners.forEach(listener => listener())
}

const forget = (eventId: string) => {
	const entry = pending.get(eventId)
	if (!entry) return undefined
	clearTimeout(entry.timer)
	pending.delete(eventId)
	return entry.change
}

/** Ends the mark of a change and tells it, once its last event is handled or expired. */
const settle = (eventId: string, handled = true) => {
	const change = forget(eventId)
	if (!change) return false
	if (![...pending.values()].some(entry => entry.change === change)) change.onSettled?.(handled)
	return true
}

export const graphWrites = {
	/** Marks the change as being applied until the state names it as its cause. */
	track: (response: GraphWriteResponse | undefined, change: TrackedChange) => {
		const eventIds = response?.eventIds ?? []
		if (eventIds.length === 0) return
		if (change.deletes) notDeletedYet.set(change, new Set(change.instanceIds))

		eventIds.forEach(eventId => {
			const timer = setTimeout(() => {
				settle(eventId, false)
				emit()
			}, change.timeoutMs ?? PENDING_TIMEOUT_MS)
			pending.set(eventId, { change, timer })
		})
		emit()
	},

	/**
	 * Ends the mark of the changes whose state has arrived and been read: the event or batch ids
	 * named as their cause by GraphChanged. Ids of changes this browser did not make are ignored.
	 */
	arrived: (causedBy: readonly string[]) => {
		const known = causedBy.filter(eventId => settle(eventId))
		if (known.length > 0) emit()
	},

	/** Ends the mark of the deletes all of whose instances were announced as deleted and dropped. */
	deleted: (instanceIds: readonly string[]) => {
		if (instanceIds.length === 0) return
		const done = [...pending]
			.filter(([, entry]) => {
				const remaining = notDeletedYet.get(entry.change)
				if (!remaining) return false
				instanceIds.forEach(id => remaining.delete(id))
				return remaining.size === 0
			})
			.map(([eventId]) => eventId)
		if (done.filter(eventId => settle(eventId)).length > 0) emit()
	},

	/** Drops everything, e.g. for another use case. */
	reset: () => {
		;[...pending.keys()].forEach(forget)
		emit()
	},

	subscribe: (listener: () => void) => {
		listeners.add(listener)
		return () => {
			listeners.delete(listener)
		}
	},

	getSnapshot: () => snapshot,
}

/** The instances with a change being applied by the event router. */
export const useApplyingInstanceIds = () => useSyncExternalStore(graphWrites.subscribe, graphWrites.getSnapshot).applying
