// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { HttpTransportType, HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { useEffect } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { INSTANCE_QUERY_KEYS } from '../../features/instances/useInstanceEdits'
import { graphWrites } from '../../features/graphWrites/graphWrites'
import { applyGraphChanges, GraphChanges, MAX_CHANGED_IDS } from '../../features/instances/graphChanges'
import { announcePositions, PositionsChanged } from './positionChanges'

/** Hub served by the InstanceService. */
const HUB_PATH = '/hubs/graph'

/**
 * Server method telling us that a use case changed, with the nodes that changed (null for all of
 * them) and the event ids and batch ids that caused the changes.
 */
const GRAPH_CHANGED_EVENT = 'GraphChanged'

/** Server method telling us that a batch of another module, e.g. an import, was applied. */
const BATCH_APPLIED_EVENT = 'BatchApplied'

/** Server method telling us where nodes were placed on a board of a use case. */
const POSITIONS_CHANGED_EVENT = 'PositionsChanged'

/** Hub method asking for the changes of one use case. */
const SUBSCRIBE_METHOD = 'Subscribe'

/** The least time between two changes applied, in milliseconds. */
const APPLY_GAP = 2000

/**
 * The time between two changes applied against the time the main thread was busy with the last one:
 * at 4, the views are busy with changes a fifth of the time at most and answer the user in between.
 */
const COST_FACTOR = 4

/** How long announcements must pause before the whole graph is read again, in milliseconds. */
const FULL_QUIET = 2000

/** How long the whole graph waits for that pause at most, in milliseconds. */
const FULL_MAX_WAIT = 15000

/** How often the main thread is probed while the views take over a change, in milliseconds. */
const PROBE_INTERVAL = 50

/** Probes on time in a row after which the main thread counts as idle; spans the grow delay of the graph. */
const PROBES_ON_TIME = 8

/** The longest time between two changes applied, in milliseconds. */
const MAX_APPLY_GAP = 30000

const delay = (ms: number) => new Promise(resolve => setTimeout(resolve, ms))

/**
 * The time the main thread was busy until it is idle again, measured by how late timers fire: what
 * the views spent on taking over a change, rendered later and in several steps as it is. Nothing in
 * a hidden page, whose timers are held back and which draws nothing.
 */
const busyUntilIdle = async () => {
	const started = performance.now()
	let busy = 0
	let onTime = 0
	while (!document.hidden && onTime < PROBES_ON_TIME && performance.now() - started < MAX_APPLY_GAP / COST_FACTOR) {
		const at = performance.now()
		await delay(PROBE_INTERVAL)
		const late = performance.now() - at - PROBE_INTERVAL
		if (late > PROBE_INTERVAL / 2) {
			busy += late
			onTime = 0
		} else onTime++
	}
	return busy
}

/**
 * Refetches the instances of the open use case once it changed, and hands on where nodes were placed
 * on its boards.
 *
 * The connection carries no token. A notification is nothing but the ID of the use case that is
 * already open here and the IDs of the nodes that changed, and the instances themselves are
 * fetched over the authenticated API with this user's own token - so what arrives through the hub
 * is a hint to refetch, never data. With node IDs only those nodes are read again and merged into
 * the graph held (see graphChanges); without, the whole graph is read again. Places on a board come
 * with their coordinates: they are where the graph view draws a node, not data of the instance.
 *
 * Changes are collected server side, so one notification stands for a burst of writes. An edit made
 * here is only recorded by the server and applied by the event router later; it arrives through
 * the announcement like any other change. The announcement names the changes that caused it - the
 * router echoes every change, however it ended - so an edit of this browser stops being shown as
 * being applied once the nodes it changed have been read again (see graphWrites). A batch of another
 * module, e.g. an import, is also announced as BatchApplied, which shows nothing here.
 *
 * Unsaved values are not affected. They live in the edit buffer and are laid over whatever the
 * server returns, so a refresh caused by someone else leaves them untouched.
 *
 * @param useCaseId - The use case being looked at, or nothing while none is picked.
 */
