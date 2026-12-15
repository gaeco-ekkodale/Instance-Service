// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { StillLayoutInstance as Instance, StillLayoutRelation as InstanceRelation } from './stillLayout'

/**
 * The instance each instance hangs under, read from how the classes are related, whatever the
 * ontology calls the relations:
 * - A class whose instances are each related to several instances of another, which are each
 *   related to only one of them, holds that class: a portfolio its buildings, a storey its spaces.
 * - Of two classes whose instances are related one to one, the one nearer to a class held as above
 *   is above, counted over such pairs: the platform building in its portfolio above its IFC
 *   building, which is above the plant located in it. Else the one holding more instances is above,
 *   then the one related to more classes: a building above its address, an address above its
 *   coordinates.
 * - Classes whose instances are related many to many lie beside each other.
 * - A relation whose subject has several objects of its predicate, while its object has several
 *   subjects of it, holds nothing: a document about every part of a plant, which another document
 *   is about as well. It still lets an instance without a place lie beside what it is related to.
 * An instance hangs under the related instance of the nearest class above its own, so that a space
 * hangs under its storey rather than its building. The classes are strictly ordered, so it never
 * runs in a circle.
 * An instance whose way up ends below the top classes, because it is related to no instance of the
 * classes above its own, hangs under a related instance whose way up reaches the top instead.
 * A tree joined to only one other, bigger tree that has no instance of its top's class lies beside
 * the highest instance it is joined to: the file and project of an upload beside the site of the IFC
 * building that the platform building holds. Trees of one kind, such as two portfolios, stay apart.
 */
export interface GraphHierarchy {
	/** The instance the given one hangs under, or undefined for one at the top. */
	parentOf: (instanceId: string) => string | undefined
}

/** Partners of one class per instance, on average, above which the instance holds them. */
const MANY = 1.1

const classKeyOf = (instance: Instance): string => instance.classificationId ?? instance.classificationName ?? ''

interface ClassLink {
	parent: number
	child: number
	/** Partners per instance of the parent; one for classes related one to one. */
	fanOut: number
}

