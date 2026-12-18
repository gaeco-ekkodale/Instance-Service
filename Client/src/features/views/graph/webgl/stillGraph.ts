// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import Graph from 'graphology'
import Sigma from 'sigma'
import { createNodeBorderProgram } from '@sigma/node-border'
import type { NodeDisplayData, PartialButFor } from 'sigma/types'
import type { SigmaNodeEventPayload } from 'sigma/types'
import {
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
	InstanceService_Domain_Models_Enums_Accessibility as Accessibility,
} from '../../../../services/instance'
import { CONNECTABLE_BORDER_COLOR, NodeStyleContext, nodeLabel, nodeStyle, truncateUri } from '../utils/nodeStyle'
import { NEARLY_ALL, type StillRegion, StillPlacement } from './stillLayout'
import { StillIndex } from './stillIndex'
import {
	ARROW_FILL,
	BACKGROUND,
	CARD_RADIUS,
	Drawn,
	FONT,
	INSIDE_LABEL_RADIUS,
	LABEL_MIN_RADIUS,
	SELECTED_COLOR,
	addArrowHead,
	cardHalf,
	arrowLength,
	drawCard,
	drawRing,
	drawEdgeLabel,
	drawHoverBox,
	drawInstance,
	drawLabel,
	isCard,
	outsideLabelWidth,
	segment,
	type StillCardDetails,
} from './stillDraw'

/**
 * The whole graph drawn at once on the GPU, every instance always in its place. Zooming decides how
 * much is read: sizes are in graph units, so instances grow as the view comes closer, names appear
 * once they fit - inside the instance once it is large enough - relations get their names and
 * arrow heads, and up close an instance becomes a card. Nothing moves unless it is dragged.
 *
 * Instances are selected by clicking, Shift-clicking or drawing a lasso round them. The Create tool
 * leaves clicks to the caller and draws a relation from the instance it started at to the pointer.
 *
 * Free of React, so that it can be measured on its own.
 */

export type StillColorBy = 'access' | 'class' | 'guideline'
/** What the size of an instance tells: its place in the layout, or how many relations it has. */
export type StillSizeBy = 'layout' | 'relations'
/** What the pointer does: select and move, pan, draw a lasso, or create instances and relations. */
export type StillTool = 'select' | 'pan' | 'lasso' | 'create'

export interface StillGraphClass {
	key: string
	name: string
	count: number
	/** Fill and border of its instances and its region when coloured by class. */
	fill: string
	border: string
}

export interface StillPositions {
	/** In the order of the instances handed over. */
	x: Float32Array
	y: Float32Array
	size: Float32Array
	/** Index of the instance each one hangs under, -1 for none. */
	parents: Int32Array
}

export interface StillStyle {
	colorBy: StillColorBy
	sizeBy: StillSizeBy
	hiddenClasses: ReadonlySet<string>
	hiddenAccess: ReadonlySet<Accessibility>
	/** Marks instances whose values are not saved yet. */
	context: NodeStyleContext
	/** Whether dragging an instance takes along what hangs under it. */
	dragWithChildren: boolean
	/** Whether instances may be dragged at all; not where the places may only be read. */
	movable: boolean
	/**
	 * Whether relations between instances of different classes are left out, as when the graph is
	 * grouped by class: the lines between the regions stand for them, and a selection shows its own.
	 */
	hideEdgesBetweenClasses: boolean
}

/** A line between two regions, standing for the relations between what they hold. */
export interface StillRegionLink {
	from: string
	to: string
	count: number
}

export type StillPoint = { x: number; y: number }

export interface StillGraphCallbacks {
	/** With Shift held, the instance is to be added to the selection or taken out of it. */
	onNodeClick?: (instanceId: string, additive: boolean) => void
	/** An empty spot was clicked, in graph coordinates. */
	onStageClick?: (point: StillPoint, additive: boolean) => void
	/** A line was clicked: the two instances it joins, and where, in pixels of the container. */
	onEdgeClick?: (instanceIds: readonly [string, string], point: StillPoint) => void
	/** A card was double-clicked. */
	onNodeDoubleClick?: (instanceId: string) => void
	onNodeContextMenu?: (instanceId: string, point: StillPoint) => void
	/** Instances were dragged to new places; where they were before is handed along. */
	onNodesMoved?: (positions: Map<string, StillPoint>, before: Map<string, StillPoint>) => void
	/** A lasso was drawn round these instances. */
	onLasso?: (instanceIds: string[], additive: boolean) => void
	/** The instances drawn as cards changed, as the view moved; for reading what the cards show. */
	onCardsInView?: (instanceIds: string[]) => void
}

export interface StillGraph {
	readonly sigma: Sigma<StillNodeAttributes, StillEdgeAttributes>
	/**
	 * Takes over the instances and relations. With positions, everything is placed by them; without,
	 * only what is new is placed - next to what it is related to, or where the last empty spot was
	 * clicked - and everything else stays where it is.
	 */
	setData: (
		instances: readonly Instance[],
		relations: readonly InstanceRelation[],
		positions?: StillPositions,
		overrides?: ReadonlyMap<string, StillPoint>,
	) => void
	setRegions: (regions: readonly StillRegion[], links?: readonly StillRegionLink[]) => void
	/** What the cards show besides name and class, by instance; read for those in view. */
	setCardDetails: (details: ReadonlyMap<string, StillCardDetails>) => void
	/** Where the given instances are now and what the layout knew of them, with the circles where they are drawn now. */
	placementOf: (instanceIds: readonly string[]) => { placement: StillPlacement; regions: StillRegion[] }
	/**
	 * Takes over the circles and what hangs under what as worked out after the layout, with the radius
	 * of instances added since that now hold others.
	 */
	setGrowth: (parents: ReadonlyMap<string, string>, regions: readonly StillRegion[], sizes: ReadonlyMap<string, number>) => void
	/**
	 * Instances being created, which the server has not given an id yet, with their relations: drawn
	 * above the graph, placed as setData places new instances, until they arrive with setData.
	 */
	setCreating: (instances: readonly Instance[], relations: readonly InstanceRelation[]) => void
	setStyle: (style: StillStyle) => void
	setTool: (tool: StillTool) => void
	/** The next instance that arrives goes here, in graph coordinates, also one related on arrival. */
	placeNextAt: (point: StillPoint) => void
	/** Brings every instance into view, also those placed outside the first layout. */
	fit: () => void
	/**
	 * Lights the selected instances up, one of them with its neighbours; an empty list lets
	 * everything shine again.
	 */
	select: (instanceIds: readonly string[]) => void
	/** Takes the view to an instance and selects it. */
	focus: (instanceId: string) => void
	/** Selects an instance and zooms in on it until it is drawn as a card, as one just created. */
	zoomTo: (instanceId: string) => void
	/** Draws a relation from this instance to the pointer, until null is given. */
	setLinkSource: (instanceId: string | null) => void
	/** Which instances the relation being drawn may end at; null while that is not known. */
	setConnectable: (test: ((instanceId: string) => boolean) | null) => void
	/** A relation dropped and not yet created, drawn until it is given up or made. */
	setPendingLink: (link: { source: string; target: string } | null) => void
	/** Marks the line between two instances, as the one whose relations are looked at; null for none. */
	markEdge: (instanceIds: readonly [string, string] | null) => void
	/** Gives up a lasso, a relation or a move being drawn; whether there was one. */
	cancelGesture: () => boolean
	/** Shows a new name before the server has it. */
	rename: (instanceId: string, name: string) => void
	/** Puts instances to the given places, in graph coordinates. */
	moveNodes: (positions: ReadonlyMap<string, StillPoint>) => void
	neighboursOf: (instanceId: string) => string[]
	/** How large an instance is drawn, in graph units; 0 for one not in the graph. */
	sizeOf: (instanceId: string) => number
	/** Where an instance is, in graph coordinates; also one being created. */
	positionOf: (instanceId: string) => StillPoint | undefined
	/** Where an instance is drawn, in pixels of the container; undefined when it is not. */
	viewportPositionOf: (instanceId: string) => StillPoint | undefined
	/** The box an instance is drawn in, in pixels of the container: its card, or round its circle. */
	boxOf: (instanceId: string) => { x: number; y: number; halfWidth: number; halfHeight: number; card: boolean } | undefined
	destroy: () => void
}

// Opaque: sigma's canvases are composited with premultiplied alpha, which turns a translucent dark
// line on a light page almost white.
const EDGE_COLOR = '#C3CAD5'
const EDGE_LIT = 'rgba(0, 26, 74, 0.85)'
/** Pixels from a line within which a click hits it. */
const EDGE_HIT = 6

/** Edge width and border width, in graph units and parts of the radius. */
const EDGE_SIZE = 0.05
const BORDER = 0.12

/** Screen radius in pixels from which a circle inside another is drawn; it fades in over as much again. */
const NESTED_REGION_MIN = 40
/** Radius, in pixels, an outermost circle is drawn at least with, its name above it. */
const OUTER_REGION_MIN = 12
const BORDER_MARKED = 0.24

/**
 * The least width and height of the area the view is normalised to, in graph units: a lone instance
 * (radius 1) is then a small circle in the whole view, not a card filling it, and a few instances
 * can be zoomed out of until they are circles.
 */
const MIN_EXTENT = 64
/** The furthest the view zooms out, against the area of the layout; more when instances lie beyond it. */
const MAX_CAMERA_RATIO = 1.5

/** How long a resize of the container must rest before the selection is brought back into view, in milliseconds. */
const RESIZE_SETTLE_MS = 150

/** How far inside the edges of the view the selected instance counts as in view, in pixels. */
const KEEP_IN_VIEW_MARGIN = 24

type Box = { x: [number, number]; y: [number, number] }

/**
 * The box grown round its middle to the least extent; the box itself when it is as large. Sigma
 * scales by the larger of width and height.
 */
const atLeast = (box: Box, extent: number): Box => {
	if (Math.max(box.x[1] - box.x[0], box.y[1] - box.y[0]) >= extent) return box
	const grow = ([min, max]: [number, number]): [number, number] => {
		const middle = Number.isFinite(min + max) ? (min + max) / 2 : 0
		return [middle - extent / 2, middle + extent / 2]
	}
	return { x: grow(box.x), y: grow(box.y) }
}