export const useGraphChangeNotifications = (useCaseId?: string | null) => {
	const queryClient = useQueryClient()

	useEffect(() => {
		// Without a use case there is no graph to keep up to date.
		if (!useCaseId) return

		// One connection per use case: switching runs the cleanup below and connects again,
		// which is cheap enough to not have to move a connection between groups.
		let abandoned = false

		const connection = new HubConnectionBuilder()
			// Web sockets only, so a blocked upgrade fails loudly instead of falling back to long
			// polling, which would keep polling for as long as the view is open. Credentials are
			// left out of the negotiation: the service answers any origin with a wildcard, and a
			// browser rejects that as soon as credentials are involved.
			.withUrl(`${import.meta.env.VITE_INSTANCE_SERVER_URL}${HUB_PATH}`, {
				withCredentials: false,
				transport: HttpTransportType.WebSockets,
			})
			.configureLogging(LogLevel.Warning)
			.withAutomaticReconnect()
			.build()

		/**
		 * Notifications are an addition: without them both views still work, they are just no
		 * longer refreshed by the changes of others. Stopping a connection that is still
		 * starting rejects the start, which is the cleanup doing its job rather than a failure.
		 */
		const reportUnavailable = (error: unknown) => {
			if (abandoned) return

			console.error('Graph change notifications unavailable:', error)
		}

		// A refetch under way is not cancelled for a new one, which would throw away the work done for
		// it; announcements that arrive meanwhile are collected. While they keep coming, as during an
		// import or while the service catches up, they are applied in few large steps rather than one
		// per second: every step costs the views a pass over the whole graph. Changes follow each other
		// at least APPLY_GAP apart, as far apart as reading the last one took, and further the longer
		// the main thread was busy with it (COST_FACTOR). Reading the whole graph again waits for the
		// announcements to pause, up to FULL_MAX_WAIT, so that a catch-up reads it once at its end
		// rather than throughout.
		let refetching = false
		let pendingAll = false
		/** When the whole graph was first asked for since it was last read. */
		let pendingAllSince = 0
		let lastAnnounced = 0
		let nextApply = 0
		const pendingUpserted = new Set<string>()
		const pendingDeleted = new Set<string>()
		/** The changes that caused what is pending; they have arrived once it has been read. */
		const pendingCausedBy = new Set<string>()
		const hasPending = () => pendingAll || pendingUpserted.size > 0 || pendingDeleted.size > 0

		const askForAll = () => {
			if (!pendingAll) pendingAllSince = performance.now()
			pendingAll = true
		}

		const collect = (changes: GraphChanges | null | undefined, causedBy: readonly string[]) => {
			lastAnnounced = performance.now()
			if (!changes) {
				causedBy.forEach(id => pendingCausedBy.add(id))
				askForAll()
				return
			}
			// Nothing to read again, e.g. a relation waiting for its other end: arrived as it is.
			if (changes.upserted.length === 0 && changes.deleted.length === 0) {
				graphWrites.arrived(causedBy)
				return
			}
			causedBy.forEach(id => pendingCausedBy.add(id))
			changes.upserted.forEach(id => {
				pendingDeleted.delete(id)
				pendingUpserted.add(id)
			})
			changes.deleted.forEach(id => {
				pendingUpserted.delete(id)
				pendingDeleted.add(id)
			})
			if (pendingUpserted.size > MAX_CHANGED_IDS) askForAll()
		}

		/** How long to wait before applying what is pending; 0 to apply it now. */
		const waitFor = () => {
			const now = performance.now()
			const gap = nextApply - now
			if (!pendingAll) return Math.max(0, gap)
			const quiet = Math.min(lastAnnounced + FULL_QUIET, pendingAllSince + FULL_MAX_WAIT) - now
			return Math.max(0, gap, quiet)
		}

		const refetchInstances = async (changes?: GraphChanges | null, causedBy: readonly string[] = []) => {
			collect(changes, causedBy)
			if (refetching) return

			refetching = true
			try {
				while (hasPending() && !abandoned) {
					const wait = waitFor()
					if (wait > 0) {
						await delay(wait)
						continue
					}

					const started = performance.now()
					const all = pendingAll
					const named = { upserted: [...pendingUpserted], deleted: [...pendingDeleted] }
					const caused = [...pendingCausedBy]
					pendingAll = false
					pendingUpserted.clear()
					pendingDeleted.clear()
					pendingCausedBy.clear()

					if (all) {
						await Promise.all(
							INSTANCE_QUERY_KEYS.map(key =>
								queryClient.invalidateQueries({ queryKey: [key] }, { cancelRefetch: false }),
							),
						)
					} else {
						await applyGraphChanges(queryClient, useCaseId, named).catch(() => {
							// Read in full what could not be read in part.
							askForAll()
						})
					}
					graphWrites.arrived(caused)
					graphWrites.deleted(named.deleted)
					const read = performance.now()
					const busy = await busyUntilIdle()
					nextApply = performance.now() + Math.min(MAX_APPLY_GAP, Math.max(APPLY_GAP, read - started, COST_FACTOR * busy))
				}
			} finally {
				refetching = false
			}
		}

		connection.on(
			GRAPH_CHANGED_EVENT,
			(_useCaseId: string, changes?: GraphChanges | null, causedBy?: string[] | null) =>
				void refetchInstances(changes ?? null, causedBy ?? []),
		)

		// Places on the boards are handed to the graph view as they come (see positionChanges).
		connection.on(POSITIONS_CHANGED_EVENT, (changedUseCaseId: string, change: PositionsChanged) =>
			announcePositions(changedUseCaseId, change),
		)

		// Batches of other modules (imports, live values such as those of IoT-MQTT) are not this user's
		// doing: the snackbar shows only one's own progress, and the batch names no user. Their changes
		// arrive through GraphChanged like any other. Handled without a word, so SignalR does not warn
		// about a method without handler.
		connection.on(BATCH_APPLIED_EVENT, () => undefined)

		// Following a use case belongs to the connection and is gone once it dropped, so it is
		// asked for again. Whatever was written while the connection was down was announced to
		// nobody, which is why the graph is refetched as well.
		connection.onreconnected(() => {
			connection.invoke(SUBSCRIBE_METHOD, useCaseId).catch(reportUnavailable)
			void refetchInstances(null)
			announcePositions(useCaseId, null)
		})

		connection
			.start()
			// The use case was switched or the view left while connecting.
			.then(() => {
				if (abandoned) return undefined
				return connection.invoke(SUBSCRIBE_METHOD, useCaseId)
			})
			.catch(reportUnavailable)

		return () => {
			abandoned = true
			graphWrites.reset()
			connection.stop().catch(error => {
				console.error('Failed to close the graph notification connection:', error)
			})
		}
	}, [useCaseId, queryClient])
}