export const buildHierarchy = (
	instances: readonly Instance[],
	relations: readonly InstanceRelation[],
): GraphHierarchy => {
	// Instances and classes by number, as the counting below runs over every relation.
	const ids: string[] = []
	const indexOf = new Map<string, number>()
	const classOf: number[] = []
	const classKeys: string[] = []
	const classByKey = new Map<string, number>()
	const classSize: number[] = []
	instances.forEach(instance => {
		if (!instance.id || indexOf.has(instance.id)) return
		const key = classKeyOf(instance)
		let classIndex = classByKey.get(key)
		if (classIndex === undefined) {
			classIndex = classKeys.length
			classByKey.set(key, classIndex)
			classKeys.push(key)
			classSize.push(0)
		}
		indexOf.set(instance.id, ids.length)
		ids.push(instance.id)
		classOf.push(classIndex)
		classSize[classIndex] += 1
	})
	const count = ids.length
	const classes = classKeys.length

	// Objects per subject and subjects per object of each predicate, each pair once.
	const objectsOf = new Map<string, number>()
	const subjectsOf = new Map<string, number>()
	const counted = new Set<string>()
	const end = (predicate: string, instanceId: string) => `${predicate}\n${instanceId}`
	relations.forEach(({ subjectId, objectId, predicateUri }) => {
		if (!subjectId || !objectId || subjectId === objectId) return
		const predicate = predicateUri ?? ''
		const key = `${end(predicate, subjectId)}\n${objectId}`
		if (counted.has(key)) return
		counted.add(key)
		objectsOf.set(end(predicate, subjectId), (objectsOf.get(end(predicate, subjectId)) ?? 0) + 1)
		subjectsOf.set(end(predicate, objectId), (subjectsOf.get(end(predicate, objectId)) ?? 0) + 1)
	})
	const isCrossLink = (predicate: string, subjectId: string, objectId: string) =>
		(objectsOf.get(end(predicate, subjectId)) ?? 0) > 1 && (subjectsOf.get(end(predicate, objectId)) ?? 0) > 1

	// Every two related instances of different classes once, however many relations join them: the
	// pairs that may hold one another, and every pair, cross links included.
	const seen = new Set<number>()
	const holding = new Set<number>()
	const pairs: number[] = []
	const allPairs: number[] = []
	relations.forEach(({ subjectId, objectId, predicateUri }) => {
		const a = subjectId ? indexOf.get(subjectId) : undefined
		const b = objectId ? indexOf.get(objectId) : undefined
		if (a === undefined || b === undefined || classOf[a] === classOf[b]) return
		const key = a < b ? a * count + b : b * count + a
		if (!seen.has(key)) {
			seen.add(key)
			allPairs.push(a, b)
		}
		if (holding.has(key) || isCrossLink(predicateUri ?? '', subjectId!, objectId!)) return
		holding.add(key)
		pairs.push(a, b)
	})

	// Partners of each class per instance, then on average per class over the instances that have any.
	const partnersOfInstance = new Map<number, number>()
	const tally = (instance: number, partner: number) => {
		const key = instance * classes + classOf[partner]
		partnersOfInstance.set(key, (partnersOfInstance.get(key) ?? 0) + 1)
	}
	for (let at = 0; at < pairs.length; at += 2) {
		tally(pairs[at], pairs[at + 1])
		tally(pairs[at + 1], pairs[at])
	}
	const partnerSum = new Float64Array(classes * classes)
	const withPartners = new Float64Array(classes * classes)
	partnersOfInstance.forEach((partners, key) => {
		const classPair = classOf[Math.floor(key / classes)] * classes + (key % classes)
		partnerSum[classPair] += partners
		withPartners[classPair] += 1
	})
	const fanOut = (from: number, to: number) => {
		const instancesWithPartners = withPartners[from * classes + to]
		return instancesWithPartners ? partnerSum[from * classes + to] / instancesWithPartners : 0
	}
	const relatedClasses = classKeys.map((_, from) => classKeys.filter((__, to) => withPartners[from * classes + to] > 0).length)

	/** Of two classes related one to one, whether a is above b: related to more classes, then fewer instances, then by name. */
	const isAboveOneToOne = (a: number, b: number): boolean => {
		if (relatedClasses[a] !== relatedClasses[b]) return relatedClasses[a] > relatedClasses[b]
		if (classSize[a] !== classSize[b]) return classSize[a] < classSize[b]
		return classKeys[a] < classKeys[b]
	}

	const links: ClassLink[] = []
	const oneToOne: [number, number][] = []
	for (let a = 0; a < classes; a++) {
		for (let b = a + 1; b < classes; b++) {
			if (!withPartners[a * classes + b]) continue
			const ab = fanOut(a, b)
			const ba = fanOut(b, a)
			if (ab > MANY && ba > MANY) continue
			if (ab > MANY) links.push({ parent: a, child: b, fanOut: ab })
			else if (ba > MANY) links.push({ parent: b, child: a, fanOut: ba })
			else oneToOne.push([a, b])
		}
	}

	// The clearest holding first; a link that would close a circle of classes is left out.
	const linkName = (link: ClassLink) => `${classKeys[link.parent]}\n${classKeys[link.child]}`
	links.sort((x, y) => y.fanOut - x.fanOut || (linkName(x) < linkName(y) ? -1 : 1))
	const parentClasses = classKeys.map(() => new Set<number>())
	const reaches = (from: number, to: number, visited = new Set<number>()): boolean => {
		if (from === to) return true
		if (visited.has(from)) return false
		visited.add(from)
		return [...parentClasses[from]].some(parent => reaches(parent, to, visited))
	}
	/** Adds the link unless it would close a circle; whether it did. */
	const addLink = (parent: number, child: number): boolean => {
		if (reaches(parent, child)) return false
		parentClasses[child].add(parent)
		return true
	}
	links.forEach(({ parent, child }) => addLink(parent, child))

	// Classes related one to one, once the holdings are known. Round by round from the held classes:
	// a class placed in an earlier round holds its partner that is not placed yet. Pairs placed in
	// the same round, or never, by the instances they hold, then by isAboveOneToOne.
	const holdsInstances = classKeys.map((_, classIndex) => {
		const below = new Set<number>()
		const visit = (at: number) =>
			parentClasses.forEach((parents, child) => {
				if (parents.has(at) && !below.has(child)) {
					below.add(child)
					visit(child)
				}
			})
		visit(classIndex)
		return [...below].reduce((sum, child) => sum + classSize[child], 0)
	})
	const isAbove = (a: number, b: number): boolean =>
		holdsInstances[a] !== holdsInstances[b] ? holdsInstances[a] > holdsInstances[b] : isAboveOneToOne(a, b)
	const pairName = ([a, b]: [number, number]) => `${classKeys[a]}\n${classKeys[b]}`
	let open = [...oneToOne].sort((x, y) => (pairName(x) < pairName(y) ? -1 : 1))
	const placed = new Set(classKeys.map((_, classIndex) => classIndex).filter(classIndex => parentClasses[classIndex].size > 0))
	for (let placedLastRound = placed.size; placedLastRound > 0; ) {
		const next = new Set<number>()
		open = open.filter(([a, b]) => {
			if (placed.has(a) === placed.has(b)) return true
			const [parent, child] = placed.has(a) ? [a, b] : [b, a]
			if (addLink(parent, child)) next.add(child)
			return false
		})
		next.forEach(classIndex => placed.add(classIndex))
		placedLastRound = next.size
	}
	open.forEach(([a, b]) => (isAbove(a, b) ? addLink(a, b) : addLink(b, a)))

	/** Levels above the class, along the longest way up, so that a class lies below every class above it. */
	const depths: (number | undefined)[] = []
	const depthOf = (classIndex: number): number => {
		const known = depths[classIndex]
		if (known !== undefined) return known
		const depth = Math.max(-1, ...[...parentClasses[classIndex]].map(depthOf)) + 1
		depths[classIndex] = depth
		return depth
	}

	const parentOf = new Int32Array(count).fill(-1)
	const consider = (child: number, candidate: number) => {
		if (!parentClasses[classOf[child]].has(classOf[candidate])) return

		// The nearest class above wins, and among instances of one class the first by id, so that the
		// same graph always hangs together the same way.
		const current = parentOf[child]
		if (current < 0) {
			parentOf[child] = candidate
			return
		}
		const currentDepth = depthOf(classOf[current])
		const candidateDepth = depthOf(classOf[candidate])
		if (candidateDepth > currentDepth || (candidateDepth === currentDepth && ids[candidate] < ids[current])) {
			parentOf[child] = candidate
		}
	}
	for (let at = 0; at < pairs.length; at += 2) {
		consider(pairs[at], pairs[at + 1])
		consider(pairs[at + 1], pairs[at])
	}
	anchor(count, allPairs, parentOf, instance => parentClasses[classOf[instance]], instance => classOf[instance], depthOf, ids)
	joinSmallTrees(count, allPairs, parentOf, instance => classOf[instance], depthOf, ids)

	return {
		parentOf: instanceId => {
			const index = indexOf.get(instanceId)
			const parent = index === undefined ? -1 : parentOf[index]
			return parent < 0 ? undefined : ids[parent]
		},
	}
}

