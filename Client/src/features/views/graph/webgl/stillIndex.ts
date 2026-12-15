// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/** Cells along the longer side of the graph. */
const CELLS_ACROSS = 512
const OFFSET = 1 << 15

/**
 * Where the instances are, in a grid of cells over graph coordinates, so that a frame finds the
 * few in view without going through all of them. Instances larger than a cell are kept apart and
 * looked at on every query; there are only a few of them.
 */
export class StillIndex {
	private cellSize = 1
	private cells = new Map<number, string[]>()
	private cellOf = new Map<string, number>()
	private large = new Map<string, { x: number; y: number; size: number }>()

	/** Starts anew for a graph spanning the given box. */
	reset(width: number, height: number) {
		this.cellSize = Math.max(width, height, 1e-9) / CELLS_ACROSS
		this.cells.clear()
		this.cellOf.clear()
		this.large.clear()
	}

	private key(x: number, y: number) {
		return (Math.floor(x / this.cellSize) + OFFSET) * 65536 + Math.floor(y / this.cellSize) + OFFSET
	}

	set(id: string, x: number, y: number, size: number) {
		if (size > this.cellSize) {
			this.removeFromCell(id)
			this.large.set(id, { x, y, size })
			return
		}
		this.large.delete(id)
		const key = this.key(x, y)
		const previous = this.cellOf.get(id)
		if (previous === key) return
		if (previous !== undefined) this.removeFromCell(id)
		const cell = this.cells.get(key)
		if (cell) cell.push(id)
		else this.cells.set(key, [id])
		this.cellOf.set(id, key)
	}

	private removeFromCell(id: string) {
		const key = this.cellOf.get(id)
		if (key === undefined) return
		const cell = this.cells.get(key)!
		const at = cell.indexOf(id)
		if (at >= 0) cell.splice(at, 1)
		if (cell.length === 0) this.cells.delete(key)
		this.cellOf.delete(id)
	}

	remove(id: string) {
		this.removeFromCell(id)
		this.large.delete(id)
	}

	/**
	 * The instances that may reach into the rectangle, or null when it covers more than the given
	 * number of cells or instances - the view is then too far out for anything drawn per instance.
	 */
	query(minX: number, minY: number, maxX: number, maxY: number, maxCells: number, maxFound: number): string[] | null {
		// An instance in a cell may reach a cell size beyond it.
		const x0 = Math.floor((minX - this.cellSize) / this.cellSize)
		const x1 = Math.floor((maxX + this.cellSize) / this.cellSize)
		const y0 = Math.floor((minY - this.cellSize) / this.cellSize)
		const y1 = Math.floor((maxY + this.cellSize) / this.cellSize)
		if ((x1 - x0 + 1) * (y1 - y0 + 1) > maxCells) return null
		const found: string[] = []
		for (let cx = x0; cx <= x1; cx++) {
			for (let cy = y0; cy <= y1; cy++) {
				const cell = this.cells.get((cx + OFFSET) * 65536 + cy + OFFSET)
				if (!cell) continue
				for (let i = 0; i < cell.length; i++) found.push(cell[i])
				if (found.length > maxFound) return null
			}
		}
		this.large.forEach(({ x, y, size }, id) => {
			if (x + size >= minX && x - size <= maxX && y + size >= minY && y - size <= maxY) found.push(id)
		})
		return found
	}
}
