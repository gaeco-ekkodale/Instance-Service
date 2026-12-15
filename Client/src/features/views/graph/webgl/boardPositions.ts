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
	InstancesService,
	InstanceService_Api_Dto_NodePositions as NodePositions,
	InstanceService_Domain_Models_Enums_Placement as Placement,
} from '../../../../services/instance'
import type { PositionsChanged } from '../../../../services/signalR/positionChanges'
import type { StillPoint } from './stillGraph'

/**
 * Where the instances lie on a board, kept by the server for everyone looking at it: one board per
 * use case and grouping. Read once when the graph is laid out, saved one move or one Arrange at a
 * time, and kept up to date from what others save, as the graph hub announces it.
 */

export type BoardPoint = StillPoint & { byHand?: boolean }

export interface BoardRead {
	/** The sequence of the board when it was read. */
	sequence: number
	canWrite: boolean
	positions: Map<string, BoardPoint>
}

/** Tells this tab's saves from those of others when they are announced. */
export const SENDER =
	typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`

/** Quiet time after a move before it is saved, in milliseconds: moves in a row go as one save. */
const SAVE_DELAY = 300

/** Announced places from this many on are put at once rather than glided to. */
const GLIDE_LIMIT = 2000

/** How long announced places are glided to, in milliseconds. */
const GLIDE_TIME = 300

/** Places are saved to a hundredth of an instance's radius, which keeps them short on the wire. */
const round = (value: number) => Math.round(value * 100) / 100

export const toPositions = (columns: NodePositions | null | undefined): Map<string, BoardPoint> => {
	const positions = new Map<string, BoardPoint>()
	const ids = columns?.ids ?? []
	const xs = columns?.x ?? []
	const ys = columns?.y ?? []
	ids.forEach((id, at) => positions.set(id, { x: xs[at] ?? 0, y: ys[at] ?? 0, byHand: false }))
	columns?.byHand?.forEach(at => {
		const position = ids[at] === undefined ? undefined : positions.get(ids[at])
		if (position) position.byHand = true
	})
	return positions
}

export const readBoard = async (useCaseId: string, board: string, since = 0): Promise<BoardRead> => {
	const read = await InstancesService.getPositions(useCaseId, board, since)
	return { sequence: read.sequence ?? 0, canWrite: !!read.canWrite, positions: toPositions(read) }
}

export interface BoardSaver {
	/** Saves places; moves in a row go as one save, see Placement for what each does. */
	save: (placement: Placement, positions: ReadonlyMap<string, StillPoint>) => void
	/** Whether a place of the instance waits to be sent: a later save, which wins over what is announced meanwhile. */
	waits: (id: string) => boolean
	/** Sends what is waiting and saves nothing more. */
	stop: () => void
}

/** Saves the places of one board, one request at a time, in the order they were made. */
export const createBoardSaver = (useCaseId: string, board: string, onFailed: () => void): BoardSaver => {
	const queue: { placement: Placement; positions: Map<string, StillPoint> }[] = []
	let timer: number | undefined
	let sending = false
	let stopped = false

	const send = async () => {
		timer = undefined
		if (sending) return
		sending = true
		try {
			while (queue.length > 0) {
				const { placement, positions } = queue.shift()!
				const ids = [...positions.keys()]
				const values = [...positions.values()]
				try {
					await InstancesService.savePositions(useCaseId, board, {
						placement,
						ids,
						x: values.map(({ x }) => round(x)),
						y: values.map(({ y }) => round(y)),
						sender: SENDER,
					})
				} catch {
					onFailed()
				}
			}
		} finally {
			sending = false
		}
	}

	return {
		save: (placement, positions) => {
			if (stopped || positions.size === 0) return
			const last = queue[queue.length - 1]
			if (last && last.placement === placement && placement !== Placement.Arrange) positions.forEach((at, id) => last.positions.set(id, at))
			else queue.push({ placement, positions: new Map(positions) })
			window.clearTimeout(timer)
			timer = window.setTimeout(() => void send(), placement === Placement.Move ? SAVE_DELAY : 0)
		},
		waits: id => queue.some(({ positions }) => positions.has(id)),
		stop: () => {
			stopped = true
			window.clearTimeout(timer)
			void send()
		},
	}
}

export interface BoardSync {
	/** Takes an announcement of the hub; null when the connection was down. */
	receive: (change: PositionsChanged | null) => void
	stop: () => void
}

/**
 * Follows a board from the sequence it was read at: an announced save is applied when it is the next
 * one, and what was missed is read when it is not. This tab's own saves are applied as well, so that
 * of two saves crossing each other the one the server took last is shown, as it is to everyone;
 * applying a place that is shown already moves nothing. When someone else arranged the board anew,
 * the board is to be laid out again.
 */
export const createBoardSync = (options: {
	useCaseId: string
	board: string
	sequence: number
	/** Places saved, to be applied. */
	onPlaced: (positions: Map<string, BoardPoint>) => void
	/** Someone else arranged everything anew. */
	onArranged: () => void
}): BoardSync => {
	const { useCaseId, board, onPlaced, onArranged } = options
	let sequence = options.sequence
	let reading = false
	let stopped = false
	const waiting: (PositionsChanged | null)[] = []

	const catchUp = async () => {
		reading = true
		try {
			const read = await readBoard(useCaseId, board, sequence)
			if (stopped) return
			if (read.sequence > sequence) {
				sequence = read.sequence
				if (read.positions.size > 0) onPlaced(read.positions)
			}
		} catch {
			// Read again with the next announcement.
		} finally {
			reading = false
		}
		if (!stopped) waiting.splice(0).forEach(receive)
	}

	const receive = (change: PositionsChanged | null) => {
		if (stopped || (change && change.board !== board)) return
		if (reading) {
			waiting.push(change)
			return
		}
		if (!change) {
			void catchUp()
			return
		}
		if (change.sequence <= sequence) return
		const own = change.sender === SENDER
		if (change.placement === Placement.Arrange && !own) {
			stopped = true
			onArranged()
			return
		}
		if (change.sequence !== sequence + 1 || (!own && !change.nodes)) {
			void catchUp()
			return
		}
		sequence = change.sequence
		if (change.nodes) onPlaced(toPositions(change.nodes))
	}

	return {
		receive,
		stop: () => {
			stopped = true
		},
	}
}

/**
 * Glides instances to new places, so that a move by someone else is seen as one. Each frame moves
 * only these instances; many at once are put there directly. Returns the way to finish at once.
 */
export const glide = (
	moveNodes: (positions: ReadonlyMap<string, StillPoint>) => void,
	from: ReadonlyMap<string, StillPoint>,
	to: ReadonlyMap<string, StillPoint>,
): (() => void) => {
	if (to.size >= GLIDE_LIMIT) {
		moveNodes(to)
		return () => {}
	}
	const started = performance.now()
	let frame = 0
	const step = () => {
		const t = Math.min(1, (performance.now() - started) / GLIDE_TIME)
		const eased = 1 - (1 - t) * (1 - t)
		const at = new Map<string, StillPoint>()
		to.forEach((target, id) => {
			const start = from.get(id) ?? target
			at.set(id, { x: start.x + (target.x - start.x) * eased, y: start.y + (target.y - start.y) * eased })
		})
		moveNodes(at)
		frame = t < 1 ? requestAnimationFrame(step) : 0
	}
	frame = requestAnimationFrame(step)
	return () => {
		if (!frame) return
		cancelAnimationFrame(frame)
		frame = 0
		moveNodes(to)
	}
}
