// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { HOST_PRIMARY } from '../../../../styles/hostColours'

/**
 * What the still graph draws on its 2D canvases: names, cards, arrow heads and the names of
 * relations. Everything in pixels of the container.
 */

export const BACKGROUND = '#F7F8FA'
export const LABEL_COLOR = '#1F2A3D'
export const FONT = 'Inter, system-ui, sans-serif'
/** The primary colour of the host, for what is selected. */
export const SELECTED_COLOR = HOST_PRIMARY
const TEXT_DARK = '#0E1B33'
const TEXT_MUTED = '#5B6576'
const ARROW_COLOR = '#7D8796'

/** Rendered radius from which a name is written inside its instance. */
export const INSIDE_LABEL_RADIUS = 24
/** Rendered radius below which an instance gets no name. */
export const LABEL_MIN_RADIUS = 8
/** Rendered radius from which an instance is drawn as a card. */
export const CARD_RADIUS = 70
/**
 * Half the width and height of a card: inside its circle, so that cards never overlap where the
 * circles do not, up to a size beyond which a card would only hold more white.
 */
export const cardHalf = (r: number) => ({ width: Math.min(r * 0.83, 150), height: Math.min(r * 0.56, 100) })

/** What a card shows besides name and class, read for the cards in view. */
export interface StillCardDetails {
	/** Properties the user may read that hold a value, and all of them. */
	filled: number
	total: number
	values: readonly { name: string; value: string }[]
}

/** An instance as it is drawn in this frame. */
export interface Drawn {
	id: string
	x: number
	y: number
	/** Rendered radius. */
	r: number
	fill: string
	border: string
	label: string
	name: string
	className: string
	relations: number
	/** For a card, once read. */
	details?: StillCardDetails
}

export const isCard = (r: number) => r >= CARD_RADIUS

/**
 * Measured texts, by font, width and text: the same names are drawn in frame after frame, and
 * measuring them is what drawing them costs.
 */
const measured = new Map<string, string[]>()
const remember = (key: string, lines: string[]) => {
	if (measured.size > 20000) measured.clear()
	measured.set(key, lines)
	return lines
}

/** Breaks a text into at most the given number of lines of the given width, the last one cut. */
export const wrap = (context: CanvasRenderingContext2D, text: string, width: number, maxLines = 3): string[] => {
	const key = `w|${context.font}|${Math.floor(width)}|${maxLines}|${text}`
	return measured.get(key) ?? remember(key, wrapUncached(context, text, Math.floor(width), maxLines))
}

const wrapUncached = (context: CanvasRenderingContext2D, text: string, width: number, maxLines: number): string[] => {
	const lines: string[] = []
	let line = ''
	for (const word of text.split(/\s+/)) {
		const next = line ? `${line} ${word}` : word
		if (context.measureText(next).width <= width || !line) line = next
		else {
			lines.push(line)
			line = word
		}
		if (lines.length === maxLines) break
	}
	if (lines.length < maxLines && line) lines.push(line)
	const consumed = lines.join(' ').length < text.trim().length
	return lines.map((entry, index) => {
		const last = index === lines.length - 1
		return context.measureText(entry).width <= width && !(last && consumed) ? entry : cut(context, entry, width)
	})
}

/**
 * The longest start of the text that fits the width with an ellipsis, at least one character.
 * Searched by halves, so that a long name costs a few measurements, not one per character.
 */
const cut = (context: CanvasRenderingContext2D, text: string, width: number) => {
	let low = 1
	let high = Math.max(1, text.length)
	while (low < high) {
		const middle = Math.ceil((low + high) / 2)
		if (context.measureText(`${text.slice(0, middle)}…`).width <= width) low = middle
		else high = middle - 1
	}
	return `${text.slice(0, low)}…`
}

/** One line, cut to the width. */
const fit = (context: CanvasRenderingContext2D, text: string, width: number) => {
	const key = `f|${context.font}|${Math.floor(width)}|${text}`
	return (measured.get(key) ?? remember(key, [fitUncached(context, text, Math.floor(width))]))[0]
}

const fitUncached = (context: CanvasRenderingContext2D, text: string, width: number) =>
	context.measureText(text).width <= width ? text : cut(context, text, width)

