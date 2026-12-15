// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { SimulationLinkDatum, SimulationNodeDatum, forceCollide, forceLink, forceManyBody, forceSimulation, forceX, forceY } from 'd3-force'
import { HierarchyCircularNode, hierarchy, pack, packEnclose } from 'd3-hierarchy'
import { buildHierarchy } from './stillHierarchy'

/**
 * A layout of the whole graph that holds still: worked out once for the data, not run while it is
 * looked at. What belongs together is packed as circles within circles, and only the outermost
 * circles are placed by forces - a few hundred bodies instead of tens of thousands of instances, so
 * that a use case of 100,000 instances is laid out in about two seconds.
 *
 * What belongs together depends on the grouping:
 * - hierarchy: the instances hanging under one another (see stillHierarchy) - the spaces of a storey
 *   around it, the storeys of a building around that;
 * - class: the instances of a class in one circle, siblings next to each other;
 * - guideline: the classes of a guideline in one circle, their instances within them.
 * Far out, a circle reads as one bubble; close in, as the instances in it.
 */

export const STILL_GROUP_BY_VALUES = ['hierarchy', 'class', 'guideline'] as const
export type StillGroupBy = (typeof STILL_GROUP_BY_VALUES)[number]

export interface StillLayoutInstance {
	id?: string | null
	name?: string | null
	classificationId?: string | null
	classificationName?: string | null
	guidelineName?: string | null
}

export interface StillLayoutRelation {
	subjectId?: string | null
	objectId?: string | null
	/** Required, so that no caller leaves it out: the hierarchy counts the partners per predicate. */
	predicateUri: string | null | undefined
}

/** A circle drawn around what belongs together, with its name. */
export interface StillRegion {
	key: string
	label: string
	x: number
	y: number
	r: number
	/** 0 for an outermost circle, 1 for one inside it, and so on. */
	depth: number
	/** The class the region stands for, when it stands for one; it takes its colour. */
	classKey?: string
	/** Grouped by hierarchy: holds only the instances of its class with nothing above or below them. */
	loose?: boolean
	/** For a group inside a group, such as a class within its guideline: the key of the one around it. */
	parentKey?: string
	/** For a tree of the hierarchy: the instance at its top, which it moves with, and where its centre lies from there. */
	anchor?: { id: string; dx: number; dy: number }
	count: number
}

export interface StillLayout {
	/** Position and radius of every instance, in graph units; an instance alone has radius 1. */
	positions: Map<string, { x: number; y: number; size: number }>
	regions: StillRegion[]
	/** The instance each instance hangs under, whatever the grouping; for moving it with what it holds. */
	parentOf: (instanceId: string) => string | undefined
	/** How long the steps took, in milliseconds. */
	timings: { hierarchy: number; pack: number; place: number }
}

/** Radius of an instance with nothing hanging under it. */
const LEAF_RADIUS = 1

/** Room between circles of one group, and between the outermost circles. */
const PACK_PADDING = 0.6
const BODY_GAP = 6

/** Steps the outermost circles are placed in: enough to settle a few hundred of them. */
const BODY_TICKS = 200

/** Outermost circles placed with every step; more get fewer steps, so that placing them stays near a second. */
const FULL_TICK_BODIES = 2000

/**
 * Instances a tree inside another tree holds at least to be drawn with a circle and name around it.
 * A tree at the top always has one, so that a small building stands out next to a large portfolio.
 */
const NAMED_TREE_SIZE = 10

/**
 * Share of the tree around it above which a tree counts as that tree: it gets no circle of its own,
 * which would draw a second ring along the first, and dragging it drags the tree around it.
 */
export const NEARLY_ALL = 0.9

/**
 * Radius of an instance that others hang under: larger the more it holds, so that a building
 * stands out from its storeys and a storey from its spaces, and its name shows first.
 */
const parentRadius = (descendants: number) => LEAF_RADIUS + 0.6 * Math.log2(1 + descendants)

/** Room round an instance in a circle grown after the layout. */
const GROW_PADDING = 1

/** A circle to pack: an instance, the instance itself among what hangs under it, or a group. */
interface PackDatum {
	id: string
	self?: boolean
	group?: { label: string; classKey?: string; loose?: boolean }
	children?: PackDatum[]
}

interface Body extends SimulationNodeDatum {
	id: string
	r: number
}

const classKeyOf = (instance: StillLayoutInstance) => instance.classificationId ?? instance.classificationName ?? ''