/** Beyond these, the view is too far out for what is drawn per instance in view. */
const MAX_VIEW_CELLS = 4096
const MAX_VIEW_INSTANCES = 6000
/** Instances in view up to which relations get arrow heads and names. */
const MAX_EDGE_INSTANCES = 1500
const MAX_DRAWN_EDGES = 6000
/** Rendered radius of the instance a relation points at from which its head is drawn. */
const ARROW_MIN_RADIUS = 10
/** Names drawn at most while the view is far out. */
const MAX_FAR_LABELS = 3000

/** Shown in full, with their names, up to this many selected instances in view. */
const MAX_FULL_SELECTED = 400

const hsl = (hue: number, s: number, l: number): string => {
	const k = (n: number) => (n + hue / 30) % 12
	const a = s * Math.min(l, 1 - l)
	const channel = (n: number) => Math.round(255 * (l - a * Math.max(-1, Math.min(k(n) - 3, 9 - k(n), 1))))
	return `#${[channel(0), channel(8), channel(4)].map(c => c.toString(16).padStart(2, '0')).join('')}`
}

/** A colour per class, spread round the wheel by size, as hex (sigma reads no hsl). */
const classColors = (index: number) => {
	const hue = (205 + index * 137.508) % 360
	return { fill: hsl(hue, 0.7, 0.82), border: hsl(hue, 0.45, 0.42) }
}

/** The guidelines of the instances by size, coloured as classes are; keyed by name. */
export const guidelinesOf = (instances: readonly Instance[]): StillGraphClass[] => {
	const counts = new Map<string, number>()
	instances.forEach(instance => {
		const key = instance.guidelineName || 'No guideline'
		counts.set(key, (counts.get(key) ?? 0) + 1)
	})
	return [...counts]
		.sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
		.map(([key, count], index) => ({ key, name: key, count, ...classColors(index) }))
}

/** The classes of the instances by size, so that the largest get the first and most distinct colours. */
export const classesOf = (instances: readonly Instance[]): StillGraphClass[] => {
	const counts = new Map<string, { name: string; count: number }>()
	instances.forEach(instance => {
		const key = instance.classificationId ?? instance.classificationName ?? ''
		const entry = counts.get(key)
		if (entry) entry.count++
		else counts.set(key, { name: instance.classificationName || truncateUri(key) || 'Unclassified', count: 1 })
	})
	return [...counts]
		.sort((a, b) => b[1].count - a[1].count || a[0].localeCompare(b[0]))
		.map(([key, { name, count }], index) => ({ key, name, count, ...classColors(index) }))
}

type HoverData = PartialButFor<NodeDisplayData, 'x' | 'y' | 'size' | 'color'> & { caption?: string; subtitle?: string }

const BorderedNodeProgram = createNodeBorderProgram<StillNodeAttributes, StillEdgeAttributes>({
	borders: [
		{ size: { attribute: 'borderSize', defaultValue: BORDER }, color: { attribute: 'borderColor' } },
		{ size: { fill: true }, color: { attribute: 'color' } },
	],
	drawHover: ((context: CanvasRenderingContext2D, data: HoverData) => {
		if (isCard(data.size)) return
		drawHoverBox(context, data.x, data.y, data.size, data.caption ?? '', data.subtitle ?? '')
	}) as never,
})

/**
 * Leaves out instances drawn as cards, on the screen and when picking: the card is drawn on a
 * canvas above, and the GPU skips them without anything being uploaded again.
 */
const CardAwareNodeProgram = class extends BorderedNodeProgram {}
type WithDefinition = { getDefinition(): { VERTEX_SHADER_SOURCE: string } }
const borderedDefinition = (BorderedNodeProgram.prototype as unknown as WithDefinition).getDefinition
;(CardAwareNodeProgram.prototype as unknown as WithDefinition).getDefinition = function (this: WithDefinition) {
	const definition = borderedDefinition.call(this)
	return {
		...definition,
		VERTEX_SHADER_SOURCE: definition.VERTEX_SHADER_SOURCE.replace(
			'void main() {',
			`void main() {\n  if (a_size / u_sizeRatio >= ${CARD_RADIUS.toFixed(1)}) { gl_Position = vec4(2.0, 2.0, 2.0, 1.0); return; }`,
		),
	}
}

/** Whether a point lies inside a polygon, by the even-odd rule. */
const inside = (x: number, y: number, polygon: readonly StillPoint[]) => {
	let within = false
	for (let i = 0, j = polygon.length - 1; i < polygon.length; j = i++) {
		const a = polygon[i]
		const b = polygon[j]
		if (a.y > y !== b.y > y && x < ((b.x - a.x) * (y - a.y)) / (b.y - a.y) + a.x) within = !within
	}
	return within
}

const differs = <T extends object>(current: T, next: Partial<T>) => {
	for (const key in next) if (next[key] !== current[key]) return true
	return false
}

const median = (values: number[]) => {
	if (values.length === 0) return 1
	const sorted = [...values].sort((a, b) => a - b)
	return sorted[Math.floor(sorted.length / 2)]
}

/** What the graph keeps per instance and per line between two instances. */
export interface StillNodeAttributes {
	x: number
	y: number
	size: number
	/** The size the layout gave it, kept while another lens sizes it. */
	layoutSize: number
	label: string
	name: string
	className: string
	subtitle: string
	classKey: string
	access: Accessibility
	relations: number
	color: string
	borderColor: string
	borderSize: number
}

export interface StillEdgeAttributes {
	size: number
	color: string
	label: string
	/** Bit 1: a relation from the lower id to the higher; bit 2: one back. */
	directions: number
	hidden: boolean
}

type Gesture =
	| { kind: 'drag'; origin: StillPoint; moving: Map<string, StillPoint>; moved: boolean }
	| { kind: 'lasso'; points: StillPoint[]; additive: boolean }