/**
 * Hangs the trees whose way up ends below the top classes under a related instance whose way up
 * reaches the top. The instance at the top of such a tree goes under any related instance that
 * reaches it, one of a class above its own first. Where it has none, a child of it that is related
 * to such an instance of a class above its own goes there first, and the instance follows on the
 * next round. Only what does not reach the top moves, and only under what does, so no circle can
 * arise; rounds repeat until nothing moves.
 */
const anchor = (
	count: number,
	pairs: readonly number[],
	parentOf: Int32Array,
	parentClassesOf: (instance: number) => ReadonlySet<number>,
	classOf: (instance: number) => number,
	depthOf: (classIndex: number) => number,
	ids: readonly string[],
) => {
	const neighbours: number[][] = Array.from({ length: count }, () => [])
	for (let at = 0; at < pairs.length; at += 2) {
		neighbours[pairs[at]].push(pairs[at + 1])
		neighbours[pairs[at + 1]].push(pairs[at])
	}

	// Per round: 0 not known yet, 1 reaches the top, 2 ends below it.
	const reach = new Uint8Array(count)
	const reachesTop = (instance: number): boolean => {
		const way: number[] = []
		let at = instance
		while (reach[at] === 0 && parentOf[at] >= 0) {
			way.push(at)
			at = parentOf[at]
		}
		const known = reach[at] || (parentOf[at] < 0 && parentClassesOf(at).size === 0 ? 1 : 2)
		reach[at] = known
		way.forEach(on => (reach[on] = known))
		return known === 1
	}

	/** The related instance to hang under: one that reaches the top, of a class above first, then the deepest class, then by id. */
	const bestAnchor = (instance: number, onlyAbove: boolean): number => {
		const above = parentClassesOf(instance)
		let best = -1
		let bestAbove = false
		for (const candidate of neighbours[instance]) {
			if (!reachesTop(candidate)) continue
			const isAbove = above.has(classOf(candidate))
			if (onlyAbove && !isAbove) continue
			const better =
				best < 0 ||
				(isAbove && !bestAbove) ||
				(isAbove === bestAbove &&
					(depthOf(classOf(candidate)) > depthOf(classOf(best)) ||
						(depthOf(classOf(candidate)) === depthOf(classOf(best)) && ids[candidate] < ids[best])))
			if (better) {
				best = candidate
				bestAbove = isAbove
			}
		}
		return best
	}

	for (let moved = true; moved; ) {
		moved = false
		reach.fill(0)
		const loose: number[] = []
		for (let instance = 0; instance < count; instance++) {
			if (parentOf[instance] < 0 && !reachesTop(instance)) loose.push(instance)
		}
		loose.forEach(top => {
			const target = bestAnchor(top, false)
			if (target >= 0) {
				parentOf[top] = target
				moved = true
			}
		})
		if (moved || loose.length === 0) continue
		const isLoose = new Set(loose)
		for (let instance = 0; instance < count; instance++) {
			if (!isLoose.has(parentOf[instance])) continue
			const target = bestAnchor(instance, true)
			if (target >= 0) {
				parentOf[instance] = target
				moved = true
			}
		}
	}
}

