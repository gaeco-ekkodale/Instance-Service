// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { InstanceService_Api_Dto_NodePositions as NodePositions } from '../instance'

/** Places saved on a board of a use case, as the graph hub announces them. */
export interface PositionsChanged {
	board: string
	/** The sequence of the save; applied by a client holding the one before. */
	sequence: number
	placement: 'Move' | 'Place' | 'Arrange'
	/** What the saving tab sent along. */
	sender?: string | null
	/** The places, or null when there were too many and they are to be read. */
	nodes?: NodePositions | null
}

/** Called with an announcement, or with null when the connection was down and what was missed is to be read. */
export type PositionsListener = (useCaseId: string, change: PositionsChanged | null) => void

const listeners = new Set<PositionsListener>()

/** Listens to the places saved on the boards of the open use case; returns the way to stop. */
export const onPositionsChanged = (listener: PositionsListener) => {
	listeners.add(listener)
	return () => void listeners.delete(listener)
}

/** Hands an announcement of the graph hub on. */
export const announcePositions: PositionsListener = (useCaseId, change) => listeners.forEach(listener => listener(useCaseId, change))