const median = (values: number[]) => {
	const sorted = [...values].sort((a, b) => a - b)
	const middle = sorted.length >> 1
	return sorted.length % 2 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2
}

/**
 * Lays the instances out. With places known, as stored for the board, every outermost circle holding
 * an instance with a place lies where its instances were put - moved by how far they lie, by the
 * median, from where the packing put them - and only circles holding none are placed by the forces,
 * around those. An instance without a place then lies with what it belongs to, and the circles stay
 * round what they hold even after the layout of the data changed.
 */
export const computeStillLayout = (
	instances: readonly StillLayoutInstance[],
	relations: readonly StillLayoutRelation[],
	groupBy: StillGroupBy = 'hierarchy',
	known?: (instanceId: string) => { x: number; y: number } | undefined,
): StillLayout => {
	const started = performance.now()
	const tree = buildHierarchy(instances, relations)
	const ids = instances.flatMap(instance => (instance.id ? [instance.id] : []))
	const byId = new Map(instances.flatMap(instance => (instance.id ? [[instance.id, instance] as const] : [])))
	const childrenOf = new Map<string, string[]>()
	const roots: string[] = []
	ids.forEach(id => {
		const parent = tree.parentOf(id)
		if (parent === undefined) {
			roots.push(id)
			return
		}
		const children = childrenOf.get(parent)
		if (children) children.push(id)
		else childrenOf.set(parent, [id])
	})
	const descendants = new Map<string, number>()
	const countBelow = (id: string): number => {
		const known = descendants.get(id)
		if (known !== undefined) return known
		const total = (childrenOf.get(id) ?? []).reduce((sum, child) => sum + 1 + countBelow(child), 0)
		descendants.set(id, total)
		return total
	}
	const rootCache = new Map<string, string>()
	const rootOf = (id: string): string => {
		const cached = rootCache.get(id)
		if (cached !== undefined) return cached
		const parent = tree.parentOf(id)
		const root = parent === undefined ? id : rootOf(parent)
		rootCache.set(id, root)
		return root
	}
	const afterHierarchy = performance.now()

	// The outermost circles, each with what it holds.
	const bodies: { id: string; datum: PackDatum; memberOf: (id: string) => boolean }[] = []
	const instanceDatum = (id: string): PackDatum => {
		const children = groupBy === 'hierarchy' ? childrenOf.get(id) : undefined
		// The instance itself goes first, so that it sits in the middle of what hangs under it.
		return children ? { id, children: [{ id, self: true }, ...children.map(instanceDatum)] } : { id }
	}
	/** The instances of a class, siblings next to each other as their parents come in order. */
	const classDatum = (key: string, members: string[]): PackDatum => {
		const sorted = members
			.map(id => ({ id, order: `${rootOf(id)}|${tree.parentOf(id) ?? ''}|${byId.get(id)?.name ?? ''}` }))
			.sort((a, b) => (a.order < b.order ? -1 : a.order > b.order ? 1 : 0))
		const first = byId.get(members[0])
		return {
			id: `class:${key}`,
			group: { label: first?.classificationName || key || 'Unclassified', classKey: key },
			children: sorted.map(({ id }) => ({ id })),
		}
	}

	if (groupBy === 'hierarchy') {
		// Instances with nothing above or below them share one circle per class: placed one by one, the
		// tens of thousands an import brings before their relations would take minutes.
		const loose = new Map<string, string[]>()
		roots.forEach(root => {
			if (childrenOf.has(root)) {
				bodies.push({ id: root, datum: instanceDatum(root), memberOf: id => rootOf(id) === root })
				return
			}
			const key = classKeyOf(byId.get(root)!)
			const members = loose.get(key)
			if (members) members.push(root)
			else loose.set(key, [root])
		})
		loose.forEach((members, key) => {
			if (members.length === 1) bodies.push({ id: members[0], datum: { id: members[0] }, memberOf: id => id === members[0] })
			else {
				const datum = classDatum(key, members)
				bodies.push({ id: datum.id, datum: { ...datum, group: { ...datum.group!, loose: true } }, memberOf: () => false })
			}
		})
	} else {
		const byClass = new Map<string, string[]>()
		ids.forEach(id => {
			const key = classKeyOf(byId.get(id)!)
			const members = byClass.get(key)
			if (members) members.push(id)
			else byClass.set(key, [id])
		})
		if (groupBy === 'class') {
			byClass.forEach((members, key) => bodies.push({ id: `class:${key}`, datum: classDatum(key, members), memberOf: () => false }))
		} else {
			const byGuideline = new Map<string, string[]>()
			byClass.forEach((members, key) => {
				const guideline = byId.get(members[0])?.guidelineName || 'No guideline'
				const classes = byGuideline.get(guideline)
				if (classes) classes.push(key)
				else byGuideline.set(guideline, [key])
			})
			byGuideline.forEach((classes, guideline) =>
				bodies.push({
					id: `guideline:${guideline}`,
					datum: {
						id: `guideline:${guideline}`,
						group: { label: guideline },
						children: classes.map(key => classDatum(key, byClass.get(key)!)),
					},
					memberOf: () => false,
				}),
			)
		}
	}

	// Every body packed on its own, around the origin.
	const local = new Map<string, { x: number; y: number; size: number }>()
	const localRegions = new Map<string, StillRegion[]>()
	const bodyRadius = new Map<string, number>()
	const bodyOf = new Map<string, string>()
	const packer = pack<PackDatum>()
		.padding(PACK_PADDING)
		.radius(leaf => {
			const datum = leaf.data
			if (datum.self) return parentRadius(countBelow(datum.id))
			return groupBy === 'hierarchy' || !childrenOf.has(datum.id) ? LEAF_RADIUS : parentRadius(countBelow(datum.id))
		})
	bodies.forEach(body => {
		const root = hierarchy<PackDatum>(body.datum, datum => datum.children)
		root.count()
		const packed: HierarchyCircularNode<PackDatum> = packer(root)
		const ox = packed.x
		const oy = packed.y
		const regions: StillRegion[] = []
		const named = new Map<HierarchyCircularNode<PackDatum>, number>()
		packed.each(circle => {
			const datum = circle.data
			if (datum.group) {
				regions.push({
					key: datum.id,
					label: datum.group.label,
					x: circle.x - ox,
					y: circle.y - oy,
					r: circle.r,
					depth: circle.depth,
					classKey: datum.group.classKey,
					loose: datum.group.loose,
					parentKey: circle.parent?.data.group ? circle.parent.data.id : undefined,
					count: circle.value ?? 0,
				})
				return
			}
			if (circle.children && !datum.self) {
				// A tree of the hierarchy is named after the instance at its top, once it holds enough and
				// is more than nearly all of the named tree around it.
				const held = countBelow(datum.id) + 1
				let around = circle.parent
				while (around && !named.has(around)) around = around.parent
				const aroundHeld = around ? named.get(around)! : Infinity
				if ((circle.depth === 0 || held >= NAMED_TREE_SIZE) && held < aroundHeld * NEARLY_ALL) {
					named.set(circle, held)
					const top = byId.get(datum.id)
					regions.push({
						key: `tree:${datum.id}`,
						label: top?.name || top?.classificationName || '',
						x: circle.x - ox,
						y: circle.y - oy,
						r: circle.r,
						depth: circle.depth,
						anchor: { id: datum.id, dx: 0, dy: 0 },
						count: held,
					})
				}
				return
			}
			local.set(datum.id, { x: circle.x - ox, y: circle.y - oy, size: circle.r })
			bodyOf.set(datum.id, body.id)
		})
		// The instance at the top of a tree is placed after its circle; the circle keeps its distance to it.
		regions.forEach(region => {
			const top = region.anchor && local.get(region.anchor.id)
			if (region.anchor && top) region.anchor = { id: region.anchor.id, dx: region.x - top.x, dy: region.y - top.y }
		})
		localRegions.set(body.id, regions)
		bodyRadius.set(body.id, packed.r)
	})
	const afterPack = performance.now()

	// The bodies placed by the relations between them: the buildings of a portfolio around it, the
	// classes related most next to each other.
	const placed: Body[] = bodies
		.map(({ id }) => ({ id, r: bodyRadius.get(id) ?? LEAF_RADIUS }))
		.sort((a, b) => b.r - a.r || a.id.localeCompare(b.id))
	const meanRadius = placed.reduce((sum, body) => sum + body.r, 0) / Math.max(1, placed.length)
	placed.forEach((body, index) => {
		const angle = index * Math.PI * (3 - Math.sqrt(5))
		const distance = 2.2 * meanRadius * Math.sqrt(index)
		body.x = Math.cos(angle) * distance
		body.y = Math.sin(angle) * distance
	})

	const offsets = new Map<string, { dx: number[]; dy: number[] }>()
	if (known) {
		local.forEach((own, id) => {
			const at = known(id)
			const body = bodyOf.get(id)
			if (!at || body === undefined) return
			const entry = offsets.get(body) ?? { dx: [], dy: [] }
			entry.dx.push(at.x - own.x)
			entry.dy.push(at.y - own.y)
			offsets.set(body, entry)
		})
	}
	placed.forEach(body => {
		const offset = offsets.get(body.id)
		if (!offset) return
		body.x = body.fx = median(offset.dx)
		body.y = body.fy = median(offset.dy)
	})

	const linkCounts = new Map<string, { source: string; target: string; count: number }>()
	relations.forEach(({ subjectId, objectId }) => {
		if (!subjectId || !objectId) return
		const a = bodyOf.get(subjectId)
		const b = bodyOf.get(objectId)
		if (a === undefined || b === undefined || a === b) return
		const key = a < b ? `${a}|${b}` : `${b}|${a}`
		const link = linkCounts.get(key)
		if (link) link.count++
		else linkCounts.set(key, { source: a, target: b, count: 1 })
	})
	const links = [...linkCounts.values()]
	const linked = new Set(links.flatMap(link => [link.source, link.target]))

	// A circle placed anew starts next to the placed ones it is related to.
	if (offsets.size > 0) {
		const byId = new Map(placed.map(body => [body.id, body]))
		const near = new Map<Body, Body[]>()
		links.forEach(({ source, target }) => {
			const a = byId.get(source)!
			const b = byId.get(target)!
			const tie = (free: Body, anchor: Body) => {
				const anchors = near.get(free)
				if (anchors) anchors.push(anchor)
				else near.set(free, [anchor])
			}
			if (a.fx === undefined && b.fx !== undefined) tie(a, b)
			if (b.fx === undefined && a.fx !== undefined) tie(b, a)
		})
		near.forEach((anchors, body) => {
			body.x = anchors.reduce((sum, anchor) => sum + anchor.x!, 0) / anchors.length + body.r
			body.y = anchors.reduce((sum, anchor) => sum + anchor.y!, 0) / anchors.length + body.r
		})
	}

	if (placed.length > 1 && offsets.size < placed.length) {
		// forceLink resolves the ids to the bodies before it asks for distances.
		const simulation = forceSimulation(placed)
			.stop()
			.force(
				'links',
				forceLink<Body, SimulationLinkDatum<Body>>(links)
					.id(body => body.id)
					.distance(link => (link.source as Body).r + (link.target as Body).r + BODY_GAP)
					.strength(0.4),
			)
			// Reaching only so far, so that a small part of the graph unrelated to the rest is not driven
			// off to a distance that leaves the whole picture mostly empty.
			.force(
				'charge',
				forceManyBody<Body>()
					.strength(body => -Math.max(20, body.r * body.r * 1.2))
					.distanceMax(6 * (placed[0]?.r ?? meanRadius)),
			)
			.force('room', forceCollide<Body>(body => body.r + BODY_GAP / 2))
			// A body related to no other is held by nothing else and would drift off to the edge.
			.force('x', forceX<Body>(0).strength(body => (linked.has(body.id) ? 0.04 : 0.3)))
			.force('y', forceY<Body>(0).strength(body => (linked.has(body.id) ? 0.04 : 0.3)))
		const ticks = Math.max(30, Math.min(BODY_TICKS, Math.round((BODY_TICKS * FULL_TICK_BODIES) / placed.length)))
		for (let tick = 0; tick < ticks; tick++) simulation.tick()
	}

	const at = new Map(placed.map(body => [body.id, body]))
	const positions = new Map<string, { x: number; y: number; size: number }>()
	ids.forEach(id => {
		const own = local.get(id)
		const body = at.get(bodyOf.get(id) ?? '')
		if (!own || !body) return
		positions.set(id, { x: (body.x ?? 0) + own.x, y: (body.y ?? 0) + own.y, size: own.size })
	})
	const regions: StillRegion[] = []
	localRegions.forEach((list, bodyId) => {
		const body = at.get(bodyId)
		list.forEach(region => regions.push({ ...region, x: region.x + (body?.x ?? 0), y: region.y + (body?.y ?? 0) }))
	})
	const finished = performance.now()

	return {
		positions,
		regions,
		parentOf: id => tree.parentOf(id),
		timings: { hierarchy: afterHierarchy - started, pack: afterPack - afterHierarchy, place: finished - afterPack },
	}
}