/**
 * Hangs the top of a tree that is joined to only one bigger tree under the deepest instance there
 * that holds most of the instances it is joined to: a document about a plant under the plant. Where
 * that is the highest instance it is joined to, or none holds most, it goes under the parent of the
 * highest one instead: the file and project of an upload beside the site. Not when the tree holds
 * more than its top and the bigger one has an instance of the top's class. Rounds repeat until
 * nothing moves, so that a document about a plant and its zones follows the zone that moved in
 * before it. Trees only move into bigger ones, so no circle can arise.
 */
const joinSmallTrees = (
	count: number,
	pairs: readonly number[],
	parentOf: Int32Array,
	classOf: (instance: number) => number,
	depthOf: (classIndex: number) => number,
	ids: readonly string[],
) => {
	for (let moved = true; moved; ) {
		moved = joinSmallTreesOnce(count, pairs, parentOf, classOf, depthOf, ids)
	}
}

/** One round of joinSmallTrees; whether a tree moved. */
const joinSmallTreesOnce = (
	count: number,
	pairs: readonly number[],
	parentOf: Int32Array,
	classOf: (instance: number) => number,
	depthOf: (classIndex: number) => number,
	ids: readonly string[],
): boolean => {
	const rootOf = new Int32Array(count).fill(-1)
	const findRoot = (instance: number): number => {
		const way: number[] = []
		let at = instance
		while (rootOf[at] < 0 && parentOf[at] >= 0) {
			way.push(at)
			at = parentOf[at]
		}
		const root = rootOf[at] >= 0 ? rootOf[at] : at
		rootOf[at] = root
		way.forEach(on => (rootOf[on] = root))
		return root
	}

	const size = new Map<number, number>()
	const classesIn = new Map<number, Set<number>>()
	for (let instance = 0; instance < count; instance++) {
		const root = findRoot(instance)
		size.set(root, (size.get(root) ?? 0) + 1)
		const classes = classesIn.get(root) ?? new Set<number>()
		classes.add(classOf(instance))
		classesIn.set(root, classes)
	}

	// Per tree, the other trees it is joined to, each with the highest instance joined there and all of them.
	const joins = new Map<number, Map<number, { highest: number; partners: number[] }>>()
	const isHigher = (a: number, b: number) =>
		depthOf(classOf(a)) < depthOf(classOf(b)) || (depthOf(classOf(a)) === depthOf(classOf(b)) && ids[a] < ids[b])
	const join = (root: number, otherRoot: number, instance: number) => {
		const others = joins.get(root) ?? new Map<number, { highest: number; partners: number[] }>()
		const current = others.get(otherRoot)
		if (current === undefined) others.set(otherRoot, { highest: instance, partners: [instance] })
		else {
			current.partners.push(instance)
			if (isHigher(instance, current.highest)) current.highest = instance
		}
		joins.set(root, others)
	}
	const levelOf = (instance: number) => {
		let level = 0
		for (let at = parentOf[instance]; at >= 0; at = parentOf[at]) level++
		return level
	}
	/** The deepest instance holding more than half of the partners, itself included, or -1. */
	const holderOfMost = (partners: readonly number[]): number => {
		const held = new Map<number, number>()
		partners.forEach(partner => {
			for (let at = partner; at >= 0; at = parentOf[at]) held.set(at, (held.get(at) ?? 0) + 1)
		})
		let best = -1
		let bestLevel = -1
		held.forEach((holds, instance) => {
			if (holds * 2 <= partners.length) return
			const level = levelOf(instance)
			if (level > bestLevel) {
				best = instance
				bestLevel = level
			}
		})
		return best
	}
	for (let at = 0; at < pairs.length; at += 2) {
		const a = rootOf[pairs[at]]
		const b = rootOf[pairs[at + 1]]
		if (a === b) continue
		join(a, b, pairs[at + 1])
		join(b, a, pairs[at])
	}

	const moves: [number, number][] = []
	joins.forEach((others, root) => {
		const bigger = [...others].filter(([other]) => size.get(other)! > size.get(root)!)
		if (bigger.length !== 1) return
		const [[other, { highest, partners }]] = bigger
		if (size.get(root)! > 1 && classesIn.get(other)!.has(classOf(root))) return
		const holder = holderOfMost(partners)
		moves.push([root, holder >= 0 && holder !== highest ? holder : parentOf[highest] >= 0 ? parentOf[highest] : highest])
	})
	moves.forEach(([root, under]) => (parentOf[root] = under))
	return moves.length > 0
}