/** The name inside the instance once it is large enough; beside it before that. */
export const drawLabel = (context: CanvasRenderingContext2D, x: number, y: number, r: number, label: string) => {
	if (!label) return
	if (r >= INSIDE_LABEL_RADIUS) {
		const fontSize = Math.min(15, Math.max(10, r / 3.4))
		context.font = `500 ${fontSize}px ${FONT}`
		context.fillStyle = TEXT_DARK
		context.textAlign = 'center'
		context.textBaseline = 'middle'
		const lines = wrap(context, label, r * 1.55)
		lines.forEach((line, index) => context.fillText(line, x, y + (index - (lines.length - 1) / 2) * fontSize * 1.15))
		context.textAlign = 'left'
		return
	}
	context.font = `500 12px ${FONT}`
	context.textBaseline = 'middle'
	context.lineWidth = 3
	context.strokeStyle = 'rgba(247, 248, 250, 0.9)'
	context.strokeText(label, x + r + 4, y)
	context.fillStyle = LABEL_COLOR
	context.fillText(label, x + r + 4, y)
}

/** Width of a name drawn beside its instance, to keep names from running into each other. */
const labelWidths = new Map<string, number>()
export const outsideLabelWidth = (context: CanvasRenderingContext2D, label: string) => {
	let width = labelWidths.get(label)
	if (width === undefined) {
		context.font = `500 12px ${FONT}`
		width = context.measureText(label).width
		if (labelWidths.size > 50000) labelWidths.clear()
		labelWidths.set(label, width)
	}
	return width
}

/** Where a line from the centre of an instance in the direction (ux, uy) leaves it. */
export const boundaryDistance = (r: number, ux: number, uy: number) => {
	if (!isCard(r)) return r
	const ax = Math.abs(ux)
	const ay = Math.abs(uy)
	const half = cardHalf(r)
	return Math.min(ax > 1e-6 ? half.width / ax : Infinity, ay > 1e-6 ? half.height / ay : Infinity)
}

/**
 * An instance up close: a card with a band in its colour, its class, its name and how many
 * relations it has.
 */