/** The instances as they are drawn now, in the order they are given in, for circles grown round them. */
export interface StillPlacement {
	x: Float32Array
	y: Float32Array
	/** The radius the layout gave each, 1 for one added since. */
	size: Float32Array
	/** The instance each hung under in the last layout, as an index: -1 for none, -2 for one not laid out, -3 for one gone. */
	laidOutParents: Int32Array
}

export interface StillGrowth {
	regions: StillRegion[]
	parentOf: (instanceId: string) => string | undefined
	/** The radius of instances added since the layout that now hold others. */
	sizes: Map<string, number>
}

/**
 * The circles of the hierarchy after instances were added or related since the layout, with nothing
 * moved: a circle of the layout keeps its place and grows round what came into it, and a tree that
 * is new, or now holds enough to be named, gets a circle round what it holds. Circles of classes
 * stay as laid out.
 */
export const growStillRegions = (
	instances: readonly StillLayoutInstance[],
	relations: readonly StillLayoutRelation[],
	placement: StillPlacement,
	current: readonly StillRegion[],
): StillGrowth => {
	const tree = buildHierarchy(instances, relations)
	const ids = instances.map(instance => instance.id ?? '')
	const indexOf = new Map(ids.map((id, index) => [id, index]))
	const parentIndex = new Int32Array(ids.length).fill(-1)
	const childrenOf = new Map<number, number[]>()
	const roots: number[] = []
	ids.forEach((id, index) => {
		const parent = id ? tree.parentOf(id) : undefined
		const at = parent === undefined ? undefined : indexOf.get(parent)
		if (at === undefined) {
			roots.push(index)
			return
		}
		parentIndex[index] = at
		const children = childrenOf.get(at)
		if (children) children.push(index)
		else childrenOf.set(at, [index])
	})
	const below = new Int32Array(ids.length).fill(-1)
	const countBelow = (index: number): number => {
		if (below[index] >= 0) return below[index]
		const total = (childrenOf.get(index) ?? []).reduce((sum, child) => sum + 1 + countBelow(child), 0)
		below[index] = total
		return total
	}

	// An instance added since grows with what it holds, as the layout would have made it.
	const sizes = new Map<string, number>()
	const radiusOf = (index: number) => {
		if (placement.laidOutParents[index] !== -2 || !childrenOf.has(index)) return placement.size[index]
		const size = parentRadius(countBelow(index))
		sizes.set(ids[index], size)
		return size
	}
	const circleOf = (index: number) => ({ x: placement.x[index], y: placement.y[index], r: radiusOf(index) + GROW_PADDING })
	const isNew = (index: number) => placement.laidOutParents[index] !== parentIndex[index]
	const circlesBelow = (index: number) => {
		const circles = []
		const stack = [index]
		while (stack.length > 0) {
			const at = stack.pop()!
			circles.push(circleOf(at))
			for (const child of childrenOf.get(at) ?? []) stack.push(child)
		}
		return circles
	}

	const byKey = new Map(current.map(region => [region.key, region]))
	const regions = current.filter(region => !region.anchor)
	/** Names trees as the layout does; returns what the circle around has to grow round. */
	const visit = (index: number, depth: number, aroundHeld: number): { x: number; y: number; r: number }[] => {
		const held = countBelow(index) + 1
		const named = childrenOf.has(index) && (depth === 0 || held >= NAMED_TREE_SIZE) && held < aroundHeld * NEARLY_ALL
		const fresh = isNew(index) ? [circleOf(index)] : []
		for (const child of childrenOf.get(index) ?? []) {
			for (const circle of visit(child, depth + 1, named ? held : aroundHeld)) fresh.push(circle)
		}
		if (!named) return fresh
		const key = `tree:${ids[index]}`
		const existing = byKey.get(key)
		if (existing && fresh.length === 0) {
			regions.push({ ...existing, count: held })
			return []
		}
		const enclosing = existing ? packEnclose([existing, ...fresh]) : packEnclose(circlesBelow(index))
		const r = existing ? enclosing.r : enclosing.r + PACK_PADDING
		const top = instances[index]
		regions.push({
			key,
			label: top.name || top.classificationName || '',
			x: enclosing.x,
			y: enclosing.y,
			r,
			depth,
			anchor: { id: ids[index], dx: enclosing.x - placement.x[index], dy: enclosing.y - placement.y[index] },
			count: held,
		})
		return [{ x: enclosing.x, y: enclosing.y, r: r + PACK_PADDING }]
	}
	roots.forEach(root => visit(root, 0, Infinity))

	return {
		regions,
		parentOf: id => {
			const index = indexOf.get(id)
			return index === undefined || parentIndex[index] < 0 ? undefined : ids[parentIndex[index]]
		},
		sizes,
	}
}