export const createStillGraph = (container: HTMLElement, callbacks: StillGraphCallbacks = {}): StillGraph => {
	const graph = new Graph<StillNodeAttributes, StillEdgeAttributes>({ type: 'undirected', multi: false, allowSelfLoops: false })
	let instancesById = new Map<string, Instance>()
	const index = new StillIndex()
	let classes: StillGraphClass[] = []
	let classByKey = new Map<string, StillGraphClass>()
	let guidelineByName = new Map<string, StillGraphClass>()
	let regions: readonly StillRegion[] = []
	let regionLinks: readonly StillRegionLink[] = []
	/** Shown instances per region, worked out again when what is shown or what the regions hold changes. */
	let regionCounts: Map<string, number> | null = null
	let cardDetails: ReadonlyMap<string, StillCardDetails> = new Map()
	/** The cards in view as reported last, so that only a change is reported. */
	let reportedCards = ''
	let parentsOf = new Map<string, string>()
	/** What each instance hung under in the last layout, null for nothing; instances added since are missing. */
	let layoutParents = new Map<string, string | null>()
	let style: StillStyle = {
		colorBy: 'access',
		sizeBy: 'layout',
		hiddenClasses: new Set(),
		hiddenAccess: new Set(),
		context: {},
		dragWithChildren: true,
		movable: true,
		hideEdgesBetweenClasses: false,
	}
	let tool: StillTool = 'select'
	let nextDrop: StillPoint | null = null
	let creating: { instance: Instance; near?: string; at: StillPoint }[] = []
	/** Sizes for the relations lens: the typical instance keeps the typical size of the layout. */
	let baseSize = 1
	let typicalRelations = 1
	/** All instances by size, for the names while the view is far out. */
	let bySize: string[] = []
	let bySizeStale = true

	// Without a label sigma leaves the instance out of its grid of names, which it would otherwise
	// sort on every change of the graph; names are drawn below. The data is sigma's own copy.
	const nodeReducer = (_node: string, data: StillNodeAttributes): Partial<NodeDisplayData> =>
		Object.assign(data, { caption: data.label, label: null, hidden: style.hiddenClasses.has(data.classKey) || style.hiddenAccess.has(data.access) })

	// Regions are drawn on a canvas below sigma's, which are transparent.
	container.style.background = BACKGROUND
	const regionCanvas = document.createElement('canvas')
	regionCanvas.style.cssText = 'position: absolute; inset: 0; width: 100%; height: 100%; pointer-events: none'
	container.prepend(regionCanvas)

	const sigma = new Sigma<StillNodeAttributes, StillEdgeAttributes>(graph, container, {
		itemSizesReference: 'positions',
		zoomToSizeRatioFunction: ratio => ratio,
		defaultNodeType: 'bordered',
		nodeProgramClasses: { bordered: CardAwareNodeProgram },
		defaultEdgeType: 'line',
		// Names are drawn below, for the instances in view only.
		renderLabels: false,
		renderEdgeLabels: false,
		enableEdgeEvents: false,
		labelFont: FONT,
		labelSize: 12,
		labelWeight: '500',
		minCameraRatio: 0.0005,
		maxCameraRatio: MAX_CAMERA_RATIO,
		stagePadding: 40,
		// Hidden behind the table, the container has no size; sigma would throw on every render.
		allowInvalidContainer: true,
		nodeReducer,
	})

	// Sigma 3.0 indexes the whole graph again on every instance or line dropped, a quarter of a second
	// for 57,000 instances and so seconds for one change that removes a few; here a drop only forgets
	// what sigma held for it and has the graph processed once with the next frame.
	const sigmaDrops = sigma as unknown as {
		activeListeners: Record<'dropNodeGraphUpdate' | 'dropEdgeGraphUpdate', (payload: { key: string }) => void>
		removeNode: (key: string) => void
		removeEdge: (key: string) => void
	}
	const dropListeners = [
		['nodeDropped', 'dropNodeGraphUpdate', (key: string) => sigmaDrops.removeNode(key)],
		['edgeDropped', 'dropEdgeGraphUpdate', (key: string) => sigmaDrops.removeEdge(key)],
	] as const
	dropListeners.forEach(([event, name, remove]) => {
		graph.removeListener(event, sigmaDrops.activeListeners[name])
		// Under sigma's name, so that sigma.kill() unbinds it.
		sigmaDrops.activeListeners[name] = ({ key }) => {
			remove(key)
			sigma.refresh({ partialGraph: { nodes: [] }, schedule: true })
		}
		graph.on(event, sigmaDrops.activeListeners[name])
	})

	// Whether sigma processes the whole graph before its next frame, as after any change through graphology.
	let processPending = false
	const markPending = () => void (processPending = true)
	;(['nodeAdded', 'edgeAdded', 'nodeDropped', 'edgeDropped', 'cleared', 'edgesCleared', 'nodeAttributesUpdated', 'edgeAttributesUpdated'] as const).forEach(
		event => graph.on(event, markPending),
	)
	sigma.on('afterProcess', () => void (processPending = false))

	// Picking reads a pixel back from the GPU, which waits for the frame before; while a gesture runs,
	// nothing is hovered.
	const sigmaPicking = sigma as unknown as { getNodeAtPosition: (position: StillPoint) => string | null }
	const pick = sigmaPicking.getNodeAtPosition.bind(sigma)
	sigmaPicking.getNodeAtPosition = position => (gesture ? null : pick(position))

	// Sigma follows only the window; the container also changes size when it is shown again, and when
	// the app beside it narrows, as for the host's viewer bar. After such a resize, a selected instance
	// pushed out of view is brought back (see keepSelectionInView), once the size has settled.
	let shownSize: { width: number; height: number } | null = null
	let settling: ReturnType<typeof setTimeout> | undefined
	const resizes = new ResizeObserver(([entry]) => {
		const { width, height } = entry.contentRect
		if (width <= 0 || height <= 0) return
		const resized = !!shownSize && (shownSize.width !== width || shownSize.height !== height)
		shownSize = { width, height }
		sigma.scheduleRender()
		if (!resized) return
		clearTimeout(settling)
		settling = setTimeout(() => keepSelectionInView(), RESIZE_SETTLE_MS)
	})
	resizes.observe(container)

	// Names, relations' heads and names, and cards: above the instances, below the hover box.
	const sceneCanvas = document.createElement('canvas')
	sceneCanvas.style.cssText = 'position: absolute; inset: 0; width: 100%; height: 100%; pointer-events: none'
	container.insertBefore(sceneCanvas, sigma.getCanvases()['hovers'] ?? null)

	/**
	 * A selection is not drawn by sigma, which would go through every node and edge again: its layers
	 * are faded by the browser, and the selected instances are drawn on a canvas of their own above
	 * them. Selecting costs the same on any graph.
	 */
	const overlay = document.createElement('canvas')
	overlay.style.cssText = 'position: absolute; inset: 0; width: 100%; height: 100%; pointer-events: none'
	container.appendChild(overlay)

	const canvasSize = (canvas: HTMLCanvasElement) => {
		const ratio = window.devicePixelRatio || 1
		const { width, height } = container.getBoundingClientRect()
		if (canvas.width !== Math.round(width * ratio) || canvas.height !== Math.round(height * ratio)) {
			canvas.width = Math.round(width * ratio)
			canvas.height = Math.round(height * ratio)
		}
		const context = canvas.getContext('2d')!
		context.setTransform(ratio, 0, 0, ratio, 0, 0)
		context.clearRect(0, 0, width, height)
		return { context, width, height }
	}

	// The camera of this frame, as a plain transform from graph coordinates to pixels.
	const frame = { ox: 0, oy: 0, xx: 1, xy: 0, yx: 0, yy: 1, k: 1, width: 0, height: 0, visible: null as string[] | null }
	const computeFrame = () => {
		const o = sigma.graphToViewport({ x: 0, y: 0 })
		const ex = sigma.graphToViewport({ x: 1, y: 0 })
		const ey = sigma.graphToViewport({ x: 0, y: 1 })
		frame.ox = o.x
		frame.oy = o.y
		frame.xx = ex.x - o.x
		frame.xy = ex.y - o.y
		frame.yx = ey.x - o.x
		frame.yy = ey.y - o.y
		frame.k = sigma.scaleSize(1)
		frame.width = container.clientWidth
		frame.height = container.clientHeight
		const a = sigma.viewportToGraph({ x: 0, y: 0 })
		const b = sigma.viewportToGraph({ x: frame.width, y: frame.height })
		frame.visible = graph.order
			? index.query(Math.min(a.x, b.x), Math.min(a.y, b.y), Math.max(a.x, b.x), Math.max(a.y, b.y), MAX_VIEW_CELLS, MAX_VIEW_INSTANCES)
			: []
	}

	/** An instance as it is drawn in this frame; undefined while it is filtered out. */
	const place = (id: string): Drawn | undefined => {
		const display = sigma.getNodeDisplayData(id)
		if (!display || display.hidden) return undefined
		const attributes = graph.getNodeAttributes(id)
		return {
			id,
			x: frame.ox + attributes.x * frame.xx + attributes.y * frame.yx,
			y: frame.oy + attributes.x * frame.xy + attributes.y * frame.yy,
			r: display.size * frame.k,
			fill: attributes.color,
			border: attributes.borderColor,
			label: attributes.label,
			name: attributes.name,
			className: attributes.className,
			relations: attributes.relations,
			details: cardDetails.get(id),
		}
	}

	const onScreen = (item: Drawn, margin = 0) =>
		item.x + item.r + margin >= 0 &&
		item.y + item.r + margin >= 0 &&
		item.x - item.r - margin <= frame.width &&
		item.y - item.r - margin <= frame.height

	/** The instance at a point of the container, the smallest where several overlap. */
	const nodeAt = (point: StillPoint): string | undefined => {
		const at = sigma.viewportToGraph(point)
		const candidates = index.query(at.x, at.y, at.x, at.y, 64, 100000) ?? []
		let best: Drawn | undefined
		candidates.forEach(id => {
			const item = place(id)
			if (!item) return
			const dx = Math.abs(point.x - item.x)
			const dy = Math.abs(point.y - item.y)
			const hit = isCard(item.r)
				? dx <= cardHalf(item.r).width && dy <= cardHalf(item.r).height
				: Math.hypot(dx, dy) <= Math.max(item.r, 3)
			if (hit && (!best || item.r < best.r)) best = item
		})
		return best?.id
	}
	const cardAt = (point: StillPoint) => {
		const id = nodeAt(point)
		return id && isCard((sigma.getNodeDisplayData(id)?.size ?? 0) * frame.k) ? id : undefined
	}

	/**
	 * The line under a point in pixels, as the two instances it joins. Only the lines of the
	 * instances in view are looked at, and none while the view is too far out to tell them apart.
	 */
	const edgeAt = (point: StillPoint): [string, string] | undefined => {
		if (!frame.visible) return undefined
		let found: [string, string] | undefined
		let nearest = EDGE_HIT
		const seen = new Set<string>()
		frame.visible.forEach(id => {
			const from = place(id)
			if (!from) return
			graph.forEachEdge(id, (edge, attributes, source, target) => {
				if (attributes.hidden || seen.has(edge)) return
				seen.add(edge)
				const to = place(source === id ? target : source)
				if (!to) return
				const dx = to.x - from.x
				const dy = to.y - from.y
				const length = dx * dx + dy * dy
				if (length === 0) return
				const t = Math.max(0, Math.min(1, ((point.x - from.x) * dx + (point.y - from.y) * dy) / length))
				const distance = Math.hypot(from.x + t * dx - point.x, from.y + t * dy - point.y)
				// Inside an instance, the instance is meant.
				if (distance >= nearest || Math.hypot(point.x - from.x, point.y - from.y) <= from.r || Math.hypot(point.x - to.x, point.y - to.y) <= to.r) return
				nearest = distance
				found = [source, target]
			})
		})
		return found
	}

	/**
	 * How many shown instances each region holds: a tree what hangs under its top, a class its
	 * instances, a group the classes in it. A region holding none is not drawn.
	 */
	const countRegions = () => {
		const counts = new Map<string, number>()
		/** Per top of a tree, the instances below it and itself. */
		const inTree = new Map<string, number>(regions.flatMap(region => (region.anchor ? [[region.anchor.id, 0] as const] : [])))
		const byClass = new Map<string, number>()
		const looseByClass = new Map<string, number>()
		const holding = regions.some(region => region.loose) ? new Set(parentsOf.values()) : undefined
		graph.forEachNode((node, attributes) => {
			if (style.hiddenClasses.has(attributes.classKey) || style.hiddenAccess.has(attributes.access)) return
			byClass.set(attributes.classKey, (byClass.get(attributes.classKey) ?? 0) + 1)
			if (holding && layoutParents.get(node) === null && !parentsOf.has(node) && !holding.has(node)) looseByClass.set(attributes.classKey, (looseByClass.get(attributes.classKey) ?? 0) + 1)
			if (inTree.size === 0) return
			for (let at: string | undefined = node; at !== undefined; at = parentsOf.get(at)) {
				const count = inTree.get(at)
				if (count !== undefined) inTree.set(at, count + 1)
			}
		})
		inTree.forEach((count, top) => count > 0 && counts.set(`tree:${top}`, count))
		regions.forEach(region => {
			if (region.classKey !== undefined) counts.set(region.key, (region.loose ? looseByClass : byClass).get(region.classKey) ?? 0)
		})
		regions.forEach(region => {
			if (region.parentKey !== undefined) counts.set(region.parentKey, (counts.get(region.parentKey) ?? 0) + (counts.get(region.key) ?? 0))
		})
		return counts
	}

	const drawRegions = () => {
		const { context, width, height } = canvasSize(regionCanvas)
		const counts = (regionCounts ??= countRegions())
		const atScreen = new Map<string, { x: number; y: number; r: number }>()
		regions.forEach(region => {
			if (!counts.get(region.key)) return
			// A tree goes where its top instance was dragged.
			const top = region.anchor && graph.hasNode(region.anchor.id) ? graph.getNodeAttributes(region.anchor.id) : undefined
			const x = top ? top.x + region.anchor!.dx : region.x
			const y = top ? top.y + region.anchor!.dy : region.y
			const centre = sigma.graphToViewport({ x, y })
			const edge = sigma.graphToViewport({ x: x + region.r, y })
			atScreen.set(region.key, { ...centre, r: Math.hypot(edge.x - centre.x, edge.y - centre.y) })
		})

		// One line per pair of regions in place of the relations between them, as wide as they are many.
		context.strokeStyle = '#AEB6C3'
		context.fillStyle = '#5B6576'
		context.font = `500 11px ${FONT}`
		context.textAlign = 'center'
		context.textBaseline = 'middle'
		regionLinks.forEach(({ from, to, count }) => {
			const a = atScreen.get(from)
			const b = atScreen.get(to)
			if (!a || !b) return
			const dx = b.x - a.x
			const dy = b.y - a.y
			const length = Math.hypot(dx, dy)
			if (length <= a.r + b.r) return
			const ux = dx / length
			const uy = dy / length
			context.lineWidth = 1 + Math.log10(count) * 1.5
			context.beginPath()
			context.moveTo(a.x + ux * a.r, a.y + uy * a.r)
			context.lineTo(b.x - ux * b.r, b.y - uy * b.r)
			context.stroke()
			const mx = a.x + ux * (a.r + (length - a.r - b.r) / 2)
			const my = a.y + uy * (a.r + (length - a.r - b.r) / 2)
			const text = count.toLocaleString()
			const textWidth = context.measureText(text).width + 10
			context.save()
			context.fillStyle = '#FFFFFF'
			context.fillRect(mx - textWidth / 2, my - 8, textWidth, 16)
			context.restore()
			context.fillText(text, mx, my)
		})

		const labelled: { left: number; right: number; top: number; bottom: number }[] = []
		regions.forEach(region => {
			const place = atScreen.get(region.key)
			if (!place) return
			const { x, y } = place
			// Circles within circles appear as they come closer, so that far out only the outermost show;
			// those keep a size to be seen by, so that a small tree next to a large one is not lost.
			const r = region.depth === 0 ? Math.max(place.r, OUTER_REGION_MIN) : place.r
			if ((region.depth > 0 && r < NESTED_REGION_MIN) || x + r < 0 || y + r < 0 || x - r > width || y - r > height) return
			context.globalAlpha = region.depth === 0 ? 1 : Math.min(1, (r - NESTED_REGION_MIN) / NESTED_REGION_MIN + 0.25)
			const colours = region.classKey ? classByKey.get(region.classKey) : undefined
			context.beginPath()
			context.arc(x, y, r, 0, Math.PI * 2)
			// Trees nest several levels deep; a light fill keeps the innermost from turning grey.
			context.fillStyle = colours ? `${colours.fill}40` : region.depth === 0 ? 'rgba(0, 26, 74, 0.035)' : 'rgba(0, 26, 74, 0.025)'
			context.fill()
			context.lineWidth = region.depth === 0 ? 1.5 : 1
			context.setLineDash(region.depth === 0 && !colours ? [6, 5] : [])
			context.strokeStyle = colours ? colours.border : 'rgba(0, 26, 74, 0.25)'
			context.stroke()
			context.setLineDash([])
			// Names of the regions read as the names of places on a map: large far out, gone once the
			// region fills the screen and its own instances are named, and left out where a larger
			// region's name already is.
			if (r < (region.depth === 0 ? OUTER_REGION_MIN : 36) || r > Math.max(width, height) * 1.5) return
			const fontSize = Math.max(11, Math.min(region.depth === 0 ? 26 : 18, r / 7))
			context.font = `${region.depth === 0 ? 700 : 600} ${fontSize}px ${FONT}`
			const name = region.label.length > 42 ? `${region.label.slice(0, 41)}…` : region.label
			const text = `${name} · ${(counts.get(region.key) ?? 0).toLocaleString()}`
			const textWidth = context.measureText(text).width
			const box = { left: x - textWidth / 2, right: x + textWidth / 2, top: y - r - 4 - fontSize, bottom: y - r - 4 }
			if (labelled.some(o => box.left < o.right && box.right > o.left && box.top < o.bottom && box.bottom > o.top)) return
			labelled.push(box)
			context.textAlign = 'center'
			context.textBaseline = 'bottom'
			context.lineWidth = 4
			context.strokeStyle = BACKGROUND
			context.strokeText(text, x, y - r - 4)
			context.fillStyle = colours ? colours.border : '#33415A'
			context.fillText(text, x, y - r - 4)
		})
		context.globalAlpha = 1
		context.textAlign = 'left'
	}

	/** Whether the relation of an edge runs from its graphology source to its target, and back. */
	const directionsOf = (edge: string, source: string, target: string) => {
		const bits = graph.getEdgeAttribute(edge, 'directions') ?? 0
		const sourceIsLow = source < target
		return { forward: !!(bits & (sourceIsLow ? 1 : 2)), backward: !!(bits & (sourceIsLow ? 2 : 1)) }
	}

	/**
	 * Arrow heads and names of the relations of the instances in view, up close only: far out there
	 * is nothing to read, and the frame stays as cheap as before.
	 */
	const drawEdges = (context: CanvasRenderingContext2D, items: readonly Drawn[]) => {
		type Named = { line: NonNullable<ReturnType<typeof segment>>; label: string; margin: number }
		const byId = new Map(items.map(item => [item.id, item]))
		const seen = new Set<string>()
		const named: Named[] = []
		context.beginPath()
		for (const item of items) {
			if (seen.size > MAX_DRAWN_EDGES) break
			graph.forEachEdge(item.id, (edge, attributes, source, target) => {
				if (seen.has(edge) || attributes.hidden) return
				seen.add(edge)
				const otherId = source === item.id ? target : source
				const other = byId.get(otherId) ?? place(otherId)
				if (!other) return
				const a = source === item.id ? item : other
				const b = source === item.id ? other : item
				const line = segment(a, b)
				if (!line) return
				const { forward, backward } = directionsOf(edge, source, target)
				const headB = forward && b.r >= ARROW_MIN_RADIUS ? arrowLength(b.r) : 0
				const headA = backward && a.r >= ARROW_MIN_RADIUS ? arrowLength(a.r) : 0
				if (line.free > (headA + headB) * 1.6) {
					if (headB) addArrowHead(context, line.x1, line.y1, line.ux, line.uy, headB)
					if (headA) addArrowHead(context, line.x0, line.y0, -line.ux, -line.uy, headA)
				}
				if (line.free > 60) named.push({ line, label: attributes.label, margin: Math.max(headA, headB) + 4 })
			})
		}
		context.fillStyle = ARROW_FILL
		context.fill()
		return named
	}

	/** Cells of the screen taken by names, so that names beside instances do not run into each other. */
	const TAKEN_CELL = 8
	let taken = new Uint8Array(0)
	let takenColumns = 0
	const takeBox = (left: number, top: number, right: number, bottom: number, check: boolean) => {
		const c0 = Math.max(0, Math.floor(left / TAKEN_CELL))
		const c1 = Math.min(takenColumns - 1, Math.floor(right / TAKEN_CELL))
		const r0 = Math.max(0, Math.floor(top / TAKEN_CELL))
		const r1 = Math.min(taken.length / Math.max(1, takenColumns) - 1, Math.floor(bottom / TAKEN_CELL))
		if (check) {
			for (let r = r0; r <= r1; r++) for (let c = c0; c <= c1; c++) if (taken[r * takenColumns + c]) return false
		}
		for (let r = r0; r <= r1; r++) for (let c = c0; c <= c1; c++) taken[r * takenColumns + c] = 1
		return true
	}

	const drawScene = () => {
		const { context, width, height } = canvasSize(sceneCanvas)
		const items: Drawn[] = []
		if (frame.visible) {
			// Small instances matter only for their relations, which are drawn only with few in view.
			const all = frame.visible.length <= MAX_EDGE_INSTANCES
			for (const id of frame.visible) {
				if (!all && graph.getNodeAttribute(id, 'size') * frame.k < LABEL_MIN_RADIUS) continue
				const item = place(id)
				if (item && onScreen(item, 2)) items.push(item)
			}
		} else {
			if (bySizeStale) {
				const ids = graph.nodes()
				const sizes = Float64Array.from(ids, id => graph.getNodeAttribute(id, 'size'))
				const order = Uint32Array.from(ids, (_, at) => at).sort((a, b) => sizes[b] - sizes[a])
				bySize = Array.from(order, at => ids[at])
				bySizeStale = false
			}
			for (const id of bySize) {
				if (graph.getNodeAttribute(id, 'size') * frame.k < LABEL_MIN_RADIUS || items.length > MAX_FAR_LABELS) break
				const item = place(id)
				if (item && onScreen(item, 2)) items.push(item)
			}
		}
		const named = frame.visible && items.length <= MAX_EDGE_INSTANCES ? drawEdges(context, items) : []

		takenColumns = Math.ceil(width / TAKEN_CELL)
		const cells = takenColumns * Math.ceil(height / TAKEN_CELL)
		if (taken.length !== cells) taken = new Uint8Array(cells)
		else taken.fill(0)
		items.sort((a, b) => b.r - a.r)
		const cards: string[] = []
		for (const item of items) {
			if (isCard(item.r)) {
				cards.push(item.id)
				drawCard(context, item)
				const half = cardHalf(item.r)
				takeBox(item.x - half.width, item.y - half.height, item.x + half.width, item.y + half.height, false)
			} else if (item.r >= INSIDE_LABEL_RADIUS) {
				drawLabel(context, item.x, item.y, item.r, item.label)
				takeBox(item.x - item.r, item.y - item.r, item.x + item.r, item.y + item.r, false)
			} else if (item.r >= LABEL_MIN_RADIUS && item.label) {
				const left = item.x + item.r + 4
				const labelWidth = outsideLabelWidth(context, item.label)
				if (takeBox(left, item.y - 7, left + labelWidth, item.y + 7, true)) drawLabel(context, item.x, item.y, item.r, item.label)
			}
		}
		// Names of relations last, where no instance or name is.
		named.forEach(({ line, label, margin }) =>
			drawEdgeLabel(context, line, label, margin, (left, top, right, bottom) => takeBox(left, top, right, bottom, true)),
		)
		const inView = cards.sort().join('|')
		if (inView !== reportedCards) {
			reportedCards = inView
			callbacks.onCardsInView?.(cards)
		}
	}

	const fadable = ['edges', 'nodes', 'labels', 'edgeLabels'] as const
	let selection: string[] = []
	let selected = new Set<string>()
	let lit: string[] = []
	let gesture: Gesture | null = null
	let connectable: ((id: string) => boolean) | null = null
	let connectableIds: string[] = []
	let pendingLink: { source: string; target: string } | null = null
	/** A relation being drawn in the Create tool: from where, to the pointer, and the instance it would end at. */
	let linking: { source: string; pointer: StillPoint | null; target: string | null } | null = null
	let markedEdge: readonly [string, string] | null = null
	let faded = false

	const setFaded = (on: boolean) => {
		if (on === faded) return
		faded = on
		const canvases = sigma.getCanvases()
		fadable.forEach(layer => {
			const canvas = canvases[layer]
			if (canvas) canvas.style.opacity = on ? '0.18' : ''
		})
		sceneCanvas.style.opacity = on ? '0.18' : ''
		regionCanvas.style.opacity = on ? '0.5' : ''
	}

	/** Lines from one instance to others, with heads where the relations point, once close enough. */
	const drawLitEdges = (context: CanvasRenderingContext2D, centre: Drawn, around: readonly Drawn[]) => {
		context.strokeStyle = EDGE_LIT
		context.lineWidth = 1.5
		context.beginPath()
		around.forEach(point => {
			context.moveTo(centre.x, centre.y)
			context.lineTo(point.x, point.y)
		})
		context.stroke()
		if (around.length > 600) return
		context.beginPath()
		around.forEach(point => {
			if (!graph.hasEdge(centre.id, point.id)) return
			const edge = graph.edge(centre.id, point.id)!
			const { forward, backward } = directionsOf(edge, graph.source(edge), graph.target(edge))
			const centreIsSource = graph.source(edge) === centre.id
			const toPoint = centreIsSource ? forward : backward
			const toCentre = centreIsSource ? backward : forward
			const line = segment(centre, point)
			if (!line) return
			const headPoint = toPoint && point.r >= ARROW_MIN_RADIUS ? arrowLength(point.r) : 0
			const headCentre = toCentre && centre.r >= ARROW_MIN_RADIUS ? arrowLength(centre.r) : 0
			if (line.free <= (headPoint + headCentre) * 1.6) return
			if (headPoint) addArrowHead(context, line.x1, line.y1, line.ux, line.uy, headPoint)
			if (headCentre) addArrowHead(context, line.x0, line.y0, -line.ux, -line.uy, headCentre)
		})
		context.fillStyle = SELECTED_COLOR
		context.fill()
	}

	const drawSelection = (context: CanvasRenderingContext2D) => {
		if (selection.length === 1) {
			const centre = place(selection[0])
			if (!centre) return
			const around = lit.flatMap(node => place(node) ?? [])
			drawLitEdges(context, centre, around)
			const named = around.length <= 60
			around.forEach(point => drawInstance(context, point, BORDER, false, named || point.r >= LABEL_MIN_RADIUS))
			drawInstance(context, centre, BORDER, true)
			return
		}
		// Close in, a large selection is looked up among the few instances in view.
		const candidates = frame.visible && frame.visible.length < selection.length ? frame.visible.filter(id => selected.has(id)) : selection
		const items: Drawn[] = []
		for (const id of candidates) {
			const item = place(id)
			if (item && onScreen(item, 2)) items.push(item)
		}
		if (items.length <= MAX_FULL_SELECTED) {
			items.sort((a, b) => b.r - a.r).forEach(item => drawInstance(context, item, BORDER, true))
			return
		}
		// Many: discs only, one path per colour.
		const byFill = new Map<string, Drawn[]>()
		items.forEach(item => {
			const list = byFill.get(item.fill)
			if (list) list.push(item)
			else byFill.set(item.fill, [item])
		})
		byFill.forEach((list, fill) => {
			context.beginPath()
			list.forEach(item => {
				context.moveTo(item.x + Math.max(item.r, 2), item.y)
				context.arc(item.x, item.y, Math.max(item.r, 2), 0, Math.PI * 2)
			})
			context.fillStyle = fill
			context.fill()
			context.lineWidth = 1.5
			context.strokeStyle = SELECTED_COLOR
			context.stroke()
		})
	}

	/** While a relation is drawn: where it may end, and the line to the pointer. */
	const drawConnecting = (context: CanvasRenderingContext2D) => {
		const sourceId = linking?.source ?? pendingLink?.source
		const targetId = linking?.target ?? pendingLink?.target
		if (!sourceId) return
		const source = place(sourceId)
		if (!source) return
		if (linking && connectable) {
			const candidates = frame.visible ? frame.visible.filter(id => connectable!(id)) : connectableIds
			const items: Drawn[] = []
			for (const id of candidates) {
				if (id === sourceId || id === targetId) continue
				const item = place(id)
				if (item && onScreen(item, 2)) items.push(item)
				if (items.length > 3000) break
			}
			const named = items.length <= 200
			items.forEach(item => {
				drawInstance(context, item, BORDER, false, named)
				drawRing(context, item, CONNECTABLE_BORDER_COLOR, 2.5)
			})
		}
		const target = targetId ? place(targetId) : undefined
		const end = target ?? (linking?.pointer ? { ...linking.pointer, r: 0 } : undefined)
		if (end) {
			const line = segment(source, { ...source, x: end.x, y: end.y, r: target ? target.r : 0 })
			if (line) {
				context.setLineDash([6, 4])
				context.strokeStyle = SELECTED_COLOR
				context.lineWidth = 2
				context.beginPath()
				context.moveTo(line.x0, line.y0)
				context.lineTo(line.x1, line.y1)
				context.stroke()
				context.setLineDash([])
				context.beginPath()
				addArrowHead(context, line.x1, line.y1, line.ux, line.uy, 11)
				context.fillStyle = SELECTED_COLOR
				context.fill()
			}
		}
		if (target) {
			drawInstance(context, target, BORDER, true)
			drawRing(context, target, CONNECTABLE_BORDER_COLOR, 4)
		}
		drawInstance(context, source, BORDER, true)
	}

	const drawLasso = (context: CanvasRenderingContext2D, points: readonly StillPoint[]) => {
		if (points.length < 2) return
		context.beginPath()
		points.forEach((point, at) => {
			const x = frame.ox + point.x * frame.xx + point.y * frame.yx
			const y = frame.oy + point.x * frame.xy + point.y * frame.yy
			if (at === 0) context.moveTo(x, y)
			else context.lineTo(x, y)
		})
		context.closePath()
		context.fillStyle = 'rgba(0, 26, 74, 0.06)'
		context.fill()
		context.setLineDash([5, 4])
		context.strokeStyle = SELECTED_COLOR
		context.lineWidth = 1.5
		context.stroke()
		context.setLineDash([])
	}

	/** Instances being created: not in the graph, so that sigma processes it only once they are. */
	const drawCreating = (context: CanvasRenderingContext2D) => {
		creating.forEach(({ instance, near, at }) => {
			const count = near ? 1 : 0
			const attributes = nodeAttributes(instance, count)
			const item: Drawn = {
				id: instance.id ?? '',
				x: frame.ox + at.x * frame.xx + at.y * frame.yx,
				y: frame.oy + at.x * frame.xy + at.y * frame.yy,
				r: Math.max(sizeFor(1, count) * frame.k, 3),
				fill: attributes.color,
				border: attributes.borderColor,
				label: attributes.label,
				name: attributes.name,
				className: attributes.className,
				relations: count,
			}
			const other = near ? place(near) : undefined
			const line = other && segment(item, other)
			if (line) {
				context.setLineDash([4, 3])
				context.strokeStyle = EDGE_LIT
				context.lineWidth = 1.5
				context.beginPath()
				context.moveTo(line.x0, line.y0)
				context.lineTo(line.x1, line.y1)
				context.stroke()
				context.setLineDash([])
			}
			drawInstance(context, item, BORDER)
		})
	}

	const drawMarkedEdge = (context: CanvasRenderingContext2D, [a, b]: readonly [string, string]) => {
		const from = place(a)
		const to = place(b)
		const line = from && to ? segment(from, to) : undefined
		if (!line) return
		context.strokeStyle = SELECTED_COLOR
		context.lineWidth = 3
		context.beginPath()
		context.moveTo(line.x0, line.y0)
		context.lineTo(line.x1, line.y1)
		context.stroke()
	}

	const drawOverlay = () => {
		const { context } = canvasSize(overlay)
		drawCreating(context)
		const connecting = !!linking || !!pendingLink
		setFaded(connecting || selection.length > 0)
		if (connecting) drawConnecting(context)
		else drawSelection(context)
		if (markedEdge) drawMarkedEdge(context, markedEdge)
		if (gesture?.kind === 'lasso') drawLasso(context, gesture.points)
	}

	sigma.on('afterRender', () => {
		computeFrame()
		drawRegions()
		drawScene()
		drawOverlay()
	})

	const select = (instanceIds: readonly string[]) => {
		selection = instanceIds.filter(id => graph.hasNode(id))
		selected = new Set(selection)
		lit = selection.length === 1 ? graph.neighbors(selection[0]) : []
		drawOverlay()
	}

	/** Centres the one selected instance at the same zoom, if it is not within the view. */
	const keepSelectionInView = () => {
		if (selection.length !== 1) return
		const display = sigma.getNodeDisplayData(selection[0])
		if (!display || display.hidden) return
		sigma.resize()
		const at = sigma.framedGraphToViewport(display)
		const { width, height } = sigma.getDimensions()
		const margin = Math.min(KEEP_IN_VIEW_MARGIN, width / 4, height / 4)
		if (at.x >= margin && at.x <= width - margin && at.y >= margin && at.y <= height - margin) return
		sigma.getCamera().animate({ x: display.x, y: display.y }, { duration: 300 })
	}

	/** Fill, border and its width of an instance, by the colouring chosen and the marks of the moment. */
	const colours = (instance: Instance) => {
		const marked = !!(instance.id && style.context.pendingInstanceIds?.has(instance.id))
		const own = nodeStyle(instance, style.context)
		const byClass = marked
			? undefined
			: style.colorBy === 'class'
				? classByKey.get(instance.classificationId ?? instance.classificationName ?? '')
				: style.colorBy === 'guideline'
					? guidelineByName.get(instance.guidelineName || 'No guideline')
					: undefined
		return {
			color: byClass ? byClass.fill : own.fillColor,
			borderColor: byClass ? byClass.border : own.fillColor === own.borderColor ? '#C9CED6' : own.borderColor,
			borderSize: marked && own.borderColor !== own.fillColor ? BORDER_MARKED : BORDER,
		}
	}

	/** Only for instances sigma already draws; new ones get their colours when they are added. */
	const restyle = () => {
		graph.updateEachNodeAttributes(
			(node, attributes) => {
				const instance = instancesById.get(node)
				return instance ? { ...attributes, ...colours(instance) } : attributes
			},
			{ attributes: ['color', 'borderColor', 'borderSize'] },
		)
	}

	/**
	 * Grows with the square root of the relations against the typical instance, and beyond three
	 * times its size only slowly, so that a hub of thousands stands out without covering its part
	 * of the graph.
	 */
	const relationScale = (relations: number) => {
		const scale = Math.sqrt(relations / typicalRelations)
		return scale <= 3 ? Math.max(0.6, scale) : 3 + 1.5 * Math.log2(scale / 3)
	}
	const sizeFor = (layoutSize: number, relations: number) =>
		style.sizeBy === 'relations' ? baseSize * relationScale(relations) : layoutSize

	const rebuildIndex = () => {
		let minX = Infinity
		let minY = Infinity
		let maxX = -Infinity
		let maxY = -Infinity
		graph.forEachNode((_node, { x, y }) => {
			minX = Math.min(minX, x)
			minY = Math.min(minY, y)
			maxX = Math.max(maxX, x)
			maxY = Math.max(maxY, y)
		})
		index.reset(maxX - minX, maxY - minY)
		graph.forEachNode((node, { x, y, size }) => index.set(node, x, y, size))
		bySizeStale = true
	}

	const nodeAttributes = (instance: Instance, relations: number) => ({
		label: nodeLabel(instance.name) || instance.classificationName || '',
		name: instance.name ?? '',
		className: instance.classificationName || truncateUri(instance.classificationId) || 'Unclassified',
		subtitle: [instance.guidelineName, instance.classificationName].filter(Boolean).join(' · '),
		classKey: instance.classificationId ?? instance.classificationName ?? '',
		access: instance.accessibility ?? Accessibility.None,
		relations,
		...colours(instance),
	})

	/**
	 * Hands changed instances to sigma past graphology's events: on any change of a node's attributes
	 * sigma processes the whole graph again, here only these instances and their lines are.
	 */
	const refreshNodes = (nodes: string[]) => {
		if (nodes.length === 0) return
		const edges = new Set<string>()
		nodes.forEach(id => graph.forEachEdge(id, edge => void edges.add(edge)))
		// While sigma is to process the graph anyway, it places these with everything else.
		sigma.refresh({ partialGraph: { nodes, edges: [...edges] }, skipIndexation: !processPending, schedule: true })
	}

	const moveNodes = (positions: Iterable<readonly [string, StillPoint]>) => {
		const nodes: string[] = []
		for (const [id, { x, y }] of positions) {
			if (!graph.hasNode(id)) continue
			const attributes = graph.getNodeAttributes(id)
			attributes.x = x
			attributes.y = y
			index.set(id, x, y, attributes.size)
			nodes.push(id)
		}
		refreshNodes(nodes)
	}

	/**
	 * The relations taken over, by the pair of instances they join: a refetch that keeps the objects
	 * it did not change costs only what changed. Pairs waiting for an instance not in the graph are
	 * kept by that instance.
	 */
	let lastRelations: readonly InstanceRelation[] = []
	let relationSet = new Set<InstanceRelation>()
	const pairs = new Map<string, InstanceRelation[]>()
	const waiting = new Map<string, Set<string>>()
	const relationCounts = new Map<string, number>()

	const pairKey = (a: string, b: string) => (a < b ? `${a}|${b}` : `${b}|${a}`)
	const wait = (instanceId: string, key: string) => {
		const keys = waiting.get(instanceId)
		if (keys) keys.add(key)
		else waiting.set(instanceId, new Set([key]))
	}

	/** Takes over the relations added and removed since the last call; returns what they touch. */
	const takeRelations = (relations: readonly InstanceRelation[]) => {
		const touched = new Set<string>()
		const counted = new Set<string>()
		const added: InstanceRelation[] = []
		if (relations === lastRelations) return { touched, counted, added }
		const next = new Set(relations)
		const count = (id: string, by: number) => {
			relationCounts.set(id, (relationCounts.get(id) ?? 0) + by)
			counted.add(id)
		}
		const change = (relation: InstanceRelation, by: 1 | -1) => {
			const { subjectId, objectId } = relation
			if (subjectId) count(subjectId, by)
			if (objectId && objectId !== subjectId) count(objectId, by)
			if (!subjectId || !objectId || subjectId === objectId) return
			const key = pairKey(subjectId, objectId)
			touched.add(key)
			const list = pairs.get(key)
			if (by > 0) {
				if (list) list.push(relation)
				else pairs.set(key, [relation])
				added.push(relation)
				return
			}
			const rest = list?.filter(other => other !== relation) ?? []
			if (rest.length > 0) pairs.set(key, rest)
			else pairs.delete(key)
		}
		relationSet.forEach(relation => next.has(relation) || change(relation, -1))
		relations.forEach(relation => relationSet.has(relation) || change(relation, 1))
		relationSet = next
		lastRelations = relations
		return { touched, counted, added }
	}

	const edgeLabel = (labels: string[]) => (labels.length > 1 ? `${labels[0]} +${labels.length - 1}` : labels[0])

	/**
	 * Undirected: a relation and its reverse, or two predicates between the same instances, are one
	 * line, labelled with the first predicate and how many more there are. Which ways they point is
	 * kept for the arrow heads: bit 1 from the lower id to the higher, bit 2 back.
	 */
	const updateEdge = (key: string) => {
		const list = pairs.get(key)
		if (!list) {
			if (graph.hasEdge(key)) graph.dropEdge(key)
			return
		}
		const a = list[0].subjectId!
		const b = list[0].objectId!
		if (!graph.hasNode(a) || !graph.hasNode(b)) {
			wait(graph.hasNode(a) ? b : a, key)
			return
		}
		const labels: string[] = []
		let directions = 0
		list.forEach(({ subjectId, objectId, label, predicateUri }) => {
			const name = label ?? truncateUri(predicateUri)
			if (!labels.includes(name)) labels.push(name)
			directions |= subjectId! < objectId! ? 1 : 2
		})
		const label = edgeLabel(labels)
		if (!graph.hasEdge(key)) {
			graph.addEdgeWithKey(key, a, b, {
				size: EDGE_SIZE,
				color: EDGE_COLOR,
				label,
				directions,
				hidden: style.hideEdgesBetweenClasses && graph.getNodeAttribute(a, 'classKey') !== graph.getNodeAttribute(b, 'classKey'),
			})
			return
		}
		const current = graph.getEdgeAttributes(key)
		// Read only by the canvases here, so sigma is not told.
		if (current.label !== label || current.directions !== directions) Object.assign(current, { label, directions })
	}

	/**
	 * Where the nth new instance goes: where the last empty spot was clicked, as the user chose it
	 * also for one related on arrival; otherwise round what it is related to, or in the view's middle.
	 */
	const placeNew = (partner: string | undefined, nth: number, centre: StillPoint): StillPoint => {
		const round = !nextDrop && partner
		const anchor = nextDrop ?? (partner ? graph.getNodeAttributes(partner) : centre)
		const angle = nth * 2.4
		const distance = round ? 4 + nth * 0.3 : nth * 2.5
		return { x: anchor.x + Math.cos(angle) * distance, y: anchor.y + Math.sin(angle) * distance }
	}
	const viewCentre = () => sigma.viewportToGraph({ x: container.clientWidth / 2, y: container.clientHeight / 2 })

	const setData: StillGraph['setData'] = (instances, relations, positions, overrides) => {
		const previous = instancesById
		instancesById = new Map()
		instances.forEach(instance => instance.id && instancesById.set(instance.id, instance))
		const changed = instances.filter(instance => instance.id && previous.get(instance.id) !== instance)
		if (changed.length > 0 || instancesById.size !== previous.size) {
			classes = classesOf(instances)
			classByKey = new Map(classes.map(entry => [entry.key, entry]))
			guidelineByName = new Map(guidelinesOf(instances).map(entry => [entry.key, entry]))
		}

		const { touched, counted, added } = takeRelations(relations)

		graph.forEachNode(node => {
			if (instancesById.has(node)) return
			graph.forEachEdge(node, edge => wait(node, edge))
			graph.dropNode(node)
			index.remove(node)
			bySizeStale = true
		})

		const placed: string[] = []
		const refreshed: string[] = []
		if (positions) {
			parentsOf = new Map()
			layoutParents = new Map()
			baseSize = median(Array.from(positions.size))
			typicalRelations = Math.max(1, median([...relationCounts.values()]))
			instances.forEach((instance, at) => {
				if (!instance.id) return
				const override = overrides?.get(instance.id)
				const count = relationCounts.get(instance.id) ?? 0
				const attributes = {
					...nodeAttributes(instance, count),
					x: override?.x ?? positions.x[at],
					y: override?.y ?? positions.y[at],
					layoutSize: positions.size[at],
					size: sizeFor(positions.size[at], count),
				}
				if (graph.hasNode(instance.id)) graph.mergeNodeAttributes(instance.id, attributes)
				else {
					graph.addNode(instance.id, attributes)
					placed.push(instance.id)
				}
				const parent = positions.parents[at]
				if (parent >= 0 && instances[parent]?.id) parentsOf.set(instance.id, instances[parent].id!)
				layoutParents.set(instance.id, parentsOf.get(instance.id) ?? null)
			})
		} else {
			// Partners for placing new instances next to what they are related to.
			const partnerOf = new Map<string, string>()
			added.forEach(({ subjectId, objectId }) => {
				if (!subjectId || !objectId) return
				if (!graph.hasNode(subjectId) && graph.hasNode(objectId)) partnerOf.set(subjectId, objectId)
				if (!graph.hasNode(objectId) && graph.hasNode(subjectId)) partnerOf.set(objectId, subjectId)
			})
			const centre = viewCentre()
			let placedNew = 0
			const take = (instance: Instance) => {
				if (!instance.id) return
				const count = relationCounts.get(instance.id) ?? 0
				if (graph.hasNode(instance.id)) {
					const current = graph.getNodeAttributes(instance.id)
					const attributes: Partial<StillNodeAttributes> = nodeAttributes(instance, count)
					const size = sizeFor(current.layoutSize, count)
					if (size !== current.size) {
						attributes.size = size
						index.set(instance.id, current.x, current.y, size)
						bySizeStale = true
					}
					if (differs(current, attributes)) {
						Object.assign(current, attributes)
						refreshed.push(instance.id)
					}
					return
				}
				// A place given is kept as it is.
				const { x, y } = overrides?.get(instance.id) ?? placeNew(partnerOf.get(instance.id), placedNew++, centre)
				const size = sizeFor(1, count)
				graph.addNode(instance.id, { ...nodeAttributes(instance, count), x, y, layoutSize: 1, size })
				index.set(instance.id, x, y, size)
				bySizeStale = true
				placed.push(instance.id)
			}
			changed.forEach(take)
			// Unchanged instances whose number of relations changed.
			counted.forEach(id => {
				const instance = instancesById.get(id)
				if (instance && previous.get(id) === instance) take(instance)
			})
			if (placedNew > 0) nextDrop = null
		}

		placed.forEach(id => {
			waiting.get(id)?.forEach(key => touched.add(key))
			waiting.delete(id)
		})
		touched.forEach(updateEdge)
		refreshNodes(refreshed)
		regionCounts = null
		sigma.scheduleRender()

		// Normalised once to the whole graph, so that dragging or adding instances never rescales it.
		if (positions) {
			rebuildIndex()
			sigma.setCustomBBox(null)
			sigma.refresh()
			const box = atLeast(sigma.getBBox(), MIN_EXTENT)
			sigma.setCustomBBox(box)
			if (box !== sigma.getBBox()) sigma.refresh()
			sigma.setSetting('maxCameraRatio', MAX_CAMERA_RATIO)
		}
		if (selection.some(id => !graph.hasNode(id))) select(selection)
		else if (selection.length === 1) lit = graph.neighbors(selection[0])
	}

	// Gestures: dragging instances, drawing a lasso, drawing a relation.
	let ignoreClick = false
	const childrenOf = () => {
		const map = new Map<string, string[]>()
		parentsOf.forEach((parent, child) => {
			const list = map.get(parent)
			if (list) list.push(child)
			else map.set(parent, [child])
		})
		return map
	}

	/**
	 * Dragging an instance drags all that hangs under it, never only part, as it would tear the
	 * picture apart. An instance holding nearly all of what hangs under the one above it stands for
	 * that one, as their circles do: the IFC model of a building drags the building along.
	 */
	const startDrag = (node: string, point: StillPoint) => {
		const moving = new Map<string, StillPoint>()
		const take = (id: string) => moving.set(id, { x: graph.getNodeAttribute(id, 'x'), y: graph.getNodeAttribute(id, 'y') })
		if (!style.dragWithChildren) take(node)
		else {
			const children = childrenOf()
			const below = (id: string) => {
				let count = 0
				const queue = [id]
				while (queue.length > 0) {
					const next = queue.pop()!
					count++
					queue.push(...(children.get(next) ?? []))
				}
				return count
			}
			let top = node
			let held = below(top)
			for (let parent = parentsOf.get(top); parent !== undefined && graph.hasNode(parent); parent = parentsOf.get(top)) {
				const parentHeld = below(parent)
				if (held < parentHeld * NEARLY_ALL) break
				top = parent
				held = parentHeld
			}
			const queue = [top]
			while (queue.length > 0) {
				const next = queue.pop()!
				if (graph.hasNode(next)) take(next)
				queue.push(...(children.get(next) ?? []))
			}
		}
		gesture = { kind: 'drag', origin: sigma.viewportToGraph(point), moving, moved: false }
	}
	const startLasso = (point: StillPoint, additive: boolean) => {
		gesture = { kind: 'lasso', points: [sigma.viewportToGraph(point)], additive }
	}
	const isPrimary = (event: { original: MouseEvent | TouchEvent }) => !(event.original instanceof MouseEvent) || event.original.button === 0
	const shiftOf = (event: { original: MouseEvent | TouchEvent }) => event.original.shiftKey

	/** Pressing on an instance: what happens depends on the tool. */
	const pressInstance = (node: string, event: SigmaNodeEventPayload['event']) => {
		if (tool === 'pan') return
		if (tool === 'lasso') startLasso(event, shiftOf(event))
		else if (style.movable) startDrag(node, event)
	}

	// A gesture released outside the container leaves no click to swallow.
	sigma.on('downNode', ({ node, event }) => {
		ignoreClick = false
		if (isPrimary(event)) pressInstance(node, event)
	})
	sigma.on('downStage', ({ event }) => {
		ignoreClick = false
		if (!isPrimary(event)) return
		const card = cardAt(event)
		if (card) {
			pressInstance(card, event)
			return
		}
		if (tool === 'lasso' || (tool === 'select' && shiftOf(event))) startLasso(event, shiftOf(event))
	})

	const cursorFor = (point: StillPoint) => {
		if (tool === 'pan') return 'grab'
		if (tool === 'lasso') return 'crosshair'
		const node = nodeAt(point)
		if (tool === 'create' && linking) return !node ? 'crosshair' : node === linking.source || connectable?.(node) ? 'copy' : 'not-allowed'
		// The same over an instance and an empty spot: a click on either adds something.
		if (tool === 'create') return 'crosshair'
		return node ? 'pointer' : ''
	}
	const setCursor = (cursor: string) => {
		if (cursor) container.style.setProperty('cursor', cursor)
		else container.style.removeProperty('cursor')
	}

	sigma.on('moveBody', ({ event }) => {
		if (!gesture) {
			if (linking) {
				const node = nodeAt(event)
				linking.pointer = { x: event.x, y: event.y }
				linking.target = node && node !== linking.source && connectable?.(node) ? node : null
				drawOverlay()
			}
			if (event.x >= 0 && event.y >= 0 && event.x <= frame.width && event.y <= frame.height) setCursor(cursorFor(event))
			return
		}
		if (gesture.kind === 'drag') {
			const point = sigma.viewportToGraph(event)
			const dx = point.x - gesture.origin.x
			const dy = point.y - gesture.origin.y
			// A refetch may take instances away while they are dragged; moveNodes skips them.
			const { moving } = gesture
			moveNodes(Array.from(moving, ([id, start]) => [id, { x: start.x + dx, y: start.y + dy }] as const))
			gesture.moved = true
		} else if (gesture.kind === 'lasso') {
			const point = sigma.viewportToGraph(event)
			const last = gesture.points[gesture.points.length - 1]
			const pixels = Math.hypot((point.x - last.x) * frame.xx, (point.y - last.y) * frame.yy)
			if (pixels >= 3) gesture.points.push(point)
			drawOverlay()
		}
		event.preventSigmaDefault()
		event.original.preventDefault()
		event.original.stopPropagation()
	})

	const endGesture = () => {
		const ended = gesture
		gesture = null
		if (!ended) return
		if (ended.kind === 'drag') {
			if (!ended.moved) return
			ignoreClick = true
			const moved = new Map<string, StillPoint>()
			const before = new Map<string, StillPoint>()
			ended.moving.forEach((start, id) => {
				if (!graph.hasNode(id)) return
				moved.set(id, { x: graph.getNodeAttribute(id, 'x'), y: graph.getNodeAttribute(id, 'y') })
				before.set(id, start)
			})
			if (moved.size > 0) callbacks.onNodesMoved?.(moved, before)
		} else if (ended.kind === 'lasso') {
			if (ended.points.length < 3) {
				drawOverlay()
				return
			}
			ignoreClick = true
			let minX = Infinity
			let minY = Infinity
			let maxX = -Infinity
			let maxY = -Infinity
			ended.points.forEach(({ x, y }) => {
				minX = Math.min(minX, x)
				minY = Math.min(minY, y)
				maxX = Math.max(maxX, x)
				maxY = Math.max(maxY, y)
			})
			const found = (index.query(minX, minY, maxX, maxY, Infinity, Infinity) ?? []).filter(id => {
				if (sigma.getNodeDisplayData(id)?.hidden) return false
				const { x, y } = graph.getNodeAttributes(id)
				return x >= minX && x <= maxX && y >= minY && y <= maxY && inside(x, y, ended.points)
			})
			drawOverlay()
			callbacks.onLasso?.(found, ended.additive)
		}
	}
	sigma.on('upNode', endGesture)
	sigma.on('upStage', endGesture)

	const consumeIgnoredClick = () => {
		if (!ignoreClick) return false
		ignoreClick = false
		return true
	}
	sigma.on('clickNode', ({ node, event }) => {
		if (consumeIgnoredClick()) return
		callbacks.onNodeClick?.(node, shiftOf(event))
	})
	sigma.on('clickStage', ({ event }) => {
		if (consumeIgnoredClick()) return
		const card = cardAt(event)
		const edge = card || !callbacks.onEdgeClick ? undefined : edgeAt(event)
		if (card) callbacks.onNodeClick?.(card, shiftOf(event))
		else if (edge) callbacks.onEdgeClick?.(edge, { x: event.x, y: event.y })
		else callbacks.onStageClick?.(sigma.viewportToGraph(event), shiftOf(event))
	})
	// Double-clicking zooms in, step by step, until an instance is a card; a card is renamed.
	sigma.on('doubleClickStage', ({ event }) => {
		const card = cardAt(event)
		if (!card) return
		event.preventSigmaDefault()
		callbacks.onNodeDoubleClick?.(card)
	})
	sigma.on('rightClickNode', ({ node, event }) => {
		event.preventSigmaDefault()
		event.original.preventDefault()
		callbacks.onNodeContextMenu?.(node, { x: event.x, y: event.y })
	})
	sigma.on('rightClickStage', ({ event }) => {
		const card = cardAt(event)
		if (!card) return
		event.preventSigmaDefault()
		event.original.preventDefault()
		callbacks.onNodeContextMenu?.(card, { x: event.x, y: event.y })
	})
	sigma.on('leaveStage', () => {
		if (!gesture) setCursor('')
	})

	return {
		sigma,
		setData,
		setRegions: (next, links = []) => {
			// Largest first, so that their names win where names would overlap.
			regions = [...next].sort((a, b) => b.r - a.r)
			regionLinks = links
			regionCounts = null
			sigma.scheduleRender()
		},
		setCardDetails: details => {
			cardDetails = details
			// Reported again with the next frame, for whoever reads them now.
			reportedCards = ''
			sigma.scheduleRender()
		},
		placementOf: instanceIds => {
			const indexOf = new Map(instanceIds.map((id, index) => [id, index]))
			const x = new Float32Array(instanceIds.length)
			const y = new Float32Array(instanceIds.length)
			const size = new Float32Array(instanceIds.length)
			const laidOutParents = new Int32Array(instanceIds.length)
			instanceIds.forEach((id, index) => {
				const attributes = graph.hasNode(id) ? graph.getNodeAttributes(id) : undefined
				x[index] = attributes?.x ?? 0
				y[index] = attributes?.y ?? 0
				size[index] = attributes?.layoutSize ?? 1
				const parent = layoutParents.get(id)
				laidOutParents[index] = parent === undefined ? -2 : parent === null ? -1 : (indexOf.get(parent) ?? -3)
			})
			const drawn = regions.map(region => {
				const top = region.anchor && graph.hasNode(region.anchor.id) ? graph.getNodeAttributes(region.anchor.id) : undefined
				return top ? { ...region, x: top.x + region.anchor!.dx, y: top.y + region.anchor!.dy } : region
			})
			return { placement: { x, y, size, laidOutParents }, regions: drawn }
		},
		setGrowth: (parents, next, sizes) => {
			parentsOf = new Map(parents)
			const refreshed: string[] = []
			sizes.forEach((layoutSize, id) => {
				if (!graph.hasNode(id)) return
				const current = graph.getNodeAttributes(id)
				const size = sizeFor(layoutSize, current.relations)
				// Past graphology's events, which would have sigma process the whole graph (see refreshNodes).
				Object.assign(current, { layoutSize, size })
				index.set(id, current.x, current.y, size)
				refreshed.push(id)
			})
			if (refreshed.length > 0) {
				bySizeStale = true
				refreshNodes(refreshed)
			}
			regions = [...next].sort((a, b) => b.r - a.r)
			regionCounts = null
			sigma.scheduleRender()
		},
		setStyle: next => {
			if (next.hideEdgesBetweenClasses !== style.hideEdgesBetweenClasses) {
				graph.updateEachEdgeAttributes(
					(_edge, attributes, source, target) => ({
						...attributes,
						hidden: next.hideEdgesBetweenClasses && graph.getNodeAttribute(source, 'classKey') !== graph.getNodeAttribute(target, 'classKey'),
					}),
					{ attributes: ['hidden'] },
				)
			}
			const restyleNeeded = next.colorBy !== style.colorBy || next.context !== style.context
			const filterChanged = next.hiddenClasses !== style.hiddenClasses || next.hiddenAccess !== style.hiddenAccess
			const resizeNeeded = next.sizeBy !== style.sizeBy
			style = next
			if (filterChanged) regionCounts = null
			if (resizeNeeded && graph.order > 0) {
				graph.updateEachNodeAttributes(
					(_node, attributes) => ({ ...attributes, size: sizeFor(attributes.layoutSize, attributes.relations) }),
					{ attributes: ['size'] },
				)
				rebuildIndex()
			}
			if (restyleNeeded) restyle()
			else if (filterChanged) sigma.refresh({ skipIndexation: true })
			else sigma.scheduleRender()
		},
		setTool: next => {
			tool = next
			gesture = null
			pendingLink = null
			setCursor(tool === 'pan' ? 'grab' : tool === 'lasso' || tool === 'create' ? 'crosshair' : '')
			drawOverlay()
		},
		placeNextAt: point => {
			nextDrop = point
		},
		fit: () => {
			const camera = sigma.getCamera()
			const box = sigma.getCustomBBox()
			if (!box || graph.order === 0) {
				camera.animatedReset({ duration: 500 })
				return
			}
			let minX = Infinity
			let minY = Infinity
			let maxX = -Infinity
			let maxY = -Infinity
			graph.forEachNode((_node, { x, y, size }) => {
				minX = Math.min(minX, x - size)
				minY = Math.min(minY, y - size)
				maxX = Math.max(maxX, x + size)
				maxY = Math.max(maxY, y + size)
			})
			// The camera works in the normalised area, in which the box of the layout is 1 across.
			const scale = Math.max(box.x[1] - box.x[0], box.y[1] - box.y[0])
			const ratio = Math.max(1, (maxX - minX) / scale, (maxY - minY) / scale)
			sigma.setSetting('maxCameraRatio', Math.max(MAX_CAMERA_RATIO, ratio * MAX_CAMERA_RATIO))
			camera.animate(
				{
					x: 0.5 + ((minX + maxX) / 2 - (box.x[0] + box.x[1]) / 2) / scale,
					y: 0.5 + ((minY + maxY) / 2 - (box.y[0] + box.y[1]) / 2) / scale,
					ratio,
				},
				{ duration: 500 },
			)
		},
		select,
		focus: instanceId => {
			const display = sigma.getNodeDisplayData(instanceId)
			if (!display) return
			select([instanceId])
			sigma.getCamera().animate({ x: display.x, y: display.y, ratio: 0.02 }, { duration: 600 })
		},
		zoomTo: instanceId => {
			const display = sigma.getNodeDisplayData(instanceId)
			if (!display) return
			select([instanceId])
			const camera = sigma.getCamera()
			// Sizes grow with the zoom, so the ratio follows from the radius drawn now.
			const radius = sigma.scaleSize(display.size)
			const ratio = Math.max(0.0005, Math.min(camera.ratio, (camera.ratio * radius) / (CARD_RADIUS * 1.3)))
			camera.animate({ x: display.x, y: display.y, ratio }, { duration: 600 })
		},
		setLinkSource: instanceId => {
			linking = instanceId ? { source: instanceId, pointer: null, target: null } : null
			drawOverlay()
		},
		setConnectable: test => {
			connectable = test
			connectableIds = test ? graph.filterNodes(node => test(node)) : []
			drawOverlay()
		},
		setPendingLink: link => {
			pendingLink = link
			drawOverlay()
		},
		markEdge: instanceIds => {
			markedEdge = instanceIds
			drawOverlay()
		},
		cancelGesture: () => {
			const ended = gesture
			gesture = null
			if (ended?.kind === 'drag' && ended.moved) {
				moveNodes(ended.moving)
			}
			ignoreClick = !!ended
			drawOverlay()
			return !!ended
		},
		rename: (instanceId, name) => {
			if (!graph.hasNode(instanceId)) return
			const instance = instancesById.get(instanceId)
			Object.assign(graph.getNodeAttributes(instanceId), { name, label: nodeLabel(name) || instance?.classificationName || '' })
			refreshNodes([instanceId])
		},
		moveNodes,
		sizeOf: instanceId => (graph.hasNode(instanceId) ? graph.getNodeAttribute(instanceId, 'size') : 0),
		neighboursOf: instanceId => (graph.hasNode(instanceId) ? graph.neighbors(instanceId) : []),
		positionOf: instanceId => {
			if (!graph.hasNode(instanceId)) return creating.find(({ instance }) => instance.id === instanceId)?.at
			const { x, y } = graph.getNodeAttributes(instanceId)
			return { x, y }
		},
		setCreating: (instances, relations) => {
			const nearOf = new Map<string, string>()
			relations.forEach(({ subjectId, objectId }) => {
				if (!subjectId || !objectId) return
				if (graph.hasNode(objectId)) nearOf.set(subjectId, objectId)
				if (graph.hasNode(subjectId)) nearOf.set(objectId, subjectId)
			})
			const previous = new Map(creating.map(entry => [entry.instance.id, entry.at]))
			const centre = viewCentre()
			let placedNew = 0
			creating = instances.map(instance => {
				const near = instance.id ? nearOf.get(instance.id) : undefined
				return { instance, near, at: previous.get(instance.id) ?? placeNew(near, placedNew++, centre) }
			})
			if (placedNew > 0) nextDrop = null
			drawOverlay()
		},
		viewportPositionOf: instanceId => {
			const display = sigma.getNodeDisplayData(instanceId)
			return display ? sigma.framedGraphToViewport(display) : undefined
		},
		boxOf: instanceId => {
			if (!graph.hasNode(instanceId)) return undefined
			const item = place(instanceId)
			if (!item) return undefined
			const card = isCard(item.r)
			return {
				x: item.x,
				y: item.y,
				halfWidth: card ? cardHalf(item.r).width : item.r,
				halfHeight: card ? cardHalf(item.r).height : item.r,
				card,
			}
		},
		destroy: () => {
			clearTimeout(settling)
			resizes.disconnect()
			sigma.kill()
			regionCanvas.remove()
			sceneCanvas.remove()
			overlay.remove()
			graph.clear()
		},
	}
}
