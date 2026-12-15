// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { buildHierarchy } from '../graph/webgl/stillHierarchy'

/**
 * Works out the hierarchy of the graph view (see stillHierarchy) away from the page, for the path of
 * the navigation view: a fraction of a second for the tens of thousands of instances of an IFC use
 * case, which would otherwise hold up the page.
 */

export interface HierarchyRequest {
	ids: string[]
	/** Class key of every instance, in the order of ids. */
	classKeys: string[]
	/** The relations as indexes into ids, their predicates as indexes into predicateUris. */
	subjects: Int32Array
	objects: Int32Array
	predicates: Int32Array
	predicateUris: string[]
}

export interface HierarchyResponse {
	/** Index of the instance each one hangs under, -1 for none. */
	parents: Int32Array
	/** The relation joining each instance to its parent: index of the relation, -1 for none. */
	via: Int32Array
}

self.onmessage = (event: MessageEvent<HierarchyRequest>) => {
	const { ids, classKeys, subjects, objects, predicates, predicateUris } = event.data
	const hierarchy = buildHierarchy(
		ids.map((id, index) => ({ id, classificationId: classKeys[index] })),
		Array.from(subjects, (subject, index) => ({ subjectId: ids[subject], objectId: ids[objects[index]], predicateUri: predicateUris[predicates[index]] })),
	)
	const indexOf = new Map(ids.map((id, index) => [id, index]))
	const parents = Int32Array.from(ids, id => {
		const parent = hierarchy.parentOf(id)
		return parent === undefined ? -1 : (indexOf.get(parent) ?? -1)
	})
	const via = new Int32Array(ids.length).fill(-1)
	for (let relation = 0; relation < subjects.length; relation++) {
		const subject = subjects[relation]
		const object = objects[relation]
		if (parents[subject] === object && via[subject] < 0) via[subject] = relation
		else if (parents[object] === subject && via[object] < 0) via[object] = relation
	}
	const response: HierarchyResponse = { parents, via }
	;(self as unknown as Worker).postMessage(response, [parents.buffer, via.buffer])
}