export const drawCard = (context: CanvasRenderingContext2D, item: Drawn, selected = false) => {
	const { width: halfWidth, height: halfHeight } = cardHalf(item.r)
	const left = item.x - halfWidth
	const top = item.y - halfHeight
	const width = halfWidth * 2
	const height = halfHeight * 2
	const corner = Math.min(10, item.r * 0.1)
	const band = Math.max(6, height * 0.07)

	context.save()
	context.shadowColor = 'rgba(14, 27, 51, 0.14)'
	context.shadowBlur = 12
	context.shadowOffsetY = 2
	context.fillStyle = '#FFFFFF'
	context.beginPath()
	context.roundRect(left, top, width, height, corner)
	context.fill()
	context.restore()

	context.save()
	context.beginPath()
	context.roundRect(left, top, width, height, corner)
	context.clip()
	context.fillStyle = item.fill
	context.fillRect(left, top, width, band)
	context.fillStyle = item.border
	context.fillRect(left, top + band, width, 1)
	context.restore()

	context.beginPath()
	context.roundRect(left, top, width, height, corner)
	context.lineWidth = selected ? 3 : 1.5
	context.strokeStyle = selected ? SELECTED_COLOR : item.border
	context.stroke()

	const padding = Math.min(16, Math.max(8, width * 0.07))
	const inner = width - padding * 2
	const classSize = Math.min(13, Math.max(10, height * 0.11))
	const nameSize = Math.min(20, Math.max(12, height * 0.15))
	const footSize = Math.min(12, Math.max(10, height * 0.1))
	let line = top + band + padding * 0.8

	context.textAlign = 'left'
	context.textBaseline = 'top'
	context.font = `500 ${classSize}px ${FONT}`
	context.fillStyle = TEXT_MUTED
	context.fillText(fit(context, item.className, inner), left + padding, line)
	line += classSize * 1.45

	const footTop = top + height - padding * 0.7 - footSize
	const { details } = item
	const values = details?.values ?? []
	const nameLine = nameSize * 1.2
	const valueLine = footSize * 1.55
	const valueGap = footSize * 0.6
	// The name keeps a line, the values take what is left below it, and the name the rest.
	const free = footTop - line - 4
	const valueRows = Math.max(0, Math.min(values.length, Math.floor((free - nameLine - valueGap) / valueLine)))
	const nameRows = Math.max(1, Math.min(3, Math.floor((free - (valueRows > 0 ? valueGap + valueRows * valueLine : 0)) / nameLine)))
	context.font = `700 ${nameSize}px ${FONT}`
	context.fillStyle = TEXT_DARK
	wrap(context, item.name || 'Unnamed', inner, nameRows).forEach(text => {
		context.fillText(text, left + padding, line)
		line += nameLine
	})

	// The values as a small table: the property on the left, its value on the right.
	line += valueGap
	values.slice(0, valueRows).forEach(({ name, value }) => {
		context.font = `400 ${footSize}px ${FONT}`
		context.fillStyle = TEXT_MUTED
		const label = fit(context, name, inner * 0.5)
		context.fillText(label, left + padding, line)
		const room = inner - context.measureText(label).width - 8
		context.font = `600 ${footSize}px ${FONT}`
		context.fillStyle = TEXT_DARK
		context.textAlign = 'right'
		context.fillText(fit(context, value, room), left + padding + inner, line)
		context.textAlign = 'left'
		line += valueLine
	})

	context.font = `400 ${footSize}px ${FONT}`
	context.fillStyle = TEXT_MUTED
	const relations = item.relations === 1 ? '1 relation' : `${item.relations.toLocaleString()} relations`
	const filledShown = !!details && details.total > 0
	context.fillText(fit(context, relations, filledShown ? inner * 0.5 : inner), left + padding, footTop)
	if (filledShown) {
		// How much of the instance is filled in, as the panel counts it.
		const barWidth = Math.min(48, inner * 0.2)
		const barRight = left + padding + inner
		const barTop = footTop + footSize * 0.5 - 2
		context.fillStyle = '#E3E7EE'
		context.beginPath()
		context.roundRect(barRight - barWidth, barTop, barWidth, 4, 2)
		context.fill()
		context.fillStyle = SELECTED_COLOR
		context.beginPath()
		context.roundRect(barRight - barWidth, barTop, Math.max(2, (barWidth * details.filled) / details.total), 4, 2)
		context.fill()
		context.fillStyle = TEXT_MUTED
		context.textAlign = 'right'
		context.fillText(`${details.filled}/${details.total}`, barRight - barWidth - 6, footTop)
		context.textAlign = 'left'
	}
}

/** A disc as on the WebGL layers, for instances drawn above them. */
export const drawDisc = (context: CanvasRenderingContext2D, item: Drawn, borderPart: number, selected = false) => {
	context.beginPath()
	context.arc(item.x, item.y, item.r, 0, Math.PI * 2)
	context.fillStyle = item.fill
	context.fill()
	context.lineWidth = selected ? 3 : Math.max(1, item.r * borderPart)
	context.strokeStyle = selected ? SELECTED_COLOR : item.border
	context.stroke()
}

/** A ring just outside an instance, round its card or its circle. */
export const drawRing = (context: CanvasRenderingContext2D, item: Drawn, color: string, width: number) => {
	const gap = width / 2 + 1.5
	context.beginPath()
	if (isCard(item.r)) {
		const half = cardHalf(item.r)
		context.roundRect(item.x - half.width - gap, item.y - half.height - gap, (half.width + gap) * 2, (half.height + gap) * 2, Math.min(10, item.r * 0.1) + gap)
	} else context.arc(item.x, item.y, Math.max(item.r, 2) + gap, 0, Math.PI * 2)
	context.lineWidth = width
	context.strokeStyle = color
	context.stroke()
}

/** An instance in full: a card up close, else a disc with its name. */
export const drawInstance = (context: CanvasRenderingContext2D, item: Drawn, borderPart: number, selected = false, named = true) => {
	if (isCard(item.r)) {
		drawCard(context, item, selected)
		return
	}
	drawDisc(context, item, borderPart, selected)
	if (named && item.r >= LABEL_MIN_RADIUS) drawLabel(context, item.x, item.y, item.r, item.label)
}

