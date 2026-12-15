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
import { useEffect, useRef } from 'react'

/** Server method carrying the progress of every event stream. */
const PROGRESS_CHANGED_EVENT = 'ProgressChanged'

/** How far the service is behind one stream of events it consumes, or with the changes it sends. */
export type ConsumptionProgress = {
	/** The stream, e.g. `guidelines`. */
	source: string
	/** Events not applied yet; 0 when caught up. */
	pending: number
	/**
	 * For the outbox the changes sent since it was last empty. For the projections and the graph
	 * changes their read position, summed over their topics: not a count, but it changes whenever they
	 * applied something.
	 */
	applied: number
	/** The use case of the graph changes while it is the only one not caught up. */
	subjectId: string | null
	/** True while sending the outbox fails and is retried. */
	retrying: boolean
	/**
	 * True while the stream is read again from its start because it no longer fits what the service
	 * applied, also while an empty topic is kept from replacing what the service holds.
	 */
	rereading?: boolean
}

/**
 * Follows the progress hub of a service: `onProgress` receives the state of every stream on
 * connecting and whenever it changed.
 *
 * The connection carries no token: the messages hold counts and IDs only, names come from the
 * authenticated API. Without the hub everything still works, the user only sees no progress.
 *
 * @param hubUrl - The full URL of the hub.
 * @param onProgress - Called with the state of every stream.
 */
export const useConsumptionProgress = (
	hubUrl: string,
	onProgress: (progress: ConsumptionProgress[]) => void,
) => {
	const onProgressRef = useRef(onProgress)

	useEffect(() => {
		onProgressRef.current = onProgress
	})

	useEffect(() => {
		let abandoned = false

		// Web sockets only and without credentials, like useGraphChangeNotifications: the service
		// answers any origin with a wildcard, which a browser rejects with credentials.
		const connection = new HubConnectionBuilder()
			.withUrl(hubUrl, { withCredentials: false, transport: HttpTransportType.WebSockets })
			.configureLogging(LogLevel.Warning)
			.withAutomaticReconnect()
			.build()

		connection.on(PROGRESS_CHANGED_EVENT, (progress: ConsumptionProgress[]) =>
			onProgressRef.current(progress),
		)

		connection.start().catch(error => {
			// Stopping a connection that is still starting rejects the start.
			if (!abandoned) console.error('Consumption progress unavailable:', error)
		})

		return () => {
			abandoned = true
			connection
				.stop()
				.catch(error => console.error('Failed to close the progress connection:', error))
		}
	}, [hubUrl])
}
