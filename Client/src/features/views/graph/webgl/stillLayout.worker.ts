// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { StillGroupBy, StillPlacement, StillRegion, computeStillLayout, growStillRegions } from './stillLayout'

/**
 * Works out the still layout away from the page: about two seconds for the 57,000 instances of an
 * IFC use case, which would otherwise freeze it.
 */

export interface StillLayoutRequest {
	groupBy: StillGroupBy
	ids: string[]
	names: string[]
	/** Class key and name, and guideline of every instance, in the order of ids. */
	classKeys: string[]
	classNames: string[]
	guidelines: string[]
	/** The relations as indexes into ids, their predicates as indexes into predicateUris. */
	subjects: Int32Array
	objects: Int32Array
	predicates: Int32Array
	predicateUris: string[]
	/** Places stored for the board, in the order of ids; an instance with 0 in has has none. */
	known?: { x: Float32Array; y: Float32Array; has: Uint8Array }
}

/** The circles grown for what was added or related since the layout; see growStillRegions. */
export interface StillGrowRequest extends StillLayoutRequest {
	kind: 'grow'
	placement: StillPlacement
	regions: StillRegion[]
}

export interface StillGrowResponse {
	/** Index of the instance each one hangs under now, -1 for none. */
	parents: Int32Array
	regions: StillRegion[]
	sizes: [string, number][]
}

export interface StillLayoutResponse {
	groupBy: StillGroupBy
	x: Float32Array
	y: Float32Array
	size: Float32Array
	/** Index of the instance each one hangs under, -1 for none. */
	parents: Int32Array
	regions: StillRegion[]
	timings: { hierarchy: number; pack: number; place: number }
}

self.onmessage = (event: MessageEvent<StillLayoutRequest | StillGrowRequest>) => {
	const { groupBy, ids, names, classKeys, classNames, guidelines, subjects, objects, predicates, predicateUris } = event.data
	const instances = ids.map((id, index) => ({
		id,
		name: names[index],
		classificationId: classKeys[index],
		classificationName: classNames[index],
		guidelineName: guidelines[index],
	}))
	const relations = Array.from(subjects, (subject, index) => ({
		subjectId: ids[subject],
		objectId: ids[objects[index]],
		predicateUri: predicateUris[predicates[index]],
	}))
	const indexOf = new Map(ids.map((id, index) => [id, index]))

	if ('kind' in event.data) {
		const growth = growStillRegions(instances, relations, event.data.placement, event.data.regions)
		const parents = Int32Array.from(ids, id => {
			const parent = growth.parentOf(id)
			return parent === undefined ? -1 : (indexOf.get(parent) ?? -1)
		})
		const response: StillGrowResponse = { parents, regions: growth.regions, sizes: [...growth.sizes] }
		;(self as unknown as Worker).postMessage(response, [parents.buffer])
		return
	}

	const { known } = event.data
	const layout = computeStillLayout(
		instances,
		relations,
		groupBy,
		known &&
			(id => {
				const index = indexOf.get(id)
				return index !== undefined && known.has[index] ? { x: known.x[index], y: known.y[index] } : undefined
			}),
	)
	const x = new Float32Array(ids.length)
	const y = new Float32Array(ids.length)
	const size = new Float32Array(ids.length)
	const parents = new Int32Array(ids.length)
	ids.forEach((id, index) => {
		const position = layout.positions.get(id)
		x[index] = position?.x ?? 0
		y[index] = position?.y ?? 0
		size[index] = position?.size ?? 1
		const parent = layout.parentOf(id)
		parents[index] = parent === undefined ? -1 : (indexOf.get(parent) ?? -1)
	})
	const response: StillLayoutResponse = { groupBy, x, y, size, parents, regions: layout.regions, timings: layout.timings }
	;(self as unknown as Worker).postMessage(response, [x.buffer, y.buffer, size.buffer, parents.buffer])
}