/**
 * The end of a line between two instances, where it leaves them, or undefined when there is too
 * little of it to be worth drawing.
 */
export const segment = (a: Drawn, b: Drawn) => {
	const dx = b.x - a.x
	const dy = b.y - a.y
	const length = Math.hypot(dx, dy)
	if (length < 1) return undefined
	const ux = dx / length
	const uy = dy / length
	const start = boundaryDistance(a.r, ux, uy) + 1
	const end = length - boundaryDistance(b.r, -ux, -uy) - 1
	if (end - start < 4) return undefined
	return { ux, uy, x0: a.x + ux * start, y0: a.y + uy * start, x1: a.x + ux * end, y1: a.y + uy * end, free: end - start }
}

/** Length of an arrow head for an instance of the given rendered radius. */
export const arrowLength = (r: number) => Math.min(13, Math.max(7, r * 0.22))

/** A filled head at (x, y), pointing along (ux, uy). Adds to the current path. */
export const addArrowHead = (context: CanvasRenderingContext2D, x: number, y: number, ux: number, uy: number, length: number) => {
	const half = length * 0.45
	context.moveTo(x, y)
	context.lineTo(x - ux * length - uy * half, y - uy * length + ux * half)
	context.lineTo(x - ux * length + uy * half, y - uy * length - ux * half)
	context.closePath()
}

export const ARROW_FILL = ARROW_COLOR

/**
 * The name of a relation along its line, upright, cut to the room there is; left out where the
 * box round it cannot be claimed.
 */
export const drawEdgeLabel = (
	context: CanvasRenderingContext2D,
	line: NonNullable<ReturnType<typeof segment>>,
	label: string,
	margin: number,
	claim: (left: number, top: number, right: number, bottom: number) => boolean,
) => {
	const room = line.free - margin * 2
	if (room < 30) return
	context.font = `400 10px ${FONT}`
	const text = fit(context, label, room)
	const half = context.measureText(text).width / 2
	const mx = (line.x0 + line.x1) / 2
	const my = (line.y0 + line.y1) / 2
	const spanX = Math.abs(line.ux) * half + Math.abs(line.uy) * 12
	const spanY = Math.abs(line.uy) * half + Math.abs(line.ux) * 12
	if (!claim(mx - spanX, my - spanY, mx + spanX, my + spanY)) return
	let angle = Math.atan2(line.uy, line.ux)
	if (angle > Math.PI / 2 || angle < -Math.PI / 2) angle += Math.PI
	context.save()
	context.translate(mx, my)
	context.rotate(angle)
	context.textAlign = 'center'
	context.textBaseline = 'bottom'
	context.lineWidth = 3
	context.strokeStyle = BACKGROUND
	context.strokeText(text, 0, -2)
	context.fillStyle = TEXT_MUTED
	context.fillText(text, 0, -2)
	context.restore()
}

/** A light box with the name and the class, beside the instance under the pointer. */
export const drawHoverBox = (context: CanvasRenderingContext2D, x: number, y: number, r: number, title: string, subtitle: string) => {
	context.font = `600 12px ${FONT}`
	const titleWidth = context.measureText(title).width
	context.font = `400 11px ${FONT}`
	const width = Math.max(titleWidth, context.measureText(subtitle).width) + 16
	const left = x + r + 6
	const top = y - 20
	context.save()
	context.shadowColor = 'rgba(14, 27, 51, 0.18)'
	context.shadowBlur = 10
	context.fillStyle = '#FFFFFF'
	context.beginPath()
	context.roundRect(left, top, width, 40, 6)
	context.fill()
	context.restore()
	context.beginPath()
	context.arc(x, y, r + 2, 0, Math.PI * 2)
	context.strokeStyle = SELECTED_COLOR
	context.lineWidth = 2
	context.stroke()
	context.textBaseline = 'middle'
	context.fillStyle = TEXT_DARK
	context.font = `600 12px ${FONT}`
	context.fillText(title, left + 8, top + 13)
	context.fillStyle = TEXT_MUTED
	context.font = `400 11px ${FONT}`
	context.fillText(subtitle, left + 8, top + 29)
}
